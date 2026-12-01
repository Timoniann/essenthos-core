using System.Globalization;
using Essenthos.Core.Accounts;
using Essenthos.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// The AI search, and what its admins see and set.
///
///     POST /v1/ai/search                       a question, or a follow-up in a conversation: the answer, the cards, how it was found, what it cost
///     GET  /v1/ai/status                       what this reader may do now: ready, limit, exhausted or off
///     GET  /v1/admin/ai/balance                the money left, and since when
///     PUT  /v1/admin/ai/balance                "available $X from now", with a note
///     GET  /v1/admin/ai/balance/history        every setting and every automatic zeroing, newest first
///     GET  /v1/admin/ai/spend                  spend per day, tier and model
///     GET  /v1/admin/ai/settings               the daily limit and the model of each tier, the cache's days
///     PUT  /v1/admin/ai/settings               change any of them
///     POST /v1/admin/ai/questions/search       stored questions, filtered by date, tier, state and words
///     GET  /v1/admin/ai/questions/{id}         one question with its cards and its trace
///
/// A question answers 200 with a <c>state</c> whatever became of it, so the page can show the message and
/// the buttons the state calls for; only a malformed question is a 400, and a burst a 429.
/// </summary>
internal static class AiSearchEndpoints
{
    private const int PageSize = 50;

    /// <summary>The most an admin may set as the balance or as a daily limit, against a slip of the keyboard.</summary>
    private const decimal MostDollars = 100_000m;

    public static void MapAiSearch(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/ai/search", async (HttpContext context, AiSearch search, AiSearchRequest request) =>
        {
            if (request.Query?.Trim() is not { Length: > 0 } query)
            {
                return Results.BadRequest(new ProblemResponse("Ask something: {\"query\": \"…\", \"language\": \"uk\"}."));
            }

            if (query.Length > AiLimits.Query)
            {
                return Results.BadRequest(new ProblemResponse($"A question is at most {AiLimits.Query} characters."));
            }

            var language = Language(request.Language);
            if (language is null)
            {
                return Results.BadRequest(new ProblemResponse("A language is a two- or three-letter code, as uk or ukr."));
            }

            var caller = await Caller(context, search);
            if (request.Conversation is not { } conversation)
            {
                return Results.Ok(await search.Search(query, language, caller, context.RequestAborted));
            }

            return await search.Continue(conversation, query, language, caller, context.RequestAborted) is { } response
                ? Results.Ok(response)
                : Results.NotFound(new ProblemResponse("There is no such conversation of yours: start a new one."));
        }).RequireRateLimiting(RateLimits.Ai);

        routes.MapGet("/ai/status", async (HttpContext context, AiSearch search) =>
            Results.Ok(await search.Status(await Caller(context, search), context.RequestAborted)));

        var admin = routes.MapGroup("/admin/ai").AdminsOnly();

        admin.MapGet("/balance", async (HttpContext context, AiSearch search) =>
            Results.Ok(Describe(await search.Balance(context.RequestAborted))));

        admin.MapPut("/balance", async (HttpContext context, AiSearch search, AccountsDbContext db, AiBalanceUpdate update) =>
        {
            if (update.Amount is not { } amount || amount < 0 || amount > MostDollars)
            {
                return Results.BadRequest(new ProblemResponse($"The amount is dollars from 0 to {MostDollars:0}."));
            }

            var note = update.Note?.Trim();
            if (note is { Length: > AiLimits.Note })
            {
                return Results.BadRequest(new ProblemResponse($"A note is at most {AiLimits.Note} characters."));
            }

            var me = context.User.AccountId();
            var name = await db.Accounts.Where(a => a.Id == me).Select(a => a.DisplayName).FirstOrDefaultAsync(context.RequestAborted) ?? "";
            var before = await search.Balance(context.RequestAborted);
            var now = DateTimeOffset.UtcNow;
            db.AiBalanceEvents.Add(new AiBalanceEvent
            {
                At = now,
                Kind = AiBalanceEvent.Set,
                AmountUsd = Math.Round(amount, 6),
                Note = note is { Length: > 0 } ? note : null,
                ActorId = me,
                ActorName = name,
            });
            db.AdminActions.Add(AdminEndpoints.Action(name, me, AdminAction.AiBalance, now,
                before: before.Available.ToString("0.######", CultureInfo.InvariantCulture),
                after: amount.ToString("0.######", CultureInfo.InvariantCulture)));
            await db.SaveChangesAsync(context.RequestAborted);
            return Results.Ok(Describe(await search.Balance(context.RequestAborted)));
        });

