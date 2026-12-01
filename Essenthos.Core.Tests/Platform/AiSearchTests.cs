using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Essenthos.Core.Accounts;
using Essenthos.Core.Ai;
using Essenthos.Core.Configuration;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Essenthos.Core.Tests.Platform;

/// <summary>The parts of the AI search that need no database: prices, the key's line, the request layout, the checks on an answer.</summary>
public sealed class AiSearchRulesTests
{
    private static readonly ModelPrices Prices = ModelPrices.Read(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Prices:claude-haiku-5-5:Input"] = "0.10",
            ["Ai:Prices:claude-haiku-5-5:Output"] = "0.50",
            ["Ai:Prices:claude-haiku-5-5:CacheRead"] = "0.01",
            ["Ai:Prices:claude-haiku-5-5:Long:Over"] = "100000",
            ["Ai:Prices:claude-haiku-5-5:Long:Input"] = "0.50",
            ["Ai:Prices:claude-haiku-5-5:Long:Output"] = "2.50",
            ["Ai:Prices:claude-haiku-5-5:Long:CacheRead"] = "0.05",
        })
        .Build());

    [Fact]
    public void ACallCostsItsTokensAtTheModelsPricesAndAPromptOverTheStepCostsTheLongPriceForAll()
    {
        // 10k fresh, 2k written to the cache at a quarter more, 30k read from it, 500 written out.
        Prices.Cost("claude-haiku-5-5", new ModelUsage(10_000, 30_000, 2_000, 500))
            .Should().Be((10_000 * 0.10m + 2_000 * 0.125m + 30_000 * 0.01m + 500 * 0.50m) / 1_000_000m);
        Prices.Cost("claude-haiku-5-5", new ModelUsage(100_001, 0, 0, 1_000))
            .Should().Be(Math.Round((100_001 * 0.50m + 1_000 * 2.50m) / 1_000_000m, 6));
        Prices.Knows("claude-unpriced").Should().BeFalse();
        Prices.Invoking(p => p.Cost("claude-unpriced", ModelUsage.None)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TheKeyIsTheValueOfItsOwnLineUnquoted()
    {
        AnthropicKey.FromEnvFile(["ESSENTHOS_DB_PASSWORD=x", "ANTHROPIC_API_KEY_OLD=no", " ANTHROPIC_API_KEY = \"k-1\" "]).Should().Be("k-1");
        AnthropicKey.FromEnvFile(["ANTHROPIC_API_KEY=", "# ANTHROPIC_API_KEY=commented"]).Should().BeNull();
    }

    [Fact]
    public void TheKeyInConfigurationWinsOverTheFile()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [AnthropicKey.Name] = "from-environment" })
            .Build();
        AnthropicKey.Find(configuration, Path.GetTempPath()).Should().Be("from-environment");
    }

    [Fact]
    public void TheToolsTheInstructionsAndTheLastBlockOfTheConversationEachCloseACachedPrefix()
    {
        var tools = new SearchTools(new NoApi()).Definitions;
        var request = new ModelRequest("claude-haiku-5-5", "instructions", tools,
        [
            ModelMessage.User("question"),
            new ModelMessage(ModelRole.Assistant, [new ToolCallPart("call-1", "get_record", JsonDocument.Parse("""{"slug":"joseph"}""").RootElement)]),
            new ModelMessage(ModelRole.User, [new ToolResultPart("call-1", "{}"), new TextPart("last turn")]),
        ], 4096, Effort: "low");

        var body = JsonSerializer.SerializeToElement(AnthropicLanguageModel.Parameters(request).RawBodyData);

        var sent = body.GetProperty("tools").EnumerateArray().ToList();
        sent.Select(t => t.GetProperty("name").GetString()).Should().Equal(tools.Select(t => t.Name));
        sent[..^1].Select(t => t.TryGetProperty("cache_control", out _)).Should().OnlyContain(cached => !cached);
        sent[^1].TryGetProperty("cache_control", out _).Should().BeTrue();
        body.GetProperty("system")[0].TryGetProperty("cache_control", out _).Should().BeTrue();
        var messages = body.GetProperty("messages").EnumerateArray().ToList();
        messages[0].GetProperty("content")[0].TryGetProperty("cache_control", out _).Should().BeFalse();
        var last = messages[^1].GetProperty("content").EnumerateArray().ToList();
        last[0].TryGetProperty("cache_control", out _).Should().BeFalse();
        last[^1].TryGetProperty("cache_control", out _).Should().BeTrue();
        body.GetProperty("output_config").GetProperty("effort").GetString().Should().Be("low");
        body.GetProperty("model").GetString().Should().Be("claude-haiku-5-5");

        var uncached = JsonSerializer.SerializeToElement(AnthropicLanguageModel.Parameters(request with { CacheStablePrefix = false }).RawBodyData);
        uncached.GetRawText().Should().NotContain("cache_control");
    }

    [Fact]
    public void EveryToolHasAnObjectSchemaAndAnswerComesLast()
    {
        var tools = new SearchTools(new NoApi()).Definitions;
        tools.Should().OnlyContain(t => t.InputSchema.GetProperty("type").GetString() == "object" && t.Description.Length > 20);
        tools.Select(t => t.Name).Should().OnlyHaveUniqueItems();
        tools[^1].Name.Should().Be(SearchTools.Answer);
    }

    [Fact]
    public void ARangeOfVersesIsWrittenOutAndAListIsCapped()
    {
        SearchTools.Expand("john:3:16-18, genesis:1:1").Should().Equal("john:3:16", "john:3:17", "john:3:18", "genesis:1:1");
        FluentActions.Invoking(() => SearchTools.Expand("psalms:119:1-176")).Should().Throw<Exception>();
        FluentActions.Invoking(() => SearchTools.Expand(" , ")).Should().Throw<Exception>();
    }

    [Fact]
    public void TheCacheReadsAQueryInLowerCaseWithOneSpaceAndNoPunctuationAtItsEnds()
    {
        AiSearch.Normalise("  Хто   був батьком Йосипа? ").Should().Be("хто був батьком йосипа");
        AiSearch.Normalise("«Love»!").Should().Be("love");
        AiSearch.CacheKey("love", "eng").Should().NotBe(AiSearch.CacheKey("love", "ukr"), "an answer is in the reader's language");
    }

    [Fact]
    public async Task AVerseSearchGivesItsCountAsFiguresAndEachVerseItFoundWithHowItHeldTheWords()
    {
        var outcome = await new SearchTools(new CannedApi(ShieldOfFaith)).Call(
            "search_verses", JsonDocument.Parse("""{"text":"UBIO","query":"щит віри"}""").RootElement, "ukr", CancellationToken.None);

        outcome.Summary.Should().Be("\"щит віри\" in UBIO: 3 verses", "the admins keep the English line");
        outcome.Result.Should().BeEquivalentTo(new AiStepResult(AiStepKinds.VersesFound) { Count = 3, Text = "UBIO" });
        outcome.Found.Should().Equal(
            new ToolFound("/verse/ephesians/6/16", AiFoundUnits.Verse, new AiVerse(49, "ephesians", "Ephesians", 6, 16), "phrase"),
            new ToolFound("/verse/romans/3/3", AiFoundUnits.Verse, new AiVerse(45, "romans", "Romans", 3, 3), "all"),
            new ToolFound("/verse/leviticus/26/22", AiFoundUnits.Verse, new AiVerse(3, "leviticus", "Leviticus", 26, 22), "all"));
    }

    [Fact]
    public void TheAnswerSaysWhatItKeptOfWhatTheSearchesFoundAndWhichLeftOutHoldTheWordsApart()
    {
        var found = new[]
        {
            new ToolFound("/verse/ephesians/6/16", AiFoundUnits.Verse, new AiVerse(49, "ephesians", "Ephesians", 6, 16), "phrase"),
            new ToolFound("/verse/romans/3/3", AiFoundUnits.Verse, new AiVerse(45, "romans", "Romans", 3, 3), "all"),
            new ToolFound("/verse/leviticus/26/22", AiFoundUnits.Verse, new AiVerse(3, "leviticus", "Leviticus", 26, 22), "all"),
            new ToolFound("/verse/ephesians/6/16", AiFoundUnits.Verse, new AiVerse(49, "ephesians", "Ephesians", 6, 16)),
        };
        var cards = new[]
        {
            new AiCard("verse", "Ефесян 6:16", "/verse/ephesians/6/16", "the shield of faith"),
            new AiCard("search", "щит віри", "/search?q=щит віри&corpus=UBIO", "every verse"),
        };

        var chosen = AiSearch.Chosen(cards, found);

        chosen.Should().BeEquivalentTo(new AiStepResult(AiStepKinds.Chosen)
        {
            Count = 1,
            Of = 3,
            Unit = AiFoundUnits.Verse,
            Verses = [new AiVerse(49, "ephesians", "Ephesians", 6, 16)],
            Apart = [new AiVerse(45, "romans", "Romans", 3, 3), new AiVerse(3, "leviticus", "Leviticus", 26, 22)],
            ApartCount = 2,
        }, "a verse read again is one verse, and the search page is not a verse");

        AiSearch.Chosen([cards[0]], found.Take(1).ToArray()).Should().BeNull("nothing found was left out");
        AiSearch.Chosen([cards[1]], found).Should().BeNull("no card is a page a search found");

        var records = new[]
        {
            new ToolFound("/people/joseph", AiFoundUnits.Record),
            new ToolFound("/people/joseph-2", AiFoundUnits.Record),
        };
        AiSearch.Chosen([new AiCard("record", "Яків", "/people/jacob", ""), new AiCard("record", "Йосип", "/people/joseph", "")], records)
            .Should().BeEquivalentTo(new AiStepResult(AiStepKinds.Chosen) { Count = 1, Of = 2, Unit = AiFoundUnits.Record, Titles = ["Йосип"] });
    }

    [Fact]
    public void AStepsResultIsSentWithOnlyItsOwnFieldsAndAStepStoredWithoutOneStillReads()
    {
        var step = new AiTraceStep(2, "search_verses", JsonDocument.Parse("{}").RootElement, "3 verses", false,
            new AiStepResult(AiStepKinds.VersesFound) { Count = 3, Text = "UBIO" });
        JsonSerializer.Serialize(step, AppJsonSerializerContext.Default.AiTraceStep)
            .Should().Contain("\"result\":{\"kind\":\"verses-found\",\"count\":3,\"text\":\"UBIO\"}");

        var stored = JsonSerializer.Deserialize("""[{"round":1,"tool":"answer","arguments":{},"summary":"answered","error":false}]""",
            AppJsonSerializerContext.Default.IReadOnlyListAiTraceStep)!;
        stored.Single().Result.Should().BeNull();
    }

    private const string ShieldOfFaith =
        """
        {"total":3,"partial":false,"suggestion":null,"items":[
          {"corpus":"UBIO","book":{"ordinal":49,"name":"Ephesians","slug":"ephesians"},"chapter":6,"verse":16,"snippet":"візьміть <em>щита</em> <em>віри</em>","match":"phrase","canonicalChapter":6,"canonicalVerse":16},
          {"corpus":"UBIO","book":{"ordinal":45,"name":"Romans","slug":"romans"},"chapter":3,"verse":3,"snippet":"не <em>вірували</em> ... <em>знищить</em>","match":"all","canonicalChapter":3,"canonicalVerse":3},
          {"corpus":"UBIO","book":{"ordinal":3,"name":"Leviticus","slug":"leviticus"},"chapter":26,"verse":22,"snippet":"<em>звірину</em> ... <em>винищить</em>","match":"all","canonicalChapter":26,"canonicalVerse":22}]}
        """;

    [Fact]
    public void ANumberNoToolResultHoldsIsReported()
    {
        AiSearch.Unsupported("G26 is rendered «любов» 57 times; with its forms 109.", """{"number":"G26","renderings":["любов ×57"],"containingIt":110}""")
            .Should().Equal("109");
        AiSearch.Unsupported(null, "1").Should().BeEmpty();
    }

    [Fact]
    public void ARouteIsFoundByItsParametersWhateverTheirConstraints()
    {
        LocalApi.Key("/v1/parallel/{book}/{chapter:int}").Should().Be("/v1/parallel/{book}/{chapter}");
        LocalApi.Key("/v1/admin/ai/questions/{id:guid}").Should().Be("/v1/admin/ai/questions/{id}");
        LocalApi.Key("/v1/strong/{number}").Should().Be("/v1/strong/{number}");
    }

    [Fact]
    public async Task AToolThatFailsIsARefusedCallTheModelCanReadNotAFailedSearch()
    {
        var outcome = await new SearchTools(new FailingApi()).Call("get_record", JsonDocument.Parse("""{"slug":"joseph"}""").RootElement, "eng", CancellationToken.None);
        outcome.IsError.Should().BeTrue();
        outcome.Content.Should().Contain("failed");
        outcome.Summary.Should().Contain("InvalidOperationException");
    }

    [Fact]
    public void ALanguageIsRespelledAsTheCorpusSpellsItAndAnythingElseIsRefused()
    {
        AiSearchEndpoints.Language("uk").Should().Be("ukr");
        AiSearchEndpoints.Language(null).Should().Be("eng");
        AiSearchEndpoints.Language("pol").Should().Be("pol");
        AiSearchEndpoints.Language("x'; drop").Should().BeNull();
    }

    private sealed class NoApi : ILocalApi
    {
        public Task<LocalAnswer> Get(string route, IReadOnlyDictionary<string, string>? values, string? query, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class CannedApi(string body) : ILocalApi
    {
        public Task<LocalAnswer> Get(string route, IReadOnlyDictionary<string, string>? values, string? query, CancellationToken cancellationToken) =>
            Task.FromResult(new LocalAnswer(200, body));
    }

    private sealed class FailingApi : ILocalApi
    {
        public Task<LocalAnswer> Get(string route, IReadOnlyDictionary<string, string>? values, string? query, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No GET endpoint is mapped there.");
    }
}

/// <summary>
/// The AI search against a real accounts database, with a scripted model and scripted tools: the loop,
/// its round cap, the cache, the money and the reader's day, the provider's "no credit", and the admin
/// endpoints that set and read all of it.
/// </summary>
public sealed class AiSearchStoreTests : IAsyncLifetime
{
    private static readonly string DatabaseName = $"essenthos_app_ai_test_{Environment.ProcessId}";

    private static readonly AiOptions Options = new(
        Enabled: true, DefaultModel: "claude-haiku-5-5", MaxRounds: 4, MaxTokens: 1024, Effort: "low",
        MostPerQuestionUsd: 1m, SignedInDailyUsd: 0.50m, AnonymousDailyUsd: 0.20m, CacheDays: 7, ClientSalt: null);

    private static readonly ModelPrices Prices = new(new Dictionary<string, ModelPrice>
    {
        ["claude-haiku-5-5"] = new(0.10m, 0.50m, 0.01m),
        ["claude-sonnet-5-5"] = new(2m, 10m, 0.10m),
    });

    private string _connectionString = string.Empty;

    public async Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DatabaseConnection.ConnectionStringKey] = $"{WitnessDatabase.TestServer};Database=postgres",
            })
            .AddUserSecrets(typeof(AiSearchStoreTests).Assembly)
            .AddEnvironmentVariables()
            .Build();

        _connectionString = new NpgsqlConnectionStringBuilder(DatabaseConnection.Read(configuration)) { Database = DatabaseName }
            .ConnectionString;

        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_connectionString.Length == 0)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
    }

    private AccountsDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AccountsDbContext>().UseNpgsql(_connectionString).Options);

    private AiSearch Search(AccountsDbContext db, ILanguageModel model, ISearchTools? tools = null, AiOptions? options = null) =>
        new(model, tools ?? new ScriptedTools(), Prices, options ?? Options, db, TimeProvider.System, NullLogger<AiSearch>.Instance);

    private async Task SetBalance(decimal amount)
    {
        await using var db = NewContext();
        db.AiBalanceEvents.Add(new AiBalanceEvent { At = DateTimeOffset.UtcNow, Kind = AiBalanceEvent.Set, AmountUsd = amount });
        await db.SaveChangesAsync();
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ModelReply Calls(params ToolCallPart[] calls) =>
        new(calls, ModelReply.Tool, new ModelUsage(1_000, 3_000, 0, 100), "claude-haiku-5-5");

    private static ToolCallPart Call(string name, string input) => new("call-" + Guid.NewGuid().ToString("N")[..8], name, Json(input));

    private static ToolCallPart AnswerCall(string answer, params (string Type, string Url)[] cards) =>
        Call(SearchTools.Answer, JsonSerializer.Serialize(new
        {
            answer,
            found = true,
            cards = cards.Select(c => new { type = c.Type, title = c.Url, url = c.Url, why = "because" }),
        }));

    [Fact]
    public async Task TheModelCallsToolsReadsTheirResultsAndAnswersWithCardsOnlyForPagesAToolNamed()
    {
        await SetBalance(10);
        var model = new ScriptedModel(
            _ => Calls(Call("search_records", """{"query":"Joseph"}"""), Call("strong_entry", """{"number":"G26"}""")),
            request =>
            {
                var results = request.Messages[^1].Parts.OfType<ToolResultPart>().ToList();
                results.Should().HaveCount(2, "both calls of one turn come back in one message");
                return Calls(AnswerCall("Joseph's father was Jacob (Genesis 30:24).",
                    ("record", "/people/jacob"), ("record", "/people/invented"), ("verse", "/verse/genesis/30/24")));
            });

        await using var db = NewContext();
        var response = await Search(db, model).Search("Хто батько Йосипа?", "ukr", AiCaller.SignedIn(await NewAccount()), CancellationToken.None);

        response.State.Should().Be(AiStates.Answered);
        response.Answer.Should().Be("Joseph's father was Jacob (Genesis 30:24).");
        response.Cards.Select(c => c.Url).Should().Equal(["/people/jacob", "/verse/genesis/30/24"], "a page no tool named is dropped");
        response.Trace.Select(t => t.Tool).Should().Equal("search_records", "strong_entry", SearchTools.Answer);
        response.Trace[0].Round.Should().Be(1);
        response.Trace[0].Result.Should().BeEquivalentTo(new AiStepResult(AiStepKinds.Records) { Count = 2 });
        response.Trace[^1].Result.Should().BeEquivalentTo(
            new AiStepResult(AiStepKinds.Chosen) { Count = 1, Of = 2, Unit = AiFoundUnits.Record, Titles = ["/people/jacob"] },
            "Jacob was kept of the two records the searches found");
        response.Usage.Rounds.Should().Be(2);
        response.Usage.InputTokens.Should().Be(2_000);
        response.Usage.CacheReadTokens.Should().Be(6_000);
        response.Cost.Should().Be(2 * Prices.Cost("claude-haiku-5-5", new ModelUsage(1_000, 3_000, 0, 100)));
        response.UnsupportedNumbers.Should().Equal(["24"], "the scripted tools gave no verse 30:24");
        response.Cached.Should().BeFalse();
        model.Requests.Should().OnlyContain(r => r.Model == "claude-haiku-5-5" && r.CacheStablePrefix && r.Effort == "low");
        model.Requests[0].System.Should().Be(AiSearch.SystemPrompt);

        await using var check = NewContext();
        var stored = await check.AiQuestions.SingleAsync(q => q.Id == response.Id);
        stored.State.Should().Be(AiStates.Answered);
        stored.Tier.Should().Be(AiTiers.SignedIn);
        stored.CostUsd.Should().Be(response.Cost);
        stored.Rounds.Should().Be(2);
        stored.Language.Should().Be("ukr");
        stored.Trace.Should().Contain("search_records").And.Contain("\"chosen\"", "the stored trace keeps its figures");
        (await check.AiAnswerCache.SingleAsync()).QuestionId.Should().Be(stored.Id);
    }

    [Fact]
    public async Task AFollowUpIsAskedWithTheEarlierTurnsAndIsNeitherCachedNorAnsweredFromTheCache()
    {
        await SetBalance(10);
        var model = new ScriptedModel(
            _ => Calls(Call("search_records", """{"query":"Joseph"}""")),
            _ => Calls(AnswerCall("Jacob.", ("record", "/people/jacob"))),
            request =>
            {
                var messages = request.Messages;
                messages.Should().HaveCount(5, "the first question, its step and result, its answer, then the follow-up");
                messages[0].Parts.OfType<TextPart>().Single().Text.Should().Be(AiSearch.FirstPrompt("eng", "Who was Joseph's father?"));
                var call = messages[1].Parts.OfType<ToolCallPart>().Single();
                call.Name.Should().Be("search_records");
                call.Input.GetProperty("query").GetString().Should().Be("Joseph");
                messages[2].Parts.OfType<ToolResultPart>().Single().Should().Match<ToolResultPart>(r => r.CallId == call.Id && r.Content == "search_records ran");
                messages[3].Role.Should().Be(ModelRole.Assistant);
                messages[3].Parts.OfType<TextPart>().Single().Text.Should().Contain("Jacob.").And.Contain("/people/jacob");
                messages[4].Parts.OfType<TextPart>().Single().Text.Should().Be(AiSearch.FollowUpPrompt("eng", "And his mother?"));
                // The earlier answer's page may be given again, though no tool of this turn named it.
                return new ModelReply([Call(SearchTools.Answer, """{"answer":"Rachel.","found":true,"cards":[{"type":"record","title":"Jacob","url":"/people/jacob","why":"x"},{"type":"record","title":"Made up","url":"/people/rachel","why":"x"}]}""")],
                    ModelReply.Tool, new ModelUsage(500, 4_000, 300, 80), "claude-haiku-5-5");
            },
            _ => Calls(AnswerCall("Rachel again.")));
        var reader = AiCaller.Anonymous("hash-chat");

        await using var db = NewContext();
        var search = Search(db, model);
        var first = await search.Search("Who was Joseph's father?", "eng", reader, CancellationToken.None);
        first.Conversation.Should().Be(new AiConversationResponse(first.Id!.Value, 1, false));

        var second = (await search.Continue(first.Id!.Value, "And his mother?", "eng", reader, CancellationToken.None))!;
        second.State.Should().Be(AiStates.Answered);
        second.Answer.Should().Be("Rachel.");
        second.Cards.Select(c => c.Url).Should().Equal(["/people/jacob"]);
        second.Conversation.Should().Be(new AiConversationResponse(first.Id!.Value, 2, false));
        second.Cost.Should().BeGreaterThan(0, "every turn is costed");

        var third = (await search.Continue(first.Id!.Value, "And his mother?", "eng", reader, CancellationToken.None))!;
        third.Cached.Should().BeFalse("a follow-up means what it means after its turns");
        third.Conversation!.Turn.Should().Be(3);
        model.Requests.Should().HaveCount(4);
        model.Requests[3].Messages.Should().HaveCount(7, "both earlier turns are replayed");

        (await search.Continue(first.Id!.Value, "And his mother?", "eng", AiCaller.Anonymous("hash-someone-else"), CancellationToken.None))
            .Should().BeNull("a conversation is continued only by its own reader");
        (await search.Continue(Guid.CreateVersion7(), "And his mother?", "eng", reader, CancellationToken.None))
            .Should().BeNull();

        await using var check = NewContext();
        var stored = await check.AiQuestions.Where(q => q.ConversationId == first.Id).OrderBy(q => q.Turn).ToListAsync();
        stored.Select(q => q.Turn).Should().Equal(1, 2, 3);
        stored[1].ContextTokens.Should().Be(4_800);
        (await check.AiAnswerCache.Select(c => c.QuestionId).ToListAsync()).Should().Equal([first.Id!.Value], "only the first question is cached");
    }

    [Fact]
    public async Task AConversationPastItsMostContextAnswersTheTurnInProgressThenTakesNoMore()
    {
        await SetBalance(10);
        var model = new ScriptedModel(
            _ => Calls(AnswerCall("One.")),
            _ => Calls(AnswerCall("Two.")) with { Usage = new ModelUsage(1_000, 5_000, 0, 100) },
            _ => Calls(AnswerCall("Three.")));
        var reader = await NewAccount();

        await using var db = NewContext();
        var search = Search(db, model, options: Options with { ChatMostContextTokens = 5_000 });
        var first = await search.Search("one", "eng", AiCaller.SignedIn(reader), CancellationToken.None);
        first.Conversation!.Closed.Should().BeFalse("4,000 tokens is under the most");

        var second = (await search.Continue(first.Id!.Value, "two", "eng", AiCaller.SignedIn(reader), CancellationToken.None))!;
        second.Answer.Should().Be("Two.", "the turn that passes the most, at 6,000 tokens, is still answered");
        second.Conversation!.Closed.Should().BeTrue();

        var third = (await search.Continue(first.Id!.Value, "three", "eng", AiCaller.SignedIn(reader), CancellationToken.None))!;
        third.State.Should().Be(AiStates.Closed);
        third.Cost.Should().Be(0);
        third.Conversation!.Closed.Should().BeTrue();
        model.Requests.Should().HaveCount(2, "a closed conversation asks nothing");
        (await search.Search("three", "eng", AiCaller.SignedIn(reader), CancellationToken.None)).State
            .Should().Be(AiStates.Answered, "a new conversation starts afresh");

        await SetBalance(0);
        var fresh = await search.Search("four", "eng", AiCaller.SignedIn(reader), CancellationToken.None);
        (await search.Continue(fresh.Id!.Value, "five", "eng", AiCaller.SignedIn(reader), CancellationToken.None))!.State
            .Should().Be(AiStates.Exhausted, "a follow-up is held to the balance like any question");
    }

    [Fact]
    public async Task ALoopThatNeverAnswersStopsAtItsLastRoundHavingBeenToldItIsTheLast()
    {
        await SetBalance(10);
        var model = new ScriptedModel(Enumerable.Repeat<Func<ModelRequest, ModelReply>>(
            _ => Calls(Call("search_verses", """{"text":"KJV","query":"light"}""")), 10).ToArray());

        await using var db = NewContext();
        var response = await Search(db, model).Search("light", "eng", AiCaller.Anonymous("hash-loop"), CancellationToken.None);

        response.State.Should().Be(AiStates.NoAnswer);
        response.Answer.Should().BeNull();
        model.Requests.Should().HaveCount(Options.MaxRounds);
        model.Requests[^1].Messages[^1].Parts.OfType<TextPart>().Single().Text.Should().Contain("last");
        model.Requests[^2].Messages[^1].Parts.OfType<TextPart>().Should().BeEmpty("only the round before the last is told");
        response.Trace.Should().HaveCount(Options.MaxRounds);
        (await db.AiAnswerCache.AnyAsync()).Should().BeFalse("only an answer is cached");
    }

    [Fact]
    public async Task TheSameQuestionAgainIsAnsweredFromTheCacheForNothingAndKept()
    {
        await SetBalance(10);
        var model = new ScriptedModel(_ => Calls(AnswerCall("It is rendered 57 times.")), _ => Calls(AnswerCall("57 разів.")));
        var reader = await NewAccount();

        await using (var db = NewContext())
        {
            (await Search(db, model).Search("How many times is agape rendered love?", "eng", AiCaller.SignedIn(reader), CancellationToken.None))
                .Cached.Should().BeFalse();
        }

        await using (var db = NewContext())
        {
            var again = await Search(db, model).Search("  how many times is AGAPE rendered love ", "eng", AiCaller.Anonymous("hash-cache"), CancellationToken.None);
            again.Cached.Should().BeTrue();
            again.Answer.Should().Be("It is rendered 57 times.");
            again.Cost.Should().Be(0);
            model.Requests.Should().HaveCount(1, "the cache answered the second");

            var other = await Search(db, model).Search("How many times is agape rendered love?", "ukr", AiCaller.Anonymous("hash-cache"), CancellationToken.None);
            other.Cached.Should().BeFalse("an answer is cached per language");
        }

        await using var check = NewContext();
        var kept = await check.AiQuestions.OrderBy(q => q.At).ToListAsync();
        kept.Should().HaveCount(3);
        kept[1].Cached.Should().BeTrue();
        kept[1].CachedFrom.Should().Be(kept[0].Id);
        kept[1].Tier.Should().Be(AiTiers.Anonymous);
    }

    [Fact]
    public async Task NoBalanceSetOrABalanceSpentAnswersExhaustedWithoutAskingTheModel()
    {
        var model = new ScriptedModel(
            _ => new ModelReply([new ToolCallPart("a", SearchTools.Answer, Json("""{"answer":"x","found":true,"cards":[]}"""))],
                ModelReply.Tool, new ModelUsage(1_000_000, 0, 0, 0), "claude-haiku-5-5"),
            _ => Calls(AnswerCall("y")));

        await using var db = NewContext();
        var search = Search(db, model);
        var reader = await NewAccount();
        (await search.Search("first", "eng", AiCaller.SignedIn(reader), CancellationToken.None)).State.Should().Be(AiStates.Exhausted, "nothing was ever set");
        model.Requests.Should().BeEmpty();

        await SetBalance(0.15m);
        (await search.Search("second", "eng", AiCaller.SignedIn(reader), CancellationToken.None)).Cost.Should().Be(0.10m);
        (await search.Balance(CancellationToken.None)).Available.Should().Be(0.05m);

        await SetBalance(0.05m);
        (await search.Balance(CancellationToken.None)).Available.Should().Be(0.05m, "a new amount counts from its moment, whatever was left");
        (await search.Search("third", "eng", AiCaller.SignedIn(reader), CancellationToken.None)).State.Should().Be(AiStates.Answered);
    }

    [Fact]
    public async Task AReaderOverTheirTiersDailyLimitIsRefusedAndAnAnonymousOneIsToldSigningInGivesMore()
    {
        await SetBalance(100);
        var expensive = new ModelReply([new ToolCallPart("a", SearchTools.Answer, Json("""{"answer":"x","found":true,"cards":[]}"""))],
            ModelReply.Tool, new ModelUsage(2_100_000, 0, 0, 0), "claude-haiku-5-5");
        var model = new ScriptedModel(_ => expensive, _ => expensive, _ => expensive);

        await using var db = NewContext();
        var search = Search(db, model);
        (await search.Search("one", "eng", AiCaller.Anonymous("hash-limit"), CancellationToken.None)).Cost.Should().Be(0.21m);

        var refused = await search.Search("two", "eng", AiCaller.Anonymous("hash-limit"), CancellationToken.None);
        refused.State.Should().Be(AiStates.Limit);
        refused.Limit!.SignInForMore.Should().BeTrue();
        refused.Limit.DailyLimit.Should().Be(0.20m);
        refused.Limit.SpentToday.Should().Be(0.21m);
        refused.Limit.ResetsAt.Should().Be(new DateTimeOffset(DateTime.UtcNow.Date.AddDays(1), TimeSpan.Zero));

        (await search.Search("two", "eng", AiCaller.Anonymous("hash-another-address"), CancellationToken.None)).State
            .Should().Be(AiStates.Answered, "the limit is each reader's own");
        (await search.Status(AiCaller.Anonymous("hash-limit"), CancellationToken.None)).State.Should().Be(AiStates.Limit);

        var reader = await NewAccount();
        (await search.Search("two", "eng", AiCaller.SignedIn(reader), CancellationToken.None)).State.Should().Be(AiStates.Answered);
        (await search.Status(AiCaller.SignedIn(reader), CancellationToken.None)).Limit!.SignInForMore.Should().BeFalse();
    }

    [Fact]
    public async Task TheProvidersNoCreditZeroesTheBalanceAndRecordsIt()
    {
        await SetBalance(5);
        var model = new ScriptedModel(_ => throw new LanguageModelException(ModelFailure.InsufficientCredit, "credit balance too low"));

        await using var db = NewContext();
        var search = Search(db, model);
        var response = await search.Search("anything", "eng", AiCaller.Anonymous("hash-credit"), CancellationToken.None);

        response.State.Should().Be(AiStates.Exhausted);
        (await search.Balance(CancellationToken.None)).Should().Match<AiBalance>(b => b.Available == 0 && b.Kind == AiBalanceEvent.Exhausted);
        (await db.AiQuestions.SingleAsync(q => q.Id == response.Id)).Error.Should().Contain("credit");
        (await search.Search("again", "eng", AiCaller.Anonymous("hash-credit"), CancellationToken.None)).State.Should().Be(AiStates.Exhausted);
        model.Requests.Should().HaveCount(1, "a zero balance stops the next question before the model");

        var unavailable = Search(db, new ScriptedModel(_ => throw new LanguageModelException(ModelFailure.Unavailable, "overloaded")));
        await SetBalance(5);
        (await unavailable.Search("later", "eng", AiCaller.Anonymous("hash-credit"), CancellationToken.None)).State.Should().Be(AiStates.Unavailable);
        (await unavailable.Balance(CancellationToken.None)).Available.Should().Be(5, "only a want of credit zeroes the balance");
    }

    [Fact]
    public async Task TheAdminSetsTheBalanceAndTheLimitsAndReadsTheHistoriesAndTheQuestions()
    {
        var admin = await NewAccount("Owner", admin: true);
        var reader = await NewAccount("Reader");
        await using var server = await Server.Start(_connectionString, new ScriptedModel(
            Enumerable.Repeat<Func<ModelRequest, ModelReply>>(_ => Calls(AnswerCall("Jacob.")), 5).ToArray()));

        server.SignInAs(reader);
        (await server.Http.GetAsync("/v1/admin/ai/balance")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await server.Http.GetFromJsonAsync<AiStatusResponse>("/v1/ai/status"))!.State.Should().Be(AiStates.Exhausted);

        server.SignInAs(admin);
        (await server.Http.PutAsJsonAsync("/v1/admin/ai/balance", new AiBalanceUpdate(-1, null))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var set = await server.Http.PutAsJsonAsync("/v1/admin/ai/balance", new AiBalanceUpdate(100, "first top-up"));
        set.StatusCode.Should().Be(HttpStatusCode.OK);
        (await set.Content.ReadFromJsonAsync<AiBalanceResponse>())!.Available.Should().Be(100);

        var settings = (await server.Http.GetFromJsonAsync<AiSettingsResponse>("/v1/admin/ai/settings"))!;
        settings.SignedIn.Should().Be(new AiTierSettings(0.50m, "claude-haiku-5-5"));
        settings.Anonymous.Should().Be(new AiTierSettings(0.20m, "claude-haiku-5-5"));
        settings.Models.Should().Equal("claude-haiku-5-5", "claude-sonnet-5-5");
        (await server.Http.PutAsJsonAsync("/v1/admin/ai/settings", new AiSettingsUpdate(new AiTierSettings(null, "gpt-unknown"), null, null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var changed = await server.Http.PutAsJsonAsync("/v1/admin/ai/settings",
            new AiSettingsUpdate(new AiTierSettings(1.5m, "claude-sonnet-5-5"), new AiTierSettings(0.1m, null), 3));
        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        var after = (await changed.Content.ReadFromJsonAsync<AiSettingsResponse>())!;
        after.SignedIn.Should().Be(new AiTierSettings(1.5m, "claude-sonnet-5-5"));
        after.Anonymous.Should().Be(new AiTierSettings(0.1m, "claude-haiku-5-5"));
        after.CacheDays.Should().Be(3);
        after.UpdatedBy.Should().Be("Owner");

        server.SignInAs(reader);
        var asked = await server.Http.PostAsJsonAsync("/v1/ai/search", new AiSearchRequest("Who was Joseph's father?", "uk"));
        asked.StatusCode.Should().Be(HttpStatusCode.OK);
        var answer = (await asked.Content.ReadFromJsonAsync<AiSearchResponse>())!;
        answer.State.Should().Be(AiStates.Answered);
        answer.Model.Should().Be("claude-sonnet-5-5", "the signed-in tier's model");
        (await server.Http.PostAsJsonAsync("/v1/ai/search", new AiSearchRequest("  ", "uk"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await server.Http.PostAsJsonAsync("/v1/ai/search", new AiSearchRequest(new string('a', AiLimits.Query + 1), "uk")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        server.SignOut();
        var anonymous = (await (await server.Http.PostAsJsonAsync("/v1/ai/search", new AiSearchRequest("Who was Joseph's father?", "en")))
            .Content.ReadFromJsonAsync<AiSearchResponse>())!;
        anonymous.Model.Should().Be("claude-haiku-5-5");

        await using (var db = NewContext())
        {
            var stored = await db.AiQuestions.SingleAsync(q => q.Id == anonymous.Id);
            stored.ClientHash.Should().HaveLength(64).And.NotContain("127.0.0.1");
            stored.AccountId.Should().BeNull();

            // The provider saying the credit is gone, as the search records it.
            db.AiBalanceEvents.Add(new AiBalanceEvent { At = DateTimeOffset.UtcNow, Kind = AiBalanceEvent.Exhausted, AmountUsd = 0, Note = "credit" });
            await db.SaveChangesAsync();
        }

        server.SignInAs(admin);
        var history = (await server.Http.GetFromJsonAsync<AiBalanceHistoryResponse>("/v1/admin/ai/balance/history"))!;
        history.Items.Select(h => h.Kind).Should().Equal(AiBalanceEvent.Exhausted, AiBalanceEvent.Set);
        history.Items[1].ActorName.Should().Be("Owner");
        history.Items[1].Note.Should().Be("first top-up");
        history.Items[1].Spent.Should().Be(answer.Cost + anonymous.Cost);
        history.Items[0].Until.Should().BeNull();

        var spend = (await server.Http.GetFromJsonAsync<AiSpendResponse>("/v1/admin/ai/spend"))!;
        spend.Questions.Should().Be(2);
        spend.Rows.Select(r => (r.Tier, r.Model)).Should().BeEquivalentTo([(AiTiers.Anonymous, "claude-haiku-5-5"), (AiTiers.SignedIn, "claude-sonnet-5-5")]);
        spend.CostUsd.Should().Be(answer.Cost + anonymous.Cost);

        var questions = (await (await server.Http.PostAsJsonAsync("/v1/admin/ai/questions/search", new AiQuestionQuery(null, null, AiTiers.SignedIn, null, null, null, null, null)))
            .Content.ReadFromJsonAsync<AiQuestionsResponse>())!;
        questions.Total.Should().Be(1);
        questions.Items[0].AccountName.Should().Be("Reader");
        var detail = (await server.Http.GetFromJsonAsync<AiQuestionResponse>($"/v1/admin/ai/questions/{questions.Items[0].Id}"))!;
        detail.Trace.Should().ContainSingle(t => t.Tool == SearchTools.Answer);
        detail.Query.Should().Be("Who was Joseph's father?");
        detail.ConversationId.Should().Be(detail.Id);
        detail.Turn.Should().Be(1);

        server.SignInAs(reader);
        var followUp = await server.Http.PostAsJsonAsync("/v1/ai/search", new AiSearchRequest("And his mother?", "uk", answer.Id));
        followUp.StatusCode.Should().Be(HttpStatusCode.OK);
        var continued = (await followUp.Content.ReadFromJsonAsync<AiSearchResponse>())!;
        continued.State.Should().Be(AiStates.Exhausted, "the provider's zeroing above holds for a follow-up too");
        continued.Conversation.Should().Be(new AiConversationResponse(answer.Id!.Value, 2, false));
        server.SignOut();
        (await server.Http.PostAsJsonAsync("/v1/ai/search", new AiSearchRequest("And his mother?", "uk", answer.Id)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "another reader cannot continue it");

        server.SignInAs(admin);
        var conversation = (await (await server.Http.PostAsJsonAsync("/v1/admin/ai/questions/search",
                new AiQuestionQuery(null, null, null, null, null, null, null, null, answer.Id)))
            .Content.ReadFromJsonAsync<AiQuestionsResponse>())!;
        conversation.Items.Select(q => q.Turn).Should().Equal(2, 1);

        await using var audit = NewContext();
        (await audit.AdminActions.Select(a => a.Action).ToListAsync()).Should().BeEquivalentTo([AdminAction.AiBalance, AdminAction.AiSettings]);
    }

    private async Task<Guid> NewAccount(string name = "Reader", bool admin = false)
    {
        var account = new Account { Id = Guid.CreateVersion7(), DisplayName = name, CreatedAt = DateTimeOffset.UtcNow, Admin = admin };
        await using var db = NewContext();
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    /// <summary>A model that answers each call with the next reply of its script, and keeps what it was asked.</summary>
    internal sealed class ScriptedModel(params Func<ModelRequest, ModelReply>[] script) : ILanguageModel
    {
        private int _next;

        public List<ModelRequest> Requests { get; } = [];

        public string Provider => "scripted";

        public bool Configured => true;

        public Task<ModelReply> Complete(ModelRequest request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request);
                return Task.FromResult(script[_next++](request));
            }
        }

        public async IAsyncEnumerable<ModelStreamEvent> Stream(ModelRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ModelCompleted(await Complete(request, cancellationToken));
        }
    }

    /// <summary>Tools that answer every call alike, naming the pages a real record lookup would.</summary>
    private sealed class ScriptedTools : ISearchTools
    {
        public IReadOnlyList<ModelTool> Definitions { get; } = new SearchTools(new NoApi()).Definitions;

        public Task<ToolOutcome> Call(string name, JsonElement input, string language, CancellationToken cancellationToken) =>
            Task.FromResult(new ToolOutcome("""{"records":[{"slug":"jacob","url":"/people/jacob"}],"verse":"Genesis 30:2"}""", $"{name} ran",
                ["/people/jacob", "/verse/genesis/30/24"],
                Result: new AiStepResult(AiStepKinds.Records) { Count = 2 },
                Found: [new ToolFound("/people/jacob", AiFoundUnits.Record), new ToolFound("/people/esau", AiFoundUnits.Record)]));

        private sealed class NoApi : ILocalApi
        {
            public Task<LocalAnswer> Get(string route, IReadOnlyDictionary<string, string>? values, string? query, CancellationToken cancellationToken) =>
                throw new NotSupportedException();
        }
    }

    private sealed class Server(WebApplication app) : IAsyncDisposable
    {
        public HttpClient Http { get; } = new() { BaseAddress = new Uri(app.Urls.First()) };

        public static async Task<Server> Start(string connectionString, ILanguageModel model)
        {
            var builder = WebApplication.CreateSlimBuilder(["--urls=http://127.0.0.1:0"]);
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonSerializerContext.Default));
            builder.Services.AddDbContext<AccountsDbContext>(options => options.UseNpgsql(connectionString));
            builder.Services.AddSingleton(new Admins([]));
            builder.Services.AddSingleton(Options);
            builder.Services.AddSingleton(Prices);
            builder.Services.AddSingleton(model);
            builder.Services.AddSingleton<ISearchTools, ScriptedTools>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddScoped<AiSearch>();
            builder.Services.AddAuthentication(TestAuthentication.Name)
                .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.Name, null);
            builder.Services.AddAuthorization();
            var app = builder.Build();

            // A fault answers with its exception, so a failing test says what failed.
            app.UseDeveloperExceptionPage();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapGroup("/v1").MapAiSearch();

            await app.StartAsync();
            return new Server(app);
        }

        public void SignInAs(Guid account)
        {
            SignOut();
            Http.DefaultRequestHeaders.Add(TestAuthentication.Header, account.ToString());
        }

        public void SignOut() => Http.DefaultRequestHeaders.Remove(TestAuthentication.Header);

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class TestAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Name = "Test";

        public const string Header = "X-Test-Account";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers.TryGetValue(Header, out var account)
                ? AuthenticateResult.Success(new AuthenticationTicket(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, account.ToString())], Name)),
                    Name))
                : AuthenticateResult.NoResult());
    }
}

