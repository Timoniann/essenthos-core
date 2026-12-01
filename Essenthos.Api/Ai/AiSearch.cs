using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Essenthos.Core.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Ai;

/// <summary>Who is asking: a signed-in account, or an anonymous reader known only by a hash of the address.</summary>
public sealed record AiCaller(string Tier, Guid? AccountId, string? ClientHash)
{
    public static AiCaller SignedIn(Guid account) => new(AiTiers.SignedIn, account, null);

    public static AiCaller Anonymous(string clientHash) => new(AiTiers.Anonymous, null, clientHash);
}

/// <summary>
/// The AI search: a question, the money and the reader's day checked, the answer cache asked, then the
/// model in a loop over the site's tools until it calls <c>answer</c> or its rounds run out, and every
/// question kept with what it cost. Every figure in an answer must come from a tool: the model is told
/// so, the cards it gives are kept only when a tool named their page, and the numbers it writes that no
/// tool result holds are returned as <c>unsupportedNumbers</c> for the admins to see.
/// </summary>
public sealed partial class AiSearch(
    ILanguageModel model,
    ISearchTools tools,
    ModelPrices prices,
    AiOptions options,
    AccountsDbContext db,
    TimeProvider time,
    ILogger<AiSearch> logger)
{
    private static readonly HashSet<string> CardTypes =
        ["verse", "chapter", "strong", "concordance", "search", "record", "event", "family", "text"];

    private const int MostCards = 5;

    /// <summary>The most verses left out a chosen step names; more are only counted.</summary>
    private const int MostApartNamed = 3;

    /// <summary>A first question, which opens a conversation of its own.</summary>
    public async Task<AiSearchResponse> Search(string query, string language, AiCaller caller, CancellationToken cancellationToken) =>
        (await Run(query, language, caller, null, cancellationToken))!;

    /// <summary>A follow-up in a conversation, named by the id of its first question; null when it is not one of this reader's.</summary>
    public Task<AiSearchResponse?> Continue(Guid conversation, string query, string language, AiCaller caller, CancellationToken cancellationToken) =>
        Run(query, language, caller, conversation, cancellationToken);

    private async Task<AiSearchResponse?> Run(string query, string language, AiCaller caller, Guid? conversation, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var normalised = Normalise(query);
        var id = Guid.CreateVersion7();
        var question = new AiQuestion
        {
            Id = id,
            At = time.GetUtcNow(),
            Tier = caller.Tier,
            AccountId = caller.AccountId,
            ClientHash = caller.ClientHash,
            Query = query.Trim(),
            Normalised = normalised,
            Language = language,
            Model = "",
            State = AiStates.Off,
            Cards = "[]",
            Trace = "[]",
            ConversationId = conversation ?? id,
        };

        IReadOnlyList<AiQuestion> earlier = [];
        if (conversation is { } continued)
        {
            earlier = await Turns(continued, caller, cancellationToken);
            if (earlier.Count == 0)
            {
                return null;
            }

            question.Turn = earlier.Max(t => t.Turn) + 1;
        }

        if (!options.Enabled || !model.Configured)
        {
            return Respond(question, [], [], null, null);
        }

        var settings = await Settings(cancellationToken);
        var modelId = caller.Tier == AiTiers.SignedIn ? settings.SignedInModel : settings.AnonymousModel;
        question.Model = modelId;

        if (earlier.Count > 0 && earlier.Max(t => t.ContextTokens) >= options.ChatMostContextTokens)
        {
            question.State = AiStates.Closed;
            return await Kept(question, clock, null, cancellationToken);
        }

        // A follow-up means what it means after the turns before it, so only a first question is cached.
        if (conversation is null && await Cached(normalised, language, settings.CacheDays, cancellationToken) is { } same)
        {
            question.State = same.State;
            question.Answer = same.Answer;
            question.Cards = same.Cards;
            question.Trace = same.Trace;
            question.Model = same.Model;
            question.ContextTokens = same.ContextTokens;
            question.Cached = true;
            question.CachedFrom = same.CachedFrom ?? same.Id;
            return await Kept(question, clock, null, cancellationToken);
        }

        if (await Balance(cancellationToken) is { Available: <= 0 })
        {
            question.State = AiStates.Exhausted;
            return await Kept(question, clock, null, cancellationToken);
        }

        var limit = await Limit(caller, settings, cancellationToken);
        if (limit.SpentToday >= limit.DailyLimit)
        {
            question.State = AiStates.Limit;
            return await Kept(question, clock, limit, cancellationToken);
        }

        Asked asked;
        try
        {
            asked = await Ask(query.Trim(), language, modelId, cancellationToken, earlier);
        }
        catch (LanguageModelException e)
        {
            logger.LogWarning("The AI search could not ask {Model}: {Failure}, {Message}", modelId, e.Failure, e.Message);
            question.Error = e.Message.Length > 1000 ? e.Message[..1000] : e.Message;
            if (e.Failure == ModelFailure.InsufficientCredit)
            {
                db.AiBalanceEvents.Add(new AiBalanceEvent
                {
                    At = time.GetUtcNow(),
                    Kind = AiBalanceEvent.Exhausted,
                    AmountUsd = 0,
                    Note = e.Message.Length > AiLimits.Note ? e.Message[..AiLimits.Note] : e.Message,
                });
                question.State = AiStates.Exhausted;
            }
            else
            {
                question.State = AiStates.Unavailable;
            }

            return await Kept(question, clock, null, cancellationToken);
        }

        question.State = asked.State;
        question.Answer = asked.Answer;
        question.Cards = JsonSerializer.Serialize(asked.Cards, AppJsonSerializerContext.Default.IReadOnlyListAiCard);
        question.Trace = JsonSerializer.Serialize(asked.Trace, AppJsonSerializerContext.Default.IReadOnlyListAiTraceStep);
        question.InputTokens = asked.Usage.Input;
        question.CacheReadTokens = asked.Usage.CacheRead;
        question.CacheWriteTokens = asked.Usage.CacheWrite;
        question.OutputTokens = asked.Usage.Output;
        question.Rounds = asked.Rounds;
        question.CostUsd = asked.Cost;
        question.ContextTokens = asked.ContextTokens;

        if (asked.State == AiStates.Answered && settings.CacheDays > 0 && conversation is null)
        {
            await Remember(question, cancellationToken);
        }

        return await Kept(question, clock, null, cancellationToken, asked.Found, asked.Unsupported);
    }

    /// <summary>What a reader may do now, without asking anything: the web shows the right buttons before a question is typed.</summary>
    public async Task<AiStatusResponse> Status(AiCaller caller, CancellationToken cancellationToken)
    {
        if (!options.Enabled || !model.Configured)
        {
            return new AiStatusResponse(AiStates.Off, caller.Tier, null);
        }

        var settings = await Settings(cancellationToken);
        if (await Balance(cancellationToken) is { Available: <= 0 })
        {
            return new AiStatusResponse(AiStates.Exhausted, caller.Tier, null);
        }

        var limit = await Limit(caller, settings, cancellationToken);
        return new AiStatusResponse(limit.SpentToday >= limit.DailyLimit ? AiStates.Limit : "ready", caller.Tier, limit);
    }

    /// <summary>
    /// The model's loop: it is given the question, calls tools, reads their results, and ends by calling
    /// <c>answer</c>. The round before the last tells it so; a loop that has cost
    /// <see cref="AiOptions.MostPerQuestionUsd"/> stops where it is.
    /// </summary>
    internal async Task<Asked> Ask(
        string query,
        string language,
        string modelId,
        CancellationToken cancellationToken,
        IReadOnlyList<AiQuestion>? earlier = null)
    {
        var urls = new HashSet<string>(StringComparer.Ordinal);
        var results = new StringBuilder();
        var messages = History(earlier ?? [], urls, results);
        messages.Add(ModelMessage.User(messages.Count == 0 ? FirstPrompt(language, query) : FollowUpPrompt(language, query)));
        var trace = new List<AiTraceStep>();
        var found = new List<ToolFound>();
        var usage = ModelUsage.None;
        var cost = 0m;
        var context = 0L;

        for (var round = 1; round <= options.MaxRounds; round++)
        {
            var reply = await model.Complete(
                new ModelRequest(modelId, SystemPrompt, tools.Definitions, messages.ToArray(), options.MaxTokens, CacheStablePrefix: true, options.Effort),
                cancellationToken);
            usage += reply.Usage;
            context = reply.Usage.Prompt;
            cost += prices.Cost(prices.Knows(reply.Model) ? reply.Model : modelId, reply.Usage);
            messages.Add(new ModelMessage(ModelRole.Assistant, reply.Parts));

            if (reply.Calls.FirstOrDefault(c => c.Name == SearchTools.Answer) is { } answer)
            {
                return Answered(answer.Input, urls, found, results.ToString(), trace, usage, cost, round) with { ContextTokens = context };
            }

            var calls = reply.Calls.ToList();
            if (calls.Count == 0)
            {
                // A model that writes its answer as text rather than calling answer has still answered.
                var text = reply.Text.Trim();
                return new Asked(text.Length > 0 ? AiStates.Answered : AiStates.NoAnswer, text.Length > 0 ? text : null, null, [],
                    trace, usage, cost, round, Unsupported(text, results.ToString())) { ContextTokens = context };
            }

            var outcomes = await Task.WhenAll(calls.Select(c => tools.Call(c.Name, c.Input, language, cancellationToken)));
            var parts = new List<ModelPart>(calls.Count + 1);
            for (var i = 0; i < calls.Count; i++)
            {
                var outcome = outcomes[i];
                trace.Add(new AiTraceStep(round, calls[i].Name, calls[i].Input, outcome.Summary, outcome.IsError, outcome.IsError ? null : outcome.Result));
                urls.UnionWith(outcome.Urls);
                found.AddRange(outcome.Found ?? []);
                results.Append(outcome.Content).Append('\n');
                parts.Add(new ToolResultPart(calls[i].Id, outcome.Content, outcome.IsError));
            }

            if (cost >= options.MostPerQuestionUsd)
            {
                break;
            }

            if (round == options.MaxRounds - 1)
            {
                parts.Add(new TextPart("Your next turn is the last one: call answer now with what the tools have given."));
            }

            messages.Add(new ModelMessage(ModelRole.User, parts));
        }

        return new Asked(AiStates.NoAnswer, null, null, [], trace, usage, cost, trace.Count == 0 ? 0 : trace.Max(t => t.Round), [])
        {
            ContextTokens = context,
        };
    }

    internal static string FirstPrompt(string language, string query) => $"Reader's language: {language}\nQuery: {query}";

    internal static string FollowUpPrompt(string language, string query) =>
        $"Reader's language: {language}\nFollow-up in the same conversation. The earlier questions and answers are above; each answer was " +
        "drawn from the tools' full results, which are summed up there in a line each, so treat what it said as looked up and do not " +
        "correct or doubt it unless a tool now shows otherwise. Look up with the tools only what this follow-up asks anew, then call " +
        $"answer: {query}";

    /// <summary>
    /// The earlier turns of a conversation as the model saw them, each step a tool call and the line its
    /// result was summed up in, and each answer as text with the pages it gave. The same turns give the
    /// same bytes, so the provider reads them from its cache on the next turn. The pages the answers gave
    /// may be given again, and the figures they and the steps held count as the tools' own.
    /// </summary>
    internal static List<ModelMessage> History(IReadOnlyList<AiQuestion> earlier, HashSet<string> urls, StringBuilder results)
    {
        var messages = new List<ModelMessage>();
        foreach (var turn in earlier.Where(t => t.State is AiStates.Answered or AiStates.NoAnswer).OrderBy(t => t.Turn))
        {
            messages.Add(ModelMessage.User(messages.Count == 0 ? FirstPrompt(turn.Language, turn.Query) : FollowUpPrompt(turn.Language, turn.Query)));
            var steps = JsonSerializer.Deserialize(turn.Trace, AppJsonSerializerContext.Default.IReadOnlyListAiTraceStep) ?? [];
            foreach (var round in steps.Where(s => s.Tool != SearchTools.Answer).GroupBy(s => s.Round).OrderBy(g => g.Key))
            {
                var calls = new List<ModelPart>();
                var outcomes = new List<ModelPart>();
                foreach (var (step, i) in round.Select((s, i) => (s, i)))
                {
                    var callId = $"turn{turn.Turn}_round{round.Key}_{i}";
                    calls.Add(new ToolCallPart(callId, step.Tool, step.Arguments));
                    outcomes.Add(new ToolResultPart(callId, step.Summary, step.Error));
                    results.Append(step.Summary).Append('\n');
                }

                messages.Add(new ModelMessage(ModelRole.Assistant, calls));
                messages.Add(new ModelMessage(ModelRole.User, outcomes));
            }

            var cards = JsonSerializer.Deserialize(turn.Cards, AppJsonSerializerContext.Default.IReadOnlyListAiCard) ?? [];
            urls.UnionWith(cards.Select(c => c.Url));
            var said = new StringBuilder(turn.Answer ?? (turn.State == AiStates.NoAnswer ? "(no answer was found)" : "(the pages below are the answer)"));
            if (cards.Count > 0)
            {
                said.Append("\nPages given: ").AppendJoin("; ", cards.Select(c => $"{c.Title} ({c.Type}, {c.Url})"));
            }

            results.Append(turn.Answer).Append('\n');
            messages.Add(new ModelMessage(ModelRole.Assistant, [new TextPart(said.ToString())]));
        }

        return messages;
    }

    /// <summary>The questions of a conversation this reader asked, by the id of its first one; none when it is someone else's.</summary>
    private async Task<IReadOnlyList<AiQuestion>> Turns(Guid conversation, AiCaller caller, CancellationToken cancellationToken)
    {
        var turns = db.AiQuestions.AsNoTracking().Where(q => q.ConversationId == conversation || q.Id == conversation);
        turns = caller.AccountId is { } account
            ? turns.Where(q => q.AccountId == account)
            : turns.Where(q => q.AccountId == null && q.ClientHash == caller.ClientHash);
        return await turns.OrderBy(q => q.Turn).ThenBy(q => q.At).ToListAsync(cancellationToken);
    }

    private static Asked Answered(
        JsonElement input,
        HashSet<string> urls,
        IReadOnlyList<ToolFound> found,
        string results,
        List<AiTraceStep> trace,
        ModelUsage usage,
        decimal cost,
        int rounds)
    {
        var answer = input.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String && a.GetString()!.Trim() is { Length: > 0 } text
            ? text
            : null;
        bool? isFound = input.TryGetProperty("found", out var f) && f.ValueKind is JsonValueKind.True or JsonValueKind.False ? f.GetBoolean() : null;
        var cards = new List<AiCard>();
        if (input.TryGetProperty("cards", out var given) && given.ValueKind == JsonValueKind.Array)
        {
            foreach (var card in given.EnumerateArray())
            {
                if (card.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var url = Field(card, "url");
                var type = Field(card, "type");
                // A page the tools never named is a page the model made up.
                if (url is null || type is null || !CardTypes.Contains(type) || !urls.Contains(url) || cards.Any(c => c.Url == url))
                {
                    continue;
                }

                cards.Add(new AiCard(type, Cut(Field(card, "title") ?? url, 200), url, Cut(Field(card, "why") ?? "", 300)));
                if (cards.Count == MostCards)
                {
                    break;
                }
            }
        }

        trace.Add(new AiTraceStep(rounds, SearchTools.Answer, input, "answered", false, Chosen(cards, found)));
        return new Asked(AiStates.Answered, answer, isFound, cards, trace, usage, cost, rounds, Unsupported(answer, results));
    }

    /// <summary>
    /// What the answer kept of what the searches found: the unit of its first card that a search turned
    /// up, how many such pages it kept of how many were found, and, for verses, those left out that hold
    /// every word searched for but not side by side. Null when nothing found was left out, since then
    /// the cards already say it all.
    /// </summary>
    internal static AiStepResult? Chosen(IReadOnlyList<AiCard> cards, IReadOnlyList<ToolFound> found)
    {
        var pages = new Dictionary<string, ToolFound>(StringComparer.Ordinal);
        foreach (var page in found)
        {
            // A verse read after it was searched keeps what the search said of its words.
            if (!pages.TryGetValue(page.Url, out var known) || (known.Match is null && page.Match is not null))
            {
                pages[page.Url] = page;
            }
        }

        var unit = cards.Select(c => pages.GetValueOrDefault(c.Url)?.Unit).FirstOrDefault(u => u is not null);
        if (unit is null)
        {
            return null;
        }

        var pool = pages.Values.Where(p => p.Unit == unit).ToList();
        var kept = cards.Where(c => pages.TryGetValue(c.Url, out var p) && p.Unit == unit).ToList();
        if (pool.Count <= kept.Count)
        {
            return null;
        }

        var keptUrls = kept.Select(c => c.Url).ToHashSet(StringComparer.Ordinal);
        var apart = pool.Where(p => !keptUrls.Contains(p.Url) && p.Match == Endpoints.VerseSearch.Every && p.Verse is not null).ToList();
        var verses = unit == AiFoundUnits.Verse;
        return new AiStepResult(AiStepKinds.Chosen)
        {
            Count = kept.Count,
            Of = pool.Count,
            Unit = unit,
            Verses = verses ? kept.Select(c => pages[c.Url].Verse).OfType<AiVerse>().ToList() : null,
            Titles = verses ? null : kept.Select(c => c.Title).ToList(),
            Apart = apart.Count > 0 ? apart.Take(MostApartNamed).Select(p => p.Verse!).ToList() : null,
            ApartCount = apart.Count > 0 ? apart.Count : null,
        };
    }

    /// <summary>
    /// The numbers an answer writes that no tool result holds. A verse address's numbers and a year are
    /// in the results when they came from them; a count the model added up itself is not.
    /// </summary>
    internal static IReadOnlyList<string> Unsupported(string? answer, string results)
    {
        if (string.IsNullOrEmpty(answer))
        {
            return [];
        }

        var held = Numbers().Matches(results).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        return Numbers().Matches(answer).Select(m => m.Value).Where(n => !held.Contains(n)).Distinct().ToList();
    }

    /// <summary>How the cache compares queries: lower case, one space between words, no punctuation at its ends.</summary>
    internal static string Normalise(string query)
    {
        var words = Spaces().Replace(query.Trim().ToLowerInvariant(), " ");
        return words.Trim(' ', '?', '!', '.', ',', ';', ':', '"', '\'', '«', '»', '“', '”', '„', '¿', '¡');
    }

    internal static string CacheKey(string normalised, string language) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(language + "\n" + normalised)));

    /// <summary>The salted hash an anonymous reader is kept as.</summary>
    public async Task<string> ClientHash(string client, CancellationToken cancellationToken)
    {
        var salt = options.ClientSalt ?? (await Settings(cancellationToken)).ClientSalt;
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(salt), Encoding.UTF8.GetBytes(client)));
    }

    /// <summary>The settings row, made from the configured defaults the first time it is needed.</summary>
    public async Task<AiSettingsRow> Settings(CancellationToken cancellationToken)
    {
        if (await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == AiSettingsRow.Only, cancellationToken) is { } row)
        {
            return row;
        }

        row = new AiSettingsRow
        {
            Id = AiSettingsRow.Only,
            SignedInDailyUsd = options.SignedInDailyUsd,
            SignedInModel = options.DefaultModel,
            AnonymousDailyUsd = options.AnonymousDailyUsd,
            AnonymousModel = options.DefaultModel,
            CacheDays = options.CacheDays,
            UpdatedAt = time.GetUtcNow(),
            ClientSalt = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
        };
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO ai_settings (id, signed_in_daily_usd, signed_in_model, anonymous_daily_usd, anonymous_model, cache_days, updated_at, client_salt)
            VALUES ({row.Id}, {row.SignedInDailyUsd}, {row.SignedInModel}, {row.AnonymousDailyUsd}, {row.AnonymousModel}, {row.CacheDays}, {row.UpdatedAt}, {row.ClientSalt})
            ON CONFLICT (id) DO NOTHING
            """, cancellationToken);
        return await db.AiSettings.AsNoTracking().FirstAsync(s => s.Id == AiSettingsRow.Only, cancellationToken);
    }

    /// <summary>The money left: the newest balance event's amount less what the questions after it cost.</summary>
    public async Task<AiBalance> Balance(CancellationToken cancellationToken)
    {
        var last = await db.AiBalanceEvents.AsNoTracking()
            .OrderByDescending(b => b.At).ThenByDescending(b => b.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null)
        {
            return new AiBalance(0, 0, 0, null, null, null);
        }

        var spent = await db.AiQuestions.Where(q => q.At >= last.At).SumAsync(q => q.CostUsd, cancellationToken);
        return new AiBalance(last.AmountUsd - spent, last.AmountUsd, spent, last.At, last.Kind, last.Note);
    }

    private async Task<AiLimitResponse> Limit(AiCaller caller, AiSettingsRow settings, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var mine = db.AiQuestions.Where(q => q.At >= today);
        mine = caller.AccountId is { } account
            ? mine.Where(q => q.AccountId == account)
            : mine.Where(q => q.ClientHash == caller.ClientHash);
        var spent = await mine.SumAsync(q => q.CostUsd, cancellationToken);
        var signedIn = caller.Tier == AiTiers.SignedIn;
        var daily = signedIn ? settings.SignedInDailyUsd : settings.AnonymousDailyUsd;
        return new AiLimitResponse(caller.Tier, daily, spent, !signedIn, today.AddDays(1));
    }

    private async Task<AiQuestion?> Cached(string normalised, string language, int days, CancellationToken cancellationToken)
    {
        if (days <= 0)
        {
            return null;
        }

        var since = time.GetUtcNow().AddDays(-days);
        var key = CacheKey(normalised, language);
        return await (
                from c in db.AiAnswerCache
                join q in db.AiQuestions on c.QuestionId equals q.Id
                where c.Key == key && c.At >= since
                select q)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task Remember(AiQuestion question, CancellationToken cancellationToken)
    {
        var key = CacheKey(question.Normalised, question.Language);
        db.AiQuestions.Add(question);
        await db.SaveChangesAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO ai_answer_cache (key, normalised, language, question_id, at)
            VALUES ({key}, {question.Normalised}, {question.Language}, {question.Id}, {question.At})
            ON CONFLICT (key) DO UPDATE SET question_id = excluded.question_id, at = excluded.at
            """, cancellationToken);
    }

    private async Task<AiSearchResponse> Kept(
        AiQuestion question,
        Stopwatch clock,
        AiLimitResponse? limit,
        CancellationToken cancellationToken,
        bool? found = null,
        IReadOnlyList<string>? unsupported = null)
    {
        question.DurationMs = (int)clock.ElapsedMilliseconds;
        if (db.Entry(question).State == EntityState.Detached)
        {
            db.AiQuestions.Add(question);
        }

        await db.SaveChangesAsync(CancellationToken.None);
        var cards = JsonSerializer.Deserialize(question.Cards, AppJsonSerializerContext.Default.IReadOnlyListAiCard) ?? [];
        var trace = JsonSerializer.Deserialize(question.Trace, AppJsonSerializerContext.Default.IReadOnlyListAiTraceStep) ?? [];
        return Respond(question, cards, trace, limit, found, unsupported);
    }

    private AiSearchResponse Respond(
        AiQuestion question,
        IReadOnlyList<AiCard> cards,
        IReadOnlyList<AiTraceStep> trace,
        AiLimitResponse? limit,
        bool? found,
        IReadOnlyList<string>? unsupported = null) => new(
        question.Id,
        question.State,
        question.Answer,
        found,
        cards,
        trace,
        new AiUsageResponse(question.InputTokens, question.CacheReadTokens, question.CacheWriteTokens, question.OutputTokens, question.Rounds),
        question.CostUsd,
        question.Cached,
        question.Model.Length > 0 ? question.Model : null,
        question.DurationMs,
        limit,
        unsupported is { Count: > 0 } ? unsupported : null,
        question.State == AiStates.Off || question.ConversationId is not { } conversation
            ? null
            : new AiConversationResponse(conversation, question.Turn,
                question.State == AiStates.Closed || question.ContextTokens >= options.ChatMostContextTokens));

    private static string? Field(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text
            ? text
            : null;

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Numbers();

    internal sealed record Asked(
        string State,
        string? Answer,
        bool? Found,
        IReadOnlyList<AiCard> Cards,
        IReadOnlyList<AiTraceStep> Trace,
        ModelUsage Usage,
        decimal Cost,
        int Rounds,
        IReadOnlyList<string> Unsupported)
    {
        /// <summary>The prompt the last call read: what the conversation weighs after this turn.</summary>
        public long ContextTokens { get; init; }
    }

    /// <summary>
    /// What the model is told. The same bytes for every question, so the provider reads it, with the
    /// tools before it, from its cache; the reader's language and query come in the first message.
    /// </summary>
    internal const string SystemPrompt =
        """
        You are the search of Essenthos, a Bible research site. The site compares the Hebrew, Aramaic and Greek originals with many translations word by word (each translated word is linked to the original words it renders), and has pages for the people, places and things of the text, their family trees and the events of the timeline.

        A reader typed a question or a search. Find what they want with the tools, which read the site's own data, then call answer exactly once.

        Rules:
        1. Every number, name, date, place and verse address in your answer must come from a tool result in this conversation. Never answer from memory, even when you are sure; look it up. If the tools do not hold the answer, set found to false and say so plainly in one sentence, then give the cards that come closest.
        2. Do not compute figures yourself: give the counts the tools give. When a word has several forms or a count can be read two ways, say what each number counts (for example: exactly this word N times; with its other forms M times).
        3. Answer in the reader's language (given as an ISO 639 code), briefly: one to three sentences, no preamble, no Markdown. Write names as the reader's language writes them when a tool gives that form.
        4. Cards are the site's pages that answer the question, best first, at most five; copy each url exactly as a tool gave it. The first card holds the answer itself: the record of the person or place the answer names (for "who was Joseph's father", Jacob's record), or the verse that says it; then the page of what was asked about. When the query is a plain search (words of a verse, a name, a story), the cards are the answer and answer may be null.
        5. Use as few tool calls as the question needs; call several tools in one turn when they do not depend on each other.

        How to find things:
        - Texts are named by id. If the reader names no text, use the main one of their language: ukr UBIO, rus RUSV, eng KJV, deu LUTH1912, spa RV1909, fra LSG1910, por BEREIA, pol UBG2018, ces BKR1613, zho CUV. Originals: BHSA (Hebrew Old Testament), NESTLE1904 (Greek New Testament), GRCBRENT (Septuagint). Call list_texts for any other.
        - A Strong number names one word of the original (G Greek, H Hebrew). For how a translation renders an original word: find the number (strong_search by the transliteration or an English meaning, e.g. agape, hesed, love), then strong_renderings with the text, and with word when the reader names the translated word.
        - How many times a translation prints a word, and which originals it translates: word_originals (its occurrences). search_verses counts verses, not occurrences.
        - For quoted or half-remembered words of a verse: search_verses in the text of the reader's language with the most distinctive words; then get_verses to read the verse when needed. When the words are not found there, try another text of the same language (ukr UKR1871 or NPU2022, eng WEB or BSB, deu ELB1905) or KJV before saying they are not in the Bible.
        - For a story, a parable or an event of the text: search_verses for its key words (in KJV when the reader's text gives nothing) and give its verses as cards; events only add dates.
        - For a person, place or thing: search_records, then get_record with the right slug (several records can share a name: pick by who they are). Family: get_record's relationships or family. Dates: events.
        """;
}