        admin.MapGet("/balance/history", async (HttpContext context, AccountsDbContext db, int? skip) =>
        {
            var total = await db.AiBalanceEvents.CountAsync(context.RequestAborted);
            var page = await db.AiBalanceEvents.AsNoTracking()
                .OrderByDescending(b => b.At).ThenByDescending(b => b.Id)
                .Skip(Math.Max(skip ?? 0, 0))
                .Take(PageSize)
                .ToListAsync(context.RequestAborted);

            // What was spent while each one stood: from it to the one after it, or to now.
            var items = new List<AiBalanceEventResponse>(page.Count);
            foreach (var entry in page)
            {
                var next = await db.AiBalanceEvents
                    .Where(b => b.At > entry.At || (b.At == entry.At && b.Id > entry.Id))
                    .OrderBy(b => b.At).ThenBy(b => b.Id)
                    .Select(b => (DateTimeOffset?)b.At)
                    .FirstOrDefaultAsync(context.RequestAborted);
                var spent = await db.AiQuestions
                    .Where(q => q.At >= entry.At && (next == null || q.At < next))
                    .SumAsync(q => q.CostUsd, context.RequestAborted);
                items.Add(new AiBalanceEventResponse(entry.Id, entry.At, entry.Kind, entry.AmountUsd, entry.Note, entry.ActorName, spent, next));
            }

            return Results.Ok(new AiBalanceHistoryResponse(items, total));
        });

        admin.MapGet("/spend", async (HttpContext context, AccountsDbContext db, DateOnly? from, DateOnly? to) =>
        {
            var last = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var first = from ?? last.AddDays(-29);
            var start = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var end = new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            // The accounts context names columns in snake case, and reads a query's columns by the same names.
            var rows = await db.Database.SqlQuery<AiSpendRow>(
                $"""
                SELECT (at AT TIME ZONE 'UTC')::date AS day, tier AS tier, model AS model,
                       count(*)::int AS questions,
                       count(*) FILTER (WHERE state = 'answered' AND NOT cached)::int AS answered,
                       count(*) FILTER (WHERE cached)::int AS cached,
                       count(*) FILTER (WHERE state IN ('limit', 'exhausted', 'unavailable', 'closed'))::int AS refused,
                       coalesce(sum(cost_usd), 0) AS cost_usd,
                       coalesce(sum(input_tokens), 0)::bigint AS input_tokens,
                       coalesce(sum(cache_read_tokens), 0)::bigint AS cache_read_tokens,
                       coalesce(sum(cache_write_tokens), 0)::bigint AS cache_write_tokens,
                       coalesce(sum(output_tokens), 0)::bigint AS output_tokens
                FROM ai_question
                WHERE at >= {start} AND at < {end}
                GROUP BY 1, 2, 3
                ORDER BY 1 DESC, 2, 3
                """).ToListAsync(context.RequestAborted);
            return Results.Ok(new AiSpendResponse(first, last, rows, rows.Sum(r => r.CostUsd), rows.Sum(r => r.Questions)));
        });

        admin.MapGet("/settings", async (HttpContext context, AiSearch search, ModelPrices prices) =>
            Results.Ok(Describe(await search.Settings(context.RequestAborted), prices)));

        admin.MapPut("/settings", async (HttpContext context, AiSearch search, AccountsDbContext db, ModelPrices prices, AiSettingsUpdate update) =>
        {
            var current = await search.Settings(context.RequestAborted);
            var row = await db.AiSettings.FirstAsync(s => s.Id == AiSettingsRow.Only, context.RequestAborted);
            foreach (var (tier, given) in new[] { (AiTiers.SignedIn, update.SignedIn), (AiTiers.Anonymous, update.Anonymous) })
            {
                if (given is null)
                {
                    continue;
                }

                if (given.DailyLimit is { } limit && (limit < 0 || limit > MostDollars))
                {
                    return Results.BadRequest(new ProblemResponse($"A daily limit is dollars from 0 to {MostDollars:0}."));
                }

                if (given.Model is { } chosen && !prices.Knows(chosen))
                {
                    return Results.BadRequest(new ProblemResponse($"The model is one of: {string.Join(", ", prices.Models)}."));
                }

                if (tier == AiTiers.SignedIn)
                {
                    row.SignedInDailyUsd = given.DailyLimit ?? row.SignedInDailyUsd;
                    row.SignedInModel = given.Model ?? row.SignedInModel;
                }
                else
                {
                    row.AnonymousDailyUsd = given.DailyLimit ?? row.AnonymousDailyUsd;
                    row.AnonymousModel = given.Model ?? row.AnonymousModel;
                }
            }

            if (update.CacheDays is { } days)
            {
                if (days is < 0 or > 365)
                {
                    return Results.BadRequest(new ProblemResponse("A cached answer is kept 0 to 365 days."));
                }

                row.CacheDays = days;
            }

            var me = context.User.AccountId();
            var name = await db.Accounts.Where(a => a.Id == me).Select(a => a.DisplayName).FirstOrDefaultAsync(context.RequestAborted) ?? "";
            var now = DateTimeOffset.UtcNow;
            row.UpdatedAt = now;
            row.UpdatedBy = name;
            db.AdminActions.Add(AdminEndpoints.Action(name, me, AdminAction.AiSettings, now, before: Summary(current), after: Summary(row)));
            await db.SaveChangesAsync(context.RequestAborted);
            return Results.Ok(Describe(row, prices));
        });

