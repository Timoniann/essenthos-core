using System.Net;
using System.Text.Json;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Indexes;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Essenthos.Core.Tests.Reader;

/// <summary>
/// A query of one language asked of a text of another, on a real server over a real database: «півень
/// тричі» in the Synodal finds nothing, offers no Russian word spelled like it, and
/// <c>/v1/search/elsewhere</c> names the Ukrainian texts that find it, with as many verses as choosing
/// them finds. The same holds for Russian in a Ukrainian text, German in an English one, English in a
/// German one.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class SearchElsewhereTests : IAsyncLifetime
{
    private readonly WitnessDatabase _database;
    private Server? _server;

    public SearchElsewhereTests(WitnessDatabase database)
    {
        _database = database;
        using var db = database.NewContext();
        db.Database.ExecuteSqlRaw("DELETE FROM text");

        Corpus.Add(db, "RUSV", TextKind.Translation, "rus",
            Verse(1, "и сказал Петр что прежде нежели пропоет петух трижды отречешься от меня"),
            Verse(2, "пастух пасет стадо свое у пня"),
            Verse(3, "пастух пришел с овцами"),
            Verse(4, "остался пень корней его в земле"),
            Verse(5, "сухой пень стоит у дороги"),
            Verse(6, "пусть пастухи стерегут сухую траву утром"),
            Verse(7, "тут стоят пустые сосуды и старые сухари"),
            Verse(8, "сестра купила хлеб и тесто на рынке"),
            Verse(9, "густой туман покрыл поле"),
            Verse(10, "хвалите храм на холме хором и дух их тих"));
        Corpus.Add(db, "UBIO", TextKind.Translation, "ukr",
            Verse(1, "і сказав Петро перше ніж заспіває півень тричі ти зречешся мене"),
            Verse(2, "і півень заспівав"));
        Corpus.Add(db, "UKR1871", TextKind.Translation, "ukr",
            Verse(1, "перш ніж півень запіє тричі відречешся мене"));
        Corpus.Add(db, "KJV", TextKind.Translation, "eng",
            Verse(1, "before the cock crow thou shalt deny me thrice"));
        Corpus.Add(db, "LUTH1912", TextKind.Translation, "deu",
            Verse(1, "ehe der Hahn kräht wirst du mich dreimal verleugnen"));
        db.SaveChanges();

        foreach (var word in db.Words.ToList())
        {
            word.NormalisedText = word.Surface.ToLowerInvariant();
        }

        db.SaveChanges();
    }

    private static (int, int, string[]) Verse(int number, string words) => (1, number, words.Split(' '));

    public async Task InitializeAsync()
    {
        await using (var db = _database.NewContext())
        {
            foreach (var text in await db.Texts.AsNoTracking().ToListAsync())
            {
                var forms = await db.Words.Where(w => w.TextId == text.Id)
                    .GroupBy(w => w.NormalisedText!).Select(g => new { Form = g.Key, Occurrences = g.Count() }).ToListAsync();
                db.TextForms.AddRange(forms.Select(form => new TextForm
                {
                    TextId = text.Id,
                    Form = form.Form,
                    Occurrences = form.Occurrences,
                    Stem = TextIndexes.Stem(form.Form, text.Language) ?? form.Form,
                }));
            }

            await db.SaveChangesAsync();
        }

        _server = await Server.Start(_database);
    }

    public async Task DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("півень тричі", "RUSV", new[] { "UBIO:1", "UKR1871:1" })]
    [InlineData("півень", "RUSV", new[] { "UBIO:2", "UKR1871:1" })]
    [InlineData("петух трижды", "UBIO", new[] { "RUSV:1" })]
    [InlineData("Hahn", "KJV", new[] { "LUTH1912:1" })]
    [InlineData("cock crow", "LUTH1912", new[] { "KJV:1" })]
    [InlineData("пастух", "RUSV", new string[0])]
    public async Task TheTextsThatFindTheQueryAreNamedWithTheirVerses(string query, string corpus, string[] expected)
    {
        var (status, body) = await _server!.Get($"/v1/search/elsewhere?q={Uri.EscapeDataString(query)}&corpus={corpus}");

        status.Should().Be(HttpStatusCode.OK, body);
        var found = JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray()
            .Select(item => $"{item.GetProperty("corpus").GetString()}:{item.GetProperty("total").GetInt32()}")
            .ToList();
        found.Should().Equal(expected, "the texts come most verses first, and never the one searched");
    }

    [Fact]
    public async Task ACountSaidElsewhereIsWhatChoosingThatTextFinds()
    {
        var (_, elsewhere) = await _server!.Get($"/v1/search/elsewhere?q={Uri.EscapeDataString("півень")}&corpus=RUSV");
        var ohienko = JsonDocument.Parse(elsewhere).RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("corpus").GetString() == "UBIO").GetProperty("total").GetInt32();

        var (_, search) = await _server.Get($"/v1/search?q={Uri.EscapeDataString("півень")}&corpus=UBIO");

        JsonDocument.Parse(search).RootElement.GetProperty("total").GetInt32().Should().Be(ohienko);
    }

    [Fact]
    public async Task ATextIsSaidToPrintTheWordsAsTypedOnlyWhereItPrintsEveryOne()
    {
        var (_, body) = await _server!.Get($"/v1/search/elsewhere?q={Uri.EscapeDataString("піве")}&corpus=RUSV");
        var (_, exact) = await _server.Get($"/v1/search/elsewhere?q={Uri.EscapeDataString("півень тричі")}&corpus=RUSV");

        JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray()
            .Select(item => (item.GetProperty("corpus").GetString(), item.GetProperty("exact").GetBoolean()))
            .Should().Equal([("UBIO", false), ("UKR1871", false)], "«піве» is only the beginning of the word they print");
        JsonDocument.Parse(exact).RootElement.GetProperty("items").EnumerateArray()
            .Should().OnlyContain(item => item.GetProperty("exact").GetBoolean());
    }

    [Fact]
    public async Task ALanguagesJointsAreNotRequiredOfAnotherLanguagesText()
    {
        var (_, body) = await _server!.Get($"/v1/search/elsewhere?q={Uri.EscapeDataString("і півень")}&corpus=RUSV");

        JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("corpus").GetString()).Should().Equal("UBIO", "UKR1871");
    }

    [Theory]
    [InlineData("півень тричі")]
    [InlineData("півень")]
    public async Task AWordOfAnotherAlphabetIsOfferedNoSpellingOfThisOne(string query)
    {
        var (status, body) = await _server!.Get($"/v1/search?q={Uri.EscapeDataString(query)}&corpus=RUSV");

        status.Should().Be(HttpStatusCode.OK, body);
        var found = JsonDocument.Parse(body).RootElement;
        found.GetProperty("total").GetInt32().Should().Be(0);
        found.GetProperty("suggestion").ValueKind.Should().Be(JsonValueKind.Null, "«пень» is no misspelling of «півень»");
    }

    [Fact]
    public async Task AMisspellingOfThisLanguageIsStillOffered()
    {
        var (_, body) = await _server!.Get($"/v1/search?q={Uri.EscapeDataString("пасух")}&corpus=RUSV");

        JsonDocument.Parse(body).RootElement.GetProperty("suggestion").GetString().Should().Be("пастух");
    }

    [Theory]
    [InlineData("півнем", false, "півн")]
    [InlineData("світло", true, "світло")]
    [InlineData("бога", false, "бог")]
    [InlineData("бог", false, "бог")]
    [InlineData("in", false, "in")]
    public void AWordIsLookedUpWithoutTheLettersAnotherFormMayEndIn(string folded, bool quoted, string expected) =>
        SearchElsewhere.LookUp(folded, quoted).Should().Be(expected);

    [Fact]
    public async Task NoQueryIsAMalformedRequest()
    {
        var (status, _) = await _server!.Get("/v1/search/elsewhere?q=%20&corpus=RUSV");

        status.Should().Be(HttpStatusCode.BadRequest);
    }

    private sealed class Server(WebApplication app) : IAsyncDisposable
    {
        private HttpClient Http { get; } = new() { BaseAddress = new Uri(app.Urls.First()) };

        public async Task<(HttpStatusCode Status, string Body)> Get(string address)
        {
            using var response = await Http.GetAsync(address);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        public static async Task<Server> Start(WitnessDatabase database)
        {
            using var connection = database.NewConnection();
            var builder = WebApplication.CreateSlimBuilder(["--urls=http://127.0.0.1:0"]);
            builder.Logging.ClearProviders();
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonSerializerContext.Default));
            builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connection.ConnectionString));
            builder.Services.AddSingleton<ICanonIndex, CanonIndex>();
            builder.Services.AddSingleton<WordForms>();
            var app = builder.Build();
            app.MapGroup("/v1").MapSearch();

            await app.StartAsync();
            return new Server(app);
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