/// <param name="Available">What may still be spent; zero or less is <c>exhausted</c>.</param>
/// <param name="Amount">What the newest balance event set.</param>
/// <param name="Spent">What the questions since then cost.</param>
public sealed record AiBalance(decimal Available, decimal Amount, decimal Spent, DateTimeOffset? Since, string? Kind, string? Note);

/// <param name="Conversation">The conversation a follow-up continues, by the id of its first question; absent for a first question.</param>
public sealed record AiSearchRequest(string? Query, string? Language, Guid? Conversation = null);

/// <param name="Url">A page of the site, without the interface language's prefix: <c>/strong/G26?corpus=UBIO</c>.</param>
public sealed record AiCard(string Type, string Title, string Url, string Why);

/// <param name="Round">The call of the model that asked for it, from 1.</param>
/// <param name="Summary">What the tool gave back, in a line of English for the admins; <c>refused: …</c> when it refused.</param>
/// <param name="Result">The same as a kind and its figures, which the web words in the reader's language; null for a refusal, and for an answer that chose nothing out of more.</param>
public sealed record AiTraceStep(int Round, string Tool, JsonElement Arguments, string Summary, bool Error, AiStepResult? Result = null);

/// <summary>The kinds of <see cref="AiStepResult"/>, one per thing a step can come back with.</summary>
public static class AiStepKinds
{
    public const string Texts = "texts";
    public const string VersesRead = "verses-read";
    public const string VersesFound = "verses-found";
    public const string Entries = "entries";
    public const string Entry = "entry";
    public const string Renderings = "renderings";
    public const string Occurrences = "occurrences";
    public const string VerseWords = "verse-words";
    public const string Records = "records";
    public const string Record = "record";
    public const string Events = "events";
    public const string Family = "family";