        admin.MapPost("/questions/search", async (HttpContext context, AccountsDbContext db, AiQuestionQuery search) =>
        {
            var query = db.AiQuestions.AsNoTracking();
            if (search.From is { } from)
            {
                var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                query = query.Where(q => q.At >= start);
            }

            if (search.To is { } to)
            {
                var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                query = query.Where(q => q.At < end);
            }

            if (search.Tier is { Length: > 0 } tier)
            {
                query = query.Where(q => q.Tier == tier);
            }

            if (search.State is { Length: > 0 } state)
            {
                query = query.Where(q => q.State == state);
            }

            if (search.Cached is { } cached)
            {
                query = query.Where(q => q.Cached == cached);
            }

            if (search.Conversation is { } conversation)
            {
                query = query.Where(q => q.ConversationId == conversation || q.Id == conversation);
            }

            if (search.Account is { } account)
            {
                query = query.Where(q => q.AccountId == account);
            }

            if (search.Q?.Trim() is { Length: > 0 } words)
            {
                var pattern = $"%{AdminEndpoints.Like(words)}%";
                query = query.Where(q => EF.Functions.ILike(q.Query, pattern) || (q.Answer != null && EF.Functions.ILike(q.Answer, pattern)));
            }

            var total = await query.CountAsync(context.RequestAborted);
            var page = await query
                .OrderByDescending(q => q.At)
                .Skip(Math.Max(search.Skip ?? 0, 0))
                .Take(PageSize)
                .Select(q => new AiQuestionSummaryResponse(
                    q.Id, q.At, q.Tier, q.AccountId,
                    db.Accounts.Where(a => a.Id == q.AccountId).Select(a => a.DisplayName).FirstOrDefault(),
                    q.Query, q.Language, q.State,
                    q.Answer != null && q.Answer.Length > 200 ? q.Answer.Substring(0, 200) : q.Answer,
                    q.Model, q.CostUsd, q.Cached, q.Rounds, q.DurationMs, q.ConversationId, q.Turn))
                .ToListAsync(context.RequestAborted);
            return Results.Ok(new AiQuestionsResponse(page, total));
        });

        admin.MapGet("/questions/{id:guid}", async (Guid id, HttpContext context, AccountsDbContext db) =>
        {
            if (await db.AiQuestions.AsNoTracking().FirstOrDefaultAsync(q => q.Id == id, context.RequestAborted) is not { } question)
            {
                return Results.NotFound(new ProblemResponse("There is no such question."));
            }

            var name = question.AccountId is { } account
                ? await db.Accounts.Where(a => a.Id == account).Select(a => a.DisplayName).FirstOrDefaultAsync(context.RequestAborted)
                : null;
            return Results.Ok(new AiQuestionResponse(
                question.Id, question.At, question.Tier, question.AccountId, name, question.ClientHash, question.Query, question.Language,
                question.State, question.Answer,
                System.Text.Json.JsonSerializer.Deserialize(question.Cards, AppJsonSerializerContext.Default.IReadOnlyListAiCard) ?? [],
                System.Text.Json.JsonSerializer.Deserialize(question.Trace, AppJsonSerializerContext.Default.IReadOnlyListAiTraceStep) ?? [],
                question.Model,
                new AiUsageResponse(question.InputTokens, question.CacheReadTokens, question.CacheWriteTokens, question.OutputTokens, question.Rounds),
                question.CostUsd, question.Cached, question.CachedFrom, question.DurationMs, question.Error,
                question.ConversationId, question.Turn, question.ContextTokens));
        });
    }

    /// <summary>A signed-in reader by account; anyone else by the salted hash of the address the rate limits count.</summary>
    private static async Task<AiCaller> Caller(HttpContext context, AiSearch search) =>
        context.User.Identity?.IsAuthenticated == true
            ? AiCaller.SignedIn(context.User.AccountId())
            : AiCaller.Anonymous(await search.ClientHash(RateLimits.Client(context), context.RequestAborted));

    /// <summary>The reader's language as the corpus spells it; English when none is given.</summary>
    internal static string? Language(string? asked)
    {
        if (string.IsNullOrWhiteSpace(asked))
        {
            return "eng";
        }

        var code = LanguageCodes.Normalise(asked)!;
        return code.Length is >= 2 and <= 3 && code.All(char.IsAsciiLetterLower) ? code : null;
    }

    private static AiBalanceResponse Describe(AiBalance balance) =>
        new(balance.Available, balance.Amount, balance.Spent, balance.Since, balance.Kind, balance.Note);

    private static AiSettingsResponse Describe(AiSettingsRow row, ModelPrices prices) => new(
        new AiTierSettings(row.SignedInDailyUsd, row.SignedInModel),
        new AiTierSettings(row.AnonymousDailyUsd, row.AnonymousModel),
        row.CacheDays,
        prices.Models.ToList(),
        row.UpdatedAt,
        row.UpdatedBy);

    private static string Summary(AiSettingsRow row) => string.Create(CultureInfo.InvariantCulture,
        $"signed-in ${row.SignedInDailyUsd:0.##}/day {row.SignedInModel}; anonymous ${row.AnonymousDailyUsd:0.##}/day {row.AnonymousModel}; cache {row.CacheDays} days");
}