/// <summary>
/// The tools read the site's own endpoints inside the process: a verse asked through <see cref="LocalApi"/>
/// is what <c>/v1/verses</c> answers, and the tool turns it into the verse's text and the address of its page.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class AiSearchToolsTests(WitnessDatabase corpus) : IAsyncLifetime
{
    private TextEntry[] _texts = [];

    public async Task InitializeAsync()
    {
        _texts = await corpus.Shared(async () =>
        {
            await using var texts = corpus.NewContext();
            var kjv = Essenthos.Core.Tests.Corpus.Add(texts, "KJV", TextKind.Translation, "eng",
                (1, 1, ["In", "the", "beginning"]), (1, 2, ["And", "the", "earth"]));
            await texts.SaveChangesAsync();
            return new TextEntry[] { new(kjv.Id, "KJV", [1], true) };
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AToolReadsAVerseThroughTheEndpointInsideTheProcessAndNamesItsPage()
    {
        var builder = WebApplication.CreateSlimBuilder(["--urls=http://127.0.0.1:0"]);
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonSerializerContext.Default));
        builder.Services.AddScoped(_ => corpus.NewContext());
        builder.Services.AddSingleton<ICanonIndex>(new Canon(_texts));
        builder.Services.AddSingleton<WordForms>();
        builder.Services.AddSingleton<ILocalApi, LocalApi>();
        await using var app = builder.Build();
        app.MapGroup("/v1").MapVerses();
        await app.StartAsync();

        var api = app.Services.GetRequiredService<ILocalApi>();
        var answer = await api.Get("/v1/verses", null, "corpus=KJV&verses=genesis:1:1", CancellationToken.None);
        answer.Status.Should().Be(200);
        answer.Json().GetProperty("items")[0].GetProperty("text").GetString().Should().Be("In the beginning");

        var refused = await api.Get("/v1/verses", null, "corpus=NONE&verses=genesis:1:1", CancellationToken.None);
        refused.Ok.Should().BeFalse();
        refused.Problem().Should().Contain("NONE");

        var tools = new SearchTools(api);
        var outcome = await tools.Call("get_verses", JsonDocument.Parse("""{"text":"KJV","verses":"genesis:1:1-2"}""").RootElement, "eng", CancellationToken.None);
        outcome.IsError.Should().BeFalse();
        outcome.Content.Should().Contain("In the beginning").And.Contain("And the earth");
        outcome.Urls.Should().Equal("/verse/genesis/1/1", "/verse/genesis/1/2");

        var unknown = await tools.Call("get_verses", JsonDocument.Parse("""{"text":"KJV"}""").RootElement, "eng", CancellationToken.None);
        unknown.IsError.Should().BeTrue();
        unknown.Content.Should().Contain("verses");

        await app.StopAsync();
    }

    private sealed class Canon(TextEntry[] entries) : ICanonIndex
    {
        public Task<TextEntry?> Text(string slug, CancellationToken cancellationToken) =>
            Task.FromResult(entries.FirstOrDefault(e => string.Equals(e.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<TextEntry>> Texts(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TextEntry>>(entries);

        public Task<int> ChapterCount(int canonicalBook, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> ChapterCountAcross(IEnumerable<int> textIds, int canonicalBook, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<int> ChapterCountIn(int textId, int canonicalBook, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Forget()
        {
        }
    }
}