    /// <summary>The answer kept some of the pages the searches found and left the rest.</summary>
    public const string Chosen = "chosen";
}

/// <summary>The units a search finds pages in, which a <see cref="AiStepKinds.Chosen"/> step counts.</summary>
public static class AiFoundUnits
{
    public const string Verse = "verse";
    public const string Record = "record";
    public const string Entry = "entry";
    public const string Event = "event";
}

/// <summary>
/// What one step of "how I found it" came back with, as figures rather than words, so the reader reads
/// it in their own language. Only the fields of its <see cref="Kind"/> are filled; names come as the
/// tools gave them (a record's name in the reader's language), verses as addresses the web names.
/// </summary>
public sealed record AiStepResult(string Kind)
{
    /// <summary>How many: texts, verses, entries, records, events, family ties, renderings, occurrences, words, or pages kept.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Count { get; init; }

    /// <summary>The text searched or read, by id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Number { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Lemma { get; init; }

    /// <summary>A record's or a person's name, as the tool gave it in the reader's language.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>The original a verse's words were read against, by id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Original { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Occurrences { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Relationships { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Events { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiVerse? Verse { get; init; }

    /// <summary>Chosen: how many pages of <see cref="Unit"/> the searches found, of which <see cref="Count"/> were kept.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Of { get; init; }