/// <param name="Amount">Dollars available from now on, whatever was left before.</param>
internal record AiBalanceUpdate(decimal? Amount, string? Note);

/// <param name="Available">What may still be spent; zero or less and every question is answered <c>exhausted</c>.</param>
/// <param name="Amount">What the newest event set: an admin's amount, or 0 when the provider said the credit ran out.</param>
/// <param name="Spent">Spent since then.</param>
/// <param name="Since">When the newest event was; null before the balance was ever set.</param>
/// <param name="Kind"><c>set</c> or <c>exhausted</c>.</param>
internal record AiBalanceResponse(decimal Available, decimal Amount, decimal Spent, DateTimeOffset? Since, string? Kind, string? Note);

/// <param name="Spent">Spent while this one stood.</param>
/// <param name="Until">When the next one replaced it; null for the one standing now.</param>
internal record AiBalanceEventResponse(long Id, DateTimeOffset At, string Kind, decimal Amount, string? Note, string? ActorName, decimal Spent, DateTimeOffset? Until);

internal record AiBalanceHistoryResponse(IReadOnlyList<AiBalanceEventResponse> Items, int Total);

/// <param name="Answered">Answered by the model (cached answers are counted apart).</param>
/// <param name="Refused">Refused for the reader's limit, the balance, or a provider failure.</param>
internal record AiSpendRow(
    DateOnly Day,
    string Tier,
    string Model,
    int Questions,
    int Answered,
    int Cached,
    int Refused,
    decimal CostUsd,
    long InputTokens,
    long CacheReadTokens,
    long CacheWriteTokens,
    long OutputTokens);

internal record AiSpendResponse(DateOnly From, DateOnly To, IReadOnlyList<AiSpendRow> Rows, decimal CostUsd, int Questions);

internal record AiTierSettings(decimal? DailyLimit, string? Model);

internal record AiSettingsUpdate(AiTierSettings? SignedIn, AiTierSettings? Anonymous, int? CacheDays);

/// <param name="Models">The models an admin may choose: those the price table knows.</param>
internal record AiSettingsResponse(
    AiTierSettings SignedIn,
    AiTierSettings Anonymous,
    int CacheDays,
    IReadOnlyList<string> Models,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy);

/// <param name="From">The first day, inclusive, in UTC.</param>
/// <param name="To">The last day, inclusive, in UTC.</param>
/// <param name="Q">Words in the question or the answer.</param>
/// <param name="Conversation">Every question of one conversation, by the id of its first.</param>
internal record AiQuestionQuery(
    DateOnly? From, DateOnly? To, string? Tier, string? State, bool? Cached, Guid? Account, string? Q, int? Skip, Guid? Conversation = null);

internal record AiQuestionSummaryResponse(
    Guid Id,
    DateTimeOffset At,
    string Tier,
    Guid? AccountId,
    string? AccountName,
    string Query,
    string Language,
    string State,
    string? Answer,
    string Model,
    decimal Cost,
    bool Cached,
    int Rounds,
    int DurationMs,
    Guid? ConversationId,
    int Turn);

internal record AiQuestionsResponse(IReadOnlyList<AiQuestionSummaryResponse> Items, int Total);

internal record AiQuestionResponse(
    Guid Id,
    DateTimeOffset At,
    string Tier,
    Guid? AccountId,
    string? AccountName,
    string? ClientHash,
    string Query,
    string Language,
    string State,
    string? Answer,
    IReadOnlyList<AiCard> Cards,
    IReadOnlyList<AiTraceStep> Trace,
    string Model,
    AiUsageResponse Usage,
    decimal Cost,
    bool Cached,
    Guid? CachedFrom,
    int DurationMs,
    string? Error,
    Guid? ConversationId,
    int Turn,
    long ContextTokens);