    /// <summary>Chosen: one of <see cref="AiFoundUnits"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }

    /// <summary>Chosen verses: the ones kept.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AiVerse>? Verses { get; init; }

    /// <summary>Chosen records, entries or events: the kept cards' titles.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Titles { get; init; }

    /// <summary>Chosen verses: the first few left out that hold every word searched for, though not side by side.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AiVerse>? Apart { get; init; }

    /// <summary>How many verses left out hold the words apart, of which <see cref="Apart"/> names the first few.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ApartCount { get; init; }
}

/// <summary>A verse as its text numbers it; the book by its canon ordinal, slug and English name, which the web names in the reader's language.</summary>
public sealed record AiVerse(int Book, string Slug, string Name, int Chapter, int Verse);

public sealed record AiUsageResponse(long InputTokens, long CacheReadTokens, long CacheWriteTokens, long OutputTokens, int Rounds);

/// <param name="SignInForMore">The reader is anonymous: signing in gives the larger limit.</param>
/// <param name="ResetsAt">When the day ends and the limit starts again (midnight UTC).</param>
public sealed record AiLimitResponse(string Tier, decimal DailyLimit, decimal SpentToday, bool SignInForMore, DateTimeOffset ResetsAt);

/// <param name="Id">The stored question; null when the AI search is off and nothing was kept.</param>
/// <param name="State">One of answered, no-answer, exhausted, limit, unavailable, off.</param>
/// <param name="Found">False when the model said the tools did not hold the answer; null when it did not say.</param>
/// <param name="Cost">What this question cost in US dollars; zero for a cached answer or a refusal.</param>
/// <param name="Limit">The reader's day, when the state is <c>limit</c>.</param>
/// <param name="UnsupportedNumbers">Numbers in the answer that no tool result holds, for the admins; null when there are none.</param>
/// <param name="Conversation">The conversation this question opened or continued; null when the AI search is off.</param>
public sealed record AiSearchResponse(
    Guid? Id,
    string State,
    string? Answer,
    bool? Found,
    IReadOnlyList<AiCard> Cards,
    IReadOnlyList<AiTraceStep> Trace,
    AiUsageResponse Usage,
    decimal Cost,
    bool Cached,
    string? Model,
    int DurationMs,
    AiLimitResponse? Limit,
    IReadOnlyList<string>? UnsupportedNumbers,
    AiConversationResponse? Conversation = null);

/// <param name="Id">The conversation, by the id of its first question: what a follow-up names to continue it.</param>
/// <param name="Turn">This question's place in it, from 1.</param>
/// <param name="Closed">The conversation is full and takes no further questions: a new one has to be started.</param>
public sealed record AiConversationResponse(Guid Id, int Turn, bool Closed);

/// <param name="State">ready, limit, exhausted or off.</param>
public sealed record AiStatusResponse(string State, string Tier, AiLimitResponse? Limit);
