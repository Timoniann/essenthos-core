using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Essenthos.Core.Desk;
using Essenthos.Core.Products;
using Essenthos.Core.Products.Essx;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Essenthos.Core.Tests.Platform;

/// <summary>
/// The console's events page: every book's events kept in one ESSX store and read back whole, the patch an upload of
/// a book makes against the store and the store the owner keeps of it, the checks across books, the endpoints that
/// save and log it, and the one-time merge of the first version's one-file-per-book store.
/// </summary>
public sealed class DeskEventsTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Every shape the schema allows: nesting, nulls, empty lists, quotations, and keys it does not know.</summary>
    private const string Genesis = """
        {
          "meta": {
            "title": "Genesis: events and periods (schema v0.1)",
            "schemaVersion": "0.1",
            "datingBasis": "Masoretic Text, AM",
            "notes": ["First note.", "Second note."],
            "generated": "2026-12-01"
          },
          "records": [
            {
              "id": "gen-creation",
              "type": "event",
              "title": "Creation",
              "summary": "God creates the heavens and the earth.",
              "verses": { "start": "Genesis 1:1", "end": "Genesis 2:3" },
              "importance": 1,
              "importanceRationale": "The start of the AM timeline.",
              "chronology": { "amStart": 0, "amEnd": 0, "precision": "approximate", "assumptions": ["AM 0 is creation."], "calendar": "MT" },
              "location": null,
              "participants": ["God", "Spirit of God"],
              "quotes": [{ "ref": "Genesis 1:3", "text": "Let there be light.", "note": "paraphrase" }],
              "crossReferences": ["gen-eden"],
              "confidence": "high",
              "disputes": ["Whether 1:1 is a heading."],
              "children": [
                {
                  "id": "gen-day-one",
                  "type": "event",
                  "title": "Day one",
                  "summary": "Light.",
                  "verses": { "start": "Genesis 1:3", "end": "Genesis 1:5" },
                  "importance": 6,
                  "importanceRationale": null,
                  "chronology": { "amStart": 0, "amEnd": null, "precision": "exact (the first day)", "assumptions": [] },
                  "location": { "name": "The deep", "verse": "Genesis 1:2" },
                  "participants": [],
                  "quotes": [],
                  "crossReferences": [],
                  "confidence": "medium",
                  "disputes": [],
                  "children": []
                },
                {
                  "id": "gen-day-two",
                  "type": "event",
                  "title": "Day two",
                  "summary": "The expanse.",
                  "verses": { "start": "Genesis 1:6", "end": "Genesis 1:8" },
                  "importance": 7,
                  "importanceRationale": "Second day.",
                  "chronology": { "amStart": null, "amEnd": null, "precision": null, "assumptions": [] },
                  "location": { "name": "The expanse of heaven", "verse": null },
                  "participants": ["God"],
                  "quotes": [],
                  "crossReferences": [],
                  "confidence": "high",
                  "disputes": [],
                  "children": [],
                  "seenBy": { "reader": "second", "score": 0.5 }
                }
              ]
            },
            {
              "id": "gen-eden",
              "type": "period",
              "title": "Eden",
              "summary": "Man in the garden.",
              "verses": { "start": "Genesis 2:4", "end": "Genesis 3:24" },
              "importance": 3,
              "importanceRationale": "The garden.",
              "chronology": { "amStart": -1, "amEnd": 130, "precision": "approximate (several years)", "assumptions": ["Before Seth."] },
              "location": { "name": "Eden", "verse": "Genesis 2:8" },
              "participants": ["Adam", "Eve"],
              "quotes": [],
              "crossReferences": [],
              "confidence": "low",
              "disputes": [],
              "children": []
            }
          ],
          "generator": { "model": "a model", "run": 3 }
        }
        """;

    /// <summary>A model's file of Exodus: a period that runs on into Numbers, and a reference whose id Genesis may use too.</summary>
    private const string Exodus = """
        {
          "meta": { "title": "Exodus: events and periods", "schemaVersion": "0.1" },
          "records": [
            { "id": "exo-oppression", "type": "event", "title": "Israel oppressed in Egypt",
              "verses": { "start": "Exodus 1:1", "end": "Exodus 1:22" }, "chronology": { "amStart": 2500, "amEnd": 2580 } },
            { "id": "exo-wilderness", "type": "period", "title": "The wilderness wandering",
              "verses": { "start": "Exodus 15:22", "end": "Numbers 36:13" }, "chronology": { "amStart": 2668, "amEnd": 2708 } },
            { "id": "ref-exodus", "type": "reference", "title": "The Exodus from Egypt (Beyond Exodus)",
              "verses": { "start": "Exodus 12:41", "end": "Exodus 12:41" } }
          ]
        }
        """;

    /// <summary>The last verse of each chapter of Genesis in the King James' numbering.</summary>
    private static readonly int[] EnglishGenesis =
    [
        31, 25, 24, 26, 32, 22, 24, 22, 29, 32, 32, 20, 18, 24, 21, 16, 27, 33, 38, 18, 34, 24, 20, 67, 34,
        35, 46, 22, 35, 43, 55, 32, 20, 31, 29, 43, 36, 30, 23, 23, 57, 38, 34, 34, 28, 34, 31, 22, 33, 26,
    ];

    /// <summary>The same in the Hebrew's (BHSA's): Laban's leaving is 32:1 there, and chapter 32 runs to 33.</summary>
    private static readonly int[] Chapters = [.. EnglishGenesis.Select((last, index) => index switch { 30 => 54, 31 => 33, _ => last })];

    /// <summary>Exodus and Numbers as the Hebrew numbers them, near enough for these tests.</summary>
    private static readonly int[] ExodusChapters = [.. Enumerable.Repeat(40, 40)];

    private static readonly int[] NumbersChapters = [.. Enumerable.Repeat(60, 36)];

    private static IReadOnlyList<int>? Hebrew(int book) => book switch
    {
        1 => Chapters,
        2 => ExodusChapters,
        4 => NumbersChapters,
        _ => null,
    };

    /// <summary>Genesis 31-32 as the owner's files number it, by the Hebrew, with one end written by the King James' numbers.</summary>
    private const string JacobLeavesLaban = """
        {
          "meta": { "title": "Genesis 31-32" },
          "records": [
            { "id": "gen-paddan-aram", "type": "period", "title": "Jacob in Paddan-aram",
              "verses": { "start": "Genesis 28:10", "end": "Genesis 31:55" } },
            { "id": "gen-mizpah", "type": "event", "title": "The covenant at Mizpah",
              "verses": { "start": "Genesis 31:43", "end": "Genesis 31:54" } },
            { "id": "gen-laban-departs", "type": "event", "title": "Laban departs",
              "verses": { "start": "Genesis 32:1", "end": "Genesis 32:1" } },
            { "id": "gen-mahanaim", "type": "event", "title": "The angels at Mahanaim",
              "verses": { "start": "Genesis 32:2", "end": "Genesis 32:3" }, "location": { "name": "Mahanaim", "verse": "Genesis 32:3" } },
            { "id": "gen-jacob-prepares", "type": "event", "title": "Jacob prepares to meet Esau",
              "verses": { "start": "Genesis 32:4", "end": "Genesis 32:22" } },
            { "id": "gen-jacob-wrestles", "type": "event", "title": "Jacob wrestles at Peniel",
              "verses": { "start": "Genesis 32:23", "end": "Genesis 32:33" }, "location": { "name": "Peniel", "verse": "Genesis 32:31" },
              "quotes": [ { "ref": "Genesis 32:29", "text": "Your name shall be Israel." } ] }
          ]
        }
        """;

    private static string Versified(string versification) =>
        JacobLeavesLaban.Replace("\"title\": \"Genesis 31-32\"", $"\"title\": \"Genesis 31-32\", \"versification\": \"{versification}\"");

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"desk-events-{Guid.NewGuid():n}");

    private WebApplication? _app;

    private HttpClient _http = null!;

    private string Repository => Path.Combine(_root, "repository");

    private string Resources => Path.Combine(_root, "resources");

    private string Log => Path.Combine(Repository, "Resources", "Essenthos", "owner-changes.jsonl");

    private string Folder => Path.Combine(Resources, "Essenthos", "events");

    private string Stored => Path.Combine(Folder, "events.essx");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(Repository, "Resources", "Essenthos"));
        Directory.CreateDirectory(Path.Combine(_root, "workspace", ".avioniq"));
        await WriteVerses("BHSA", (1, Chapters), (2, ExodusChapters), (4, NumbersChapters));
        await WriteVerses("KJV", (1, EnglishGenesis));

        _app = DeskApplication.Build(
        [
            "--Urls=http://127.0.0.1:0",
            $"--Desk:Repository={Repository}",
            $"--Dataset:ResourcesPath={Resources}",
            $"--Desk:Workspace={Path.Combine(_root, "workspace")}",
            $"--Desk:Cache={Path.Combine(_root, "cache")}",
            "--Database:ConnectionString=Host=localhost;Port=5437;Database=unused;Username=unused",
            "--Database:Password=unused",
        ], contentRoot: _root);
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    /// <summary>A text's verse list in the build store, holding the books with the chapters given.</summary>
    private async Task WriteVerses(string text, params (int Book, int[] Chapters)[] books)
    {
        var folder = Path.Combine(Resources, "Essenthos", "texts", text);
        Directory.CreateDirectory(folder);
        var verses = new StringBuilder("own\tseq\twords\th_text\th_ann\n");
        var seq = 0;
        foreach (var (book, chapters) in books)
        {
            for (var chapter = 1; chapter <= chapters.Length; chapter++)
            {
                for (var verse = 1; verse <= chapters[chapter - 1]; verse++)
                {
                    verses.Append($"{book}.{chapter}:{verse}\t{++seq}\t5\t0000000000000000\t0000000000000000\n");
                }
            }
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "verses.tsv"), verses.ToString());
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        Directory.Delete(_root, recursive: true);
    }

    private static async Task<T> Json<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private static EventStore Store(string json) => EventFiles.FromJson(JsonNode.Parse(json));

    private static JsonObject Edited(Action<JsonObject> edit, string json = Genesis)
    {
        var document = JsonNode.Parse(json)!.AsObject();
        edit(document);
        return document;
    }

    private static JsonObject Record(JsonObject document, params int[] path)
    {
        var node = document["records"]!.AsArray()[path[0]]!.AsObject();
        foreach (var index in path.Skip(1))
        {
            node = node["children"]!.AsArray()[index]!.AsObject();
        }

        return node;
    }

    private static JsonObject NewRecord(string id, string title, string start, string end) => new()
    {
        ["id"] = id,
        ["type"] = "event",
        ["title"] = title,
        ["summary"] = null,
        ["verses"] = new JsonObject { ["start"] = start, ["end"] = end },
        ["importance"] = 10,
        ["importanceRationale"] = null,
        ["chronology"] = new JsonObject { ["amStart"] = null, ["amEnd"] = null, ["precision"] = null, ["assumptions"] = new JsonArray() },
        ["location"] = null,
        ["participants"] = new JsonArray(),
        ["quotes"] = new JsonArray(),
        ["crossReferences"] = new JsonArray(),
        ["confidence"] = "high",
        ["disputes"] = new JsonArray(),
        ["children"] = new JsonArray(),
    };

    private static IEnumerable<string> Ids(JsonNode? document) =>
        document!["records"]!.AsArray().Select(r => r!["id"]!.GetValue<string>());

    /// <summary>A book's file as the first version of the console kept it (schema 1, its lists keyed by record id).</summary>
    private static void WritePerBook(string path, string book, EventStore events)
    {
        var header = new ProductHeader($"Essenthos/events/{book}.essx", [], EventFiles.Producer);
        header.Notes.Add(new("schema", EventFiles.SchemaPerBook));
        header.Notes.Add(new("book", book));
        var records = new ProductSchema<EventRecord>()
            .Text("id", r => r.Id).OptionalText("parent", r => r.Parent).OptionalText("type", r => r.Type)
            .OptionalText("title", r => r.Title).OptionalText("summary", r => r.Summary)
            .OptionalText("verse_start", r => r.VerseStart).OptionalText("verse_end", r => r.VerseEnd)
            .OptionalInteger("importance", r => r.Importance).OptionalText("importance_rationale", r => r.ImportanceRationale)
            .OptionalInteger("am_start", r => r.AmStart).OptionalInteger("am_end", r => r.AmEnd)
            .OptionalText("precision", r => r.Precision).OptionalText("location_name", r => r.LocationName)
            .OptionalText("location_verse", r => r.LocationVerse).OptionalText("confidence", r => r.Confidence)
            .OptionalJson("extra", r => r.Extra);
        ProductSchema<(string Record, long Ordinal, string Value)> List(string column) => new ProductSchema<(string Record, long Ordinal, string Value)>()
            .Text("record", r => r.Record).Integer("ordinal", r => r.Ordinal).Text(column, r => r.Value);
        var quotes = new ProductSchema<(string Record, long Ordinal, EventQuote Quote)>()
            .Text("record", r => r.Record).Integer("ordinal", r => r.Ordinal)
            .OptionalText("ref", r => r.Quote.Ref).OptionalText("text", r => r.Quote.Text).OptionalJson("extra", r => r.Quote.Extra);
        var meta = new ProductSchema<(string Scope, string Key, string Value)>()
            .Text("scope", r => r.Scope).Text("key", r => r.Key).Json("value", r => r.Value);

        static void All<T>(EssxTableWriter<T> writer, IEnumerable<T> rows)
        {
            foreach (var row in rows)
            {
                writer.Write(row);
            }
        }

        using var file = EssxWriter.Create(path, header);
        All(file.Table("records", records), events.Records);
        foreach (var (table, column, get) in new (string, string, Func<EventRecord, IReadOnlyList<string>>)[]
                 {
                     ("assumptions", "text", r => r.Assumptions), ("participants", "name", r => r.Participants),
                     ("cross_references", "target", r => r.CrossReferences), ("disputes", "text", r => r.Disputes),
                 })
        {
            All(file.Table(table, List(column)), events.Records.SelectMany(r => get(r).Select((v, i) => (r.Id, (long)i + 1, v))));
        }

        All(file.Table("quotes", quotes), events.Records.SelectMany(r => r.Quotes.Select((q, i) => (r.Id, (long)i + 1, q))));
        All(file.Table("meta", meta), [
            .. events.Meta.Select(p => ("meta", p.Key, p.Value!.ToJsonString())),
            .. events.Root.Select(p => ("root", p.Key, p.Value!.ToJsonString())),
        ]);
        file.Complete();
    }

    [Fact]
    public void TheStoreKeptAsEssxReadsBackAsTheSameJsonEveryFieldChildAndSharedIdIncluded()
    {
        var path = Path.Combine(_root, "round-trip.essx");
        var genesis = Store(Genesis);
        genesis.Records.Select(r => (r.Id, r.Parent)).Should().Equal(
            ("gen-creation", null), ("gen-day-one", "gen-creation"), ("gen-day-two", "gen-creation"), ("gen-eden", null));

        // A store with a book's description and an id two records share: each keeps its own lists.
        var twice = genesis.Records[3] with { Id = "gen-creation", Participants = ["Adam"] };
        var store = new EventStore(new JsonObject { ["distinct"] = new JsonArray() },
            new JsonObject { ["genesis"] = genesis.Meta.DeepClone() }, genesis.Root, [.. genesis.Records, twice]);
        EventFiles.Write(path, store);
        var read = EventFiles.Read(path);

        JsonNode.DeepEquals(EventFiles.ToJson(read), EventFiles.ToJson(store)).Should().BeTrue(EventFiles.ToJson(read).ToJsonString());
        read.Records[0].Participants.Should().Equal("God", "Spirit of God");
        read.Records[4].Participants.Should().Equal("Adam");
        using var file = EssxReader.Open(path);
        file.Tables.Select(t => t.Name).Should().Equal("records", "assumptions", "participants", "cross_references", "disputes", "quotes", "meta");
        file.Table("records").RowCount.Should().Be(5);
        file.Header.Product.Should().Be("Essenthos/events/events.essx");
        file.Header.IsHandWritten.Should().BeTrue();
        file.Verify().Should().BeTrue();

        // The store's export uploads back as the same store.
        JsonNode.DeepEquals(EventFiles.ToJson(EventFiles.FromJson(EventFiles.ToJson(read))), EventFiles.ToJson(read)).Should().BeTrue();
    }

    [Fact]
    public void AFileThatIsNotAnEventsFileIsRefusedSayingWhere()
    {
        var notText = () => Store("""{"records":[{"id":"a","title":3}]}""");
        notText.Should().Throw<EventFormatException>().WithMessage("The title of record a is not text.");
        var halfYear = () => Store("""{"records":[{"id":"a","chronology":{"amStart":1.5}}]}""");
        halfYear.Should().Throw<EventFormatException>().WithMessage("*1.5, not a whole number*");
        var noRecords = () => Store("""{"meta":{}}""");
        noRecords.Should().Throw<EventFormatException>();
        var noBook = () => Store("""{"books":{"Genesis":{}},"records":[]}""");
        noBook.Should().Throw<EventFormatException>().WithMessage("*Genesis, which is not a book's slug*");
    }

    [Fact]
    public void ThePatchSaysWhatIsAddedChangedAndRemovedFieldByField()
    {
        var after = Store(Edited(document =>
        {
            Record(document, 0)["title"] = "The Creation";
            Record(document, 0)["participants"]!.AsArray().Add("Light");
            Record(document, 0)["children"]!.AsArray().RemoveAt(1);
            document["records"]!.AsArray().Insert(1, NewRecord("gen-fall", "The fall", "Genesis 3:1", "Genesis 3:24"));
            document["meta"]!["title"] = "Genesis, revised";
        }).ToJsonString());

        var diff = EventPatch.Diff(Store(Genesis), after);

        diff.Records.Select(r => (r.Id, r.Change)).Should().Equal(("gen-creation", "changed"), ("gen-fall", "added"), ("gen-day-two", "removed"));
        diff.Records[0].Fields.Select(f => f.Field).Should().Equal("title", "participants");
        diff.Records[0].Fields[0].Before!.GetValue<string>().Should().Be("Creation");
        diff.Records[0].Fields[0].After!.GetValue<string>().Should().Be("The Creation");
        diff.Records[1].Fields.Select(f => f.Field).Should().Contain(["type", "title", "verses.start", "importance"]);
        diff.Meta.Should().ContainSingle().Which.Field.Should().Be("meta.title");
        diff.Order.Should().BeEmpty();
        diff.Unchanged.Should().Be(2);
        EventPatch.Diff(Store(Genesis), Store(Genesis)).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void TheOwnerKeepsOnlyWhatHeAcceptsAndTheOrderHeChose()
    {
        var after = Store(Edited(document =>
        {
            Record(document, 0)["title"] = "The Creation";
            Record(document, 0, 0)["title"] = "The first day";
            var children = Record(document, 0)["children"]!.AsArray();
            var two = children[1]!;
            children.RemoveAt(1);
            children.Insert(0, two);
            children.Add(NewRecord("gen-day-three", "Day three", "Genesis 1:9", "Genesis 1:13"));
            document["records"]!.AsArray().RemoveAt(1);
        }).ToJsonString());
        var before = Store(Genesis);

        var some = EventPatch.Merge(before, after, new EventAcceptance(
            new HashSet<string> { "gen-creation", "gen-day-three" }, Meta: false, new HashSet<string>()));
        some.Records.Select(r => (r.Id, r.Title)).Should().Equal(
            ("gen-creation", "The Creation"), ("gen-day-one", "Day one"), ("gen-day-two", "Day two"),
            ("gen-day-three", "Day three"), ("gen-eden", "Eden"));

        var all = EventPatch.Diff(before, after);
        all.Order.Should().ContainSingle().Which.Parent.Should().Be("gen-creation");
        var everything = EventPatch.Merge(before, after, new EventAcceptance(
            all.Records.Select(r => r.Id).ToHashSet(), Meta: true, all.Order.Select(o => o.Parent).ToHashSet()));
        JsonNode.DeepEquals(EventFiles.ToJson(everything), EventFiles.ToJson(after)).Should().BeTrue();

        var orphan = () => EventPatch.Merge(before, Store("""{"records":[{"id":"gen-day-one","title":"alone"}]}"""),
            new EventAcceptance(new HashSet<string> { "gen-creation" }, false, new HashSet<string>()));
        orphan.Should().Throw<EventMergeException>().Which.Problems.Should().Contain(p => p.Contains("gen-day-two"));
    }

    [Fact]
    public void AnUploadOfOneBookSpeaksOnlyForItsBookAndItsNewRecordsGoWhereTheirVersesFall()
    {
        var genesis = EventBoard.Upload(Store(Genesis), null).Upload;
        var exodusFirst = Store(Edited(document => document["records"]!.AsArray().RemoveAt(0), Exodus).ToJsonString());
        var both = EventPatch.Merge(genesis, EventBoard.Upload(exodusFirst, null).Upload,
            new EventAcceptance(new HashSet<string> { "exo-wilderness", "ref-exodus@exodus" }, true, new HashSet<string>()),
            EventBoard.Upload(exodusFirst, null).Scope);
        Ids(EventFiles.ToJson(both)).Should().Equal("gen-creation", "gen-eden", "exo-wilderness", "ref-exodus");
        both.Books.Select(b => b.Key).Should().Equal("genesis", "exodus");

        var (upload, scope, detected) = EventBoard.Upload(Store(Exodus), null);
        detected.Should().BeTrue();
        scope.Books.Should().BeEquivalentTo([2]);
        scope.Whole.Should().BeFalse();
        upload.Books["exodus"]!["title"]!.GetValue<string>().Should().Be("Exodus: events and periods");

        var diff = EventPatch.Diff(both, upload, scope);
        diff.Records.Select(r => (r.Id, r.Change)).Should().Equal(("exo-oppression", "added"));
        diff.Meta.Should().BeEmpty("the Genesis records and description are not the upload's to remove or replace");

        var merged = EventPatch.Merge(both, upload, new EventAcceptance(new HashSet<string> { "exo-oppression", "gen-eden" }, false, new HashSet<string>()), scope);
        Ids(EventFiles.ToJson(merged)).Should().Equal("gen-creation", "gen-eden", "exo-oppression", "exo-wilderness", "ref-exodus");
    }

    [Fact]
    public void TheChecksSayWhatIsWrongAcrossBooksAndOnlyIdsStopASave()
    {
        var book = Store(Edited(document =>
        {
            Record(document, 0, 1)["id"] = "gen-day-one";
            Record(document, 0, 0)["verses"]!["end"] = "Genesis 3:30";
            Record(document, 1)["verses"]!["start"] = "Genesis 3:24";
            Record(document, 1)["verses"]!["end"] = "Genesis 2:4";
            Record(document, 1)["chronology"]!["amStart"] = 200;
            Record(document, 1)["importance"] = 21;
            Record(document, 1)["type"] = "story";
            Record(document, 1)["confidence"] = "sure";
            Record(document, 1)["crossReferences"] = new JsonArray("gen-nowhere");
            Record(document, 1)["location"]!["verse"] = "Exodus 41:1";
            Record(document, 1)["quotes"] = new JsonArray(new JsonObject { ["ref"] = "Genesis three", ["text"] = "x" });
        }).ToJsonString());

        var (issues, spans) = EventChecks.Check(book, Hebrew);

        issues.Where(i => i.Severity == EventChecks.Error).Select(i => (i.Record, i.Code))
            .Should().Equal(("gen-day-one", "id-duplicate"), ("gen-day-one", "id-duplicate"));
        issues.Select(i => (i.Record, i.Field, i.Code)).Should().Contain([
            ("gen-day-one", "verses.end", "verse-not-there"),
            ("gen-eden", "verses.end", "verse-order"),
            ("gen-eden", "chronology.amEnd", "am-order"),
            ("gen-eden", "importance", "importance-range"),
            ("gen-eden", "type", "type-unknown"),
            ("gen-eden", "confidence", "confidence-unknown"),
            ("gen-eden", "crossReferences", "crossref-unknown"),
            ("gen-eden", "location.verse", "verse-not-there"),
            ("gen-eden", "quotes.0.ref", "verse-unreadable"),
        ]);
        spans.Should().ContainSingle(s => s.Id == "gen-creation").Which.Should().Be(new EventSpan("gen-creation", "genesis", 1, 1, "genesis", 2, 3, "gen-creation"));
        spans.Should().NotContain(s => s.Id == "gen-eden");

        var outside = Store(Edited(document => Record(document, 0, 0)["verses"]!["end"] = "Genesis 2:10").ToJsonString());
        EventChecks.Check(outside, Hebrew).Issues.Should().ContainSingle()
            .Which.Should().Be(new EventIssue("gen-day-one", "verses.start", "outside-parent", EventChecks.Warning, "gen-creation", "gen-day-one"));
        EventChecks.Check(Store(Genesis), Hebrew).Issues.Should().BeEmpty();
        EventChecks.BooksIn(Store(Genesis)).Should().Equal(1);
    }

    [Fact]
    public void APeriodMaySpanBooksAndTwoBooksTellingOneThingAreSaidUntilTheOwnerSaysOtherwise()
    {
        var exodus = Store(Exodus);
        var numbers = Store("""
            {
              "records": [
                { "id": "num-wilderness", "type": "period", "title": "The Wilderness Wanderings (Numbers)",
                  "verses": { "start": "Numbers 10:11", "end": "Numbers 36:13" }, "chronology": { "amStart": 2669, "amEnd": 2708 } },
                { "id": "ref-exodus", "type": "reference", "title": "The Exodus from Egypt (Beyond Numbers)",
                  "verses": { "start": "Numbers 3:13", "end": "Numbers 3:13" } },
                { "id": "num-spies", "type": "event", "title": "The wilderness wandering",
                  "verses": { "start": "Numbers 13:1", "end": "Numbers 14:45" }, "chronology": { "amStart": 2669, "amEnd": 2669 } }
              ]
            }
            """);
        var store = new EventStore(new JsonObject(), new JsonObject(), new JsonObject(), [.. exodus.Records, .. numbers.Records]);

        var (issues, spans) = EventChecks.Check(store, Hebrew);

        spans.Should().Contain(new EventSpan("exo-wilderness", "exodus", 15, 22, "numbers", 36, 13, "exo-wilderness"));
        issues.Should().NotContain(i => i.Severity == EventChecks.Error, "references of different books may share an id");
        issues.Where(i => i.Code == "probable-duplicate").Select(i => (i.Record, i.Detail)).Should().Equal(
            ("exo-wilderness", "num-wilderness"), ("num-wilderness", "exo-wilderness"));

        var told = store with { Meta = new JsonObject { [EventChecks.Distinct] = new JsonArray(new JsonArray("num-wilderness", "exo-wilderness")) } };
        EventChecks.Check(told, Hebrew).Issues.Should().NotContain(i => i.Code == "probable-duplicate");
    }

    [Fact]
    public async Task AnUploadIsPreviewedThenKeptLoggedEditedPatchedAndExported()
    {
        var empty = await Json<EventStoreView>(await _http.GetAsync("/desk-api/events"));
        empty.Document.Should().BeNull();
        empty.Books.Should().BeEmpty();
        empty.PerBook.Should().BeEmpty();
        empty.Folder.Should().Be("Essenthos/events");

        var preview = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(Genesis, Encoding.UTF8, "application/json")));
        preview.Books.Select(b => (b.Book, b.Numbering)).Should().Equal(("genesis", "BHSA"));
        preview.Books[0].Chapters.Should().Equal(Chapters);
        preview.Detected.Should().BeTrue();
        preview.Stored.Should().BeFalse();
        preview.BaseSha.Should().BeNull();
        preview.Check.Diff!.Records.Should().HaveCount(4).And.OnlyContain(r => r.Change == "added");
        File.Exists(Stored).Should().BeFalse();

        var first = await Json<EventStoreView>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply", new
        {
            document = JsonNode.Parse(Genesis),
            accept = preview.Check.Diff.Records.Select(r => r.Key),
            meta = true,
            order = Array.Empty<string>(),
            note = "first upload",
            baseSha = (string?)null,
        }, Web));
        File.Exists(Stored).Should().BeTrue();
        Ids(first.Document).Should().Equal("gen-creation", "gen-eden");
        first.Document!["books"]!["genesis"]!["title"]!.GetValue<string>().Should().Be("Genesis: events and periods (schema v0.1)");
        first.Document!["books"]!["genesis"]!["$file"]!["generator"]!["run"]!.GetValue<int>().Should().Be(3);
        first.File!.Path.Should().Be("Essenthos/events/events.essx");
        first.Check.Spans.Should().HaveCount(4);
        first.Books.Should().ContainSingle().Which.Should().Match<EventBookInfo>(b => b.Book == "genesis" && b.Records == 4 && b.Described);

        var line = JsonNode.Parse(File.ReadAllLines(Log).Last())!;
        line["section"]!.GetValue<string>().Should().Be("events");
        line["action"]!.GetValue<string>().Should().Be("create");
        line["target"]!.GetValue<string>().Should().Be("events/events");
        line["label"]!.GetValue<string>().Should().Be("Genesis");
        line["after"]!["added"]!.AsArray().Should().HaveCount(4);
        line["after"]!["books"]!.AsArray().Select(b => b!.GetValue<string>()).Should().Equal("genesis");
        line["needs"].Should().BeNull();
        line["note"]!.GetValue<string>().Should().Be("first upload");

        // Exodus goes into the same store, after Genesis, and the Genesis records stay.
        var exodus = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(Exodus, Encoding.UTF8, "application/json")));
        exodus.Books.Select(b => b.Book).Should().Equal("exodus");
        exodus.Stored.Should().BeTrue();
        exodus.Check.Diff!.Records.Should().OnlyContain(r => r.Change == "added");
        var two = await Json<EventStoreView>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply", new
        {
            document = JsonNode.Parse(Exodus),
            accept = exodus.Check.Diff.Records.Select(r => r.Key),
            meta = true,
            baseSha = exodus.BaseSha,
        }, Web));
        Ids(two.Document).Should().Equal("gen-creation", "gen-eden", "exo-oppression", "exo-wilderness", "ref-exodus");
        two.Books.Select(b => (b.Book, b.Records)).Should().Equal(("genesis", 4L), ("exodus", 3L), ("numbers", 0L));
        JsonNode.Parse(File.ReadAllLines(Log).Last())!["label"]!.GetValue<string>().Should().Be("Exodus");

        var edited = JsonNode.Parse(two.Document!.ToJsonString())!.AsObject();
        Record(edited, 1)["title"] = "The garden of Eden";
        var stale = await _http.PutAsJsonAsync("/desk-api/events", new { document = edited, note = (string?)null, baseSha = "0" }, Web);
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var checkedEdit = await Json<EventCheckView>(await _http.PostAsJsonAsync("/desk-api/events/check", new { document = edited }, Web));
        checkedEdit.Diff!.Records.Should().ContainSingle().Which.Fields.Single().Field.Should().Be("title");

        var duplicate = JsonNode.Parse(edited.ToJsonString())!.AsObject();
        Record(duplicate, 1)["id"] = "gen-creation";
        var refused = await Json<EventRefusal>(
            await _http.PutAsJsonAsync("/desk-api/events", new { document = duplicate, baseSha = two.File!.Sha256 }, Web),
            HttpStatusCode.UnprocessableEntity);
        refused.Issues.Should().OnlyContain(i => i.Code == "id-duplicate");

        var saved = await Json<EventStoreView>(await _http.PutAsJsonAsync("/desk-api/events",
            new { document = edited, note = "renamed", baseSha = two.File.Sha256 }, Web));
        Record(saved.Document!.AsObject(), 1)["title"]!.GetValue<string>().Should().Be("The garden of Eden");
        saved.File!.Versions.Should().Be(2);
        var edit = JsonNode.Parse(File.ReadAllLines(Log).Last())!;
        edit["action"]!.GetValue<string>().Should().Be("edit");
        edit["before"]!["records"]!.GetValue<int>().Should().Be(7);
        edit["after"]!["changed"]!["gen-eden"]!["title"]!.AsArray().Select(v => v!.GetValue<string>())
            .Should().Equal("Eden", "The garden of Eden");

        var lines = File.ReadAllLines(Log).Length;
        var again = await Json<EventStoreView>(await _http.PutAsJsonAsync("/desk-api/events",
            new { document = edited, baseSha = saved.File.Sha256 }, Web));
        again.File!.Sha256.Should().Be(saved.File.Sha256);
        File.ReadAllLines(Log).Length.Should().Be(lines);

        var upload = Edited(document =>
        {
            Record(document, 0)["title"] = "The Creation";
            document["records"]!.AsArray().RemoveAt(1);
            document["records"]!.AsArray().Add(NewRecord("gen-fall", "The fall", "Genesis 3:1", "Genesis 3:24"));
        });
        var patch = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch",
            new StringContent(upload.ToJsonString(), Encoding.UTF8, "application/json")));
        patch.Check.Diff!.Records.Select(r => (r.Id, r.Change)).Should().Equal(
            ("gen-creation", "changed"), ("gen-fall", "added"), ("gen-eden", "removed"));

        var kept = await Json<EventStoreView>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply", new
        {
            document = upload,
            accept = new[] { "gen-creation", "gen-fall", "exo-wilderness" },
            meta = false,
            order = Array.Empty<string>(),
            baseSha = patch.BaseSha,
        }, Web));
        Ids(kept.Document).Should().Equal("gen-creation", "gen-fall", "gen-eden", "exo-oppression", "exo-wilderness", "ref-exodus");
        var applied = JsonNode.Parse(File.ReadAllLines(Log).Last())!;
        applied["action"]!.GetValue<string>().Should().Be("upload");
        applied["after"]!["removed"]!.AsArray().Should().BeEmpty();

        var export = await _http.GetAsync("/desk-api/events/export");
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        export.Content.Headers.ContentDisposition!.FileName.Should().Be("events.json");
        var exported = await export.Content.ReadAsStringAsync();
        var whole = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(exported, Encoding.UTF8, "application/json")));
        whole.Whole.Should().BeTrue();
        whole.Check.Diff!.IsEmpty.Should().BeTrue("the export uploads back as the store it is");

        var unreadable = await _http.PostAsync("/desk-api/events/patch", new StringContent("{ not json", Encoding.UTF8, "application/json"));
        unreadable.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task TheBooksFilesAreMergedOnceIntoTheStoreWithTheirSharedIdsNamedAndTheFilesKeptInHistory()
    {
        Directory.CreateDirectory(Folder);
        var genesis = Store(Edited(document =>
            document["records"]!.AsArray().Add(new JsonObject
            {
                ["id"] = "ref-exodus", ["type"] = "event", ["title"] = "The Exodus from Egypt (Beyond Genesis)",
                ["verses"] = new JsonObject { ["start"] = "Genesis 50:24", ["end"] = "Genesis 50:25" },
                ["crossReferences"] = new JsonArray(),
            })).ToJsonString());
        WritePerBook(Path.Combine(Folder, "genesis.essx"), "genesis", genesis);
        WritePerBook(Path.Combine(Folder, "exodus.essx"), "exodus", Store(Exodus));
        var logged = File.Exists(Log) ? File.ReadAllLines(Log).Length : 0;

        var waiting = await Json<EventStoreView>(await _http.GetAsync("/desk-api/events"));
        waiting.Document.Should().BeNull();
        waiting.PerBook.Select(f => (f.Book, f.Records)).Should().Equal(("genesis", 5L), ("exodus", 3L));

        var merged = await Json<EventStoreView>(await _http.PostAsJsonAsync("/desk-api/events/merge-books", new { note = "one store" }, Web));
        Ids(merged.Document).Should().Equal("gen-creation", "gen-eden", "ref-exodus", "exo-oppression", "exo-wilderness", "ref-exodus");
        merged.Document!["records"]!.AsArray()[0]!["children"]!.AsArray().Should().HaveCount(2);
        merged.Document["books"]!.AsObject().Select(b => b.Key).Should().Equal("genesis", "exodus");
        merged.Document["books"]!["genesis"]!["$file"]!["generator"]!["model"]!.GetValue<string>().Should().Be("a model");
        merged.PerBook.Should().BeEmpty();
        merged.Check.Issues.Where(i => i.Code == "id-duplicate").Select(i => i.Detail).Should().Equal("Genesis", "Exodus");
        File.Exists(Path.Combine(Folder, "genesis.essx")).Should().BeFalse();
        Directory.GetFiles(Path.Combine(Folder, "history", "genesis"), "*.essx").Should().ContainSingle();
        Directory.GetFiles(Path.Combine(Folder, "history", "exodus"), "*.essx").Should().ContainSingle();

        var lines = File.ReadAllLines(Log);
        lines.Should().HaveCount(logged + 1);
        var line = JsonNode.Parse(lines.Last())!;
        line["section"]!.GetValue<string>().Should().Be("events");
        line["action"]!.GetValue<string>().Should().Be("merge-books");
        line["target"]!.GetValue<string>().Should().Be("events/events");
        line["label"]!.GetValue<string>().Should().Be("Genesis, Exodus");
        line["before"]!["books"]!["genesis"]!.GetValue<int>().Should().Be(5);
        line["after"]!["records"]!.GetValue<int>().Should().Be(8);
        line["after"]!["sharedIds"]!["ref-exodus"]!.AsArray().Select(b => b!.GetValue<string>()).Should().Equal("Genesis", "Exodus");
        line["after"]!["moved"]!.AsArray().Should().HaveCount(2);
        line["note"]!.GetValue<string>().Should().Be("one store");

        (await _http.PostAsJsonAsync("/desk-api/events/merge-books", new { note = (string?)null }, Web)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // An upload waits until the shared id (an event's, which a reference may not share) is told apart; renaming one on the page lets it through.
        var upload = await _http.PostAsync("/desk-api/events/patch", new StringContent(Exodus, Encoding.UTF8, "application/json"));
        var preview = await Json<EventPatchView>(upload);
        preview.Check.Issues.Should().Contain(i => i.Code == "store-id-duplicate" && i.Severity == EventChecks.Error);
        var refused = await Json<EventRefusal>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply",
            new { document = JsonNode.Parse(Exodus), accept = Array.Empty<string>(), meta = true, baseSha = preview.BaseSha }, Web),
            HttpStatusCode.UnprocessableEntity);
        refused.Problem.Should().Contain("share an id");

        var renamed = merged.Document.DeepClone().AsObject();
        Record(renamed, 2)["id"] = "gen-ref-exodus";
        var saved = await Json<EventStoreView>(await _http.PutAsJsonAsync("/desk-api/events",
            new { document = renamed, note = "told apart", baseSha = merged.File!.Sha256 }, Web));
        saved.Check.Issues.Should().NotContain(i => i.Severity == EventChecks.Error);
        var accepted = await _http.PostAsJsonAsync("/desk-api/events/patch/apply",
            new { document = JsonNode.Parse(Exodus), accept = Array.Empty<string>(), meta = true, baseSha = saved.File!.Sha256 }, Web);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync());
    }

    [Fact]
    public void ReferencesAreReadInTheOriginalsNumberingUnlessTheFileNamesAnother()
    {
        var book = Store(JacobLeavesLaban);
        EventNumbering.Of(book.Meta, 1, _ => true).Should().Be(("BHSA", (string?)null));
        EventNumbering.OriginalOf(40).Should().Be("NESTLE1904");

        var (issues, spans) = EventChecks.Check(book, Hebrew);
        issues.Select(i => (i.Record, i.Field, i.Code, i.Detail)).Should().Equal(
            ("gen-paddan-aram", "verses.end", "verse-not-there", "Genesis 31:55"));
        spans.Should().Contain(new EventSpan("gen-jacob-wrestles", "genesis", 32, 23, "genesis", 32, 33, "gen-jacob-wrestles"));
        spans.Should().Contain(new EventSpan("gen-laban-departs", "genesis", 32, 1, "genesis", 32, 1, "gen-laban-departs"));
        var events = book.Records.Where(r => r.Type == "event").Select(r => r.Id).ToHashSet();
        var covered = spans.Where(s => events.Contains(s.Id)).ToList();
        Enumerable.Range(1, Chapters[31])
            .Where(verse => !covered.Any(s => (s.StartChapter, s.StartVerse).CompareTo((32, verse)) <= 0
                                              && (s.EndChapter, s.EndVerse).CompareTo((32, verse)) >= 0))
            .Should().BeEmpty("every verse of Genesis 32, 24-32 among them, lies in an event");

        var english = Store(Versified("kjv"));
        EventNumbering.Of(english.Meta, 1, text => text == "KJV").Should().Be(("KJV", (string?)null));
        EventChecks.Check(english, _ => EnglishGenesis).Issues.Select(i => (i.Record, i.Field, i.Code)).Should().Equal(
            ("gen-jacob-wrestles", "verses.end", "verse-not-there"));

        EventNumbering.Of(Store(Versified("Vulgate")).Meta, 1, text => text == "KJV").Should().Be(("BHSA", "Vulgate"));
    }

    [Fact]
    public async Task EachBookIsCheckedInTheNumberingItsDescriptionNames()
    {
        async Task<EventPatchView> Preview(string json) =>
            await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(json, Encoding.UTF8, "application/json")));

        var hebrew = await Preview(JacobLeavesLaban);
        hebrew.Books.Single().Numbering.Should().Be("BHSA");
        hebrew.Books.Single().Chapters![30].Should().Be(54);
        hebrew.Check.Issues.Select(i => i.Detail).Should().Equal("Genesis 31:55");

        var english = await Preview(Versified("KJV"));
        english.Books.Single().Numbering.Should().Be("KJV");
        english.Books.Single().Chapters.Should().Equal(EnglishGenesis);
        english.Check.Issues.Select(i => i.Detail).Should().Equal("Genesis 32:33");

        var unknown = await Preview(Versified("Vulgate"));
        unknown.Books.Single().Numbering.Should().Be("BHSA");
        unknown.Check.Issues.Select(i => (i.Record, i.Field, i.Code, i.Detail)).Should().Equal(
            ((string?)null, "books.genesis.versification", "versification-unknown", "Vulgate"),
            ("gen-paddan-aram", "verses.end", "verse-not-there", "Genesis 31:55"));
    }

    /// <summary>
    /// Records of three books: the stub of Amalek written once in Genesis and once in Numbers (a model writes a stub in
    /// each book that mentions the record), the record they stand for in Exodus, and the kinds the later books add.
    /// </summary>
    private const string Stubs = """
        {
          "meta": { "title": "Stubs" },
          "records": [
            { "id": "gen-amalek-struck", "type": "event", "title": "Chedorlaomer strikes the country of the Amalekites",
              "verses": { "start": "Genesis 14:7", "end": "Genesis 14:7" }, "crossReferences": ["ref-amalek"] },
            { "id": "ref-amalek", "type": "reference", "title": "Reference: Amalek",
              "verses": { "start": "Genesis 14:7", "end": "Genesis 14:7" } },
            { "id": "gen-perez", "type": "genealogy", "title": "Perez and Zerah",
              "verses": { "start": "Genesis 38:27", "end": "Genesis 38:30" } },
            { "id": "exo-amalek-battle", "type": "event", "title": "The battle with Amalek",
              "verses": { "start": "Exodus 17:8", "end": "Exodus 17:16" } },
            { "id": "exo-officers", "type": "list", "title": "The officers of thousands",
              "verses": { "start": "Exodus 18:21", "end": "Exodus 18:26" } },
            { "id": "num-oracles", "type": "event", "title": "Balaam's last oracles",
              "verses": { "start": "Numbers 24:15", "end": "Numbers 24:25" }, "crossReferences": ["ref-amalek"] },
            { "id": "ref-amalek", "type": "reference", "title": "Reference: Amalek (Numbers)",
              "verses": { "start": "Numbers 24:20", "end": "Numbers 24:20" } }
          ]
        }
        """;

    private static EventStore With(EventStore store, params EventRecord[] more) => store with { Records = [.. store.Records, .. more] };

    private static EventRecord Blank(string id, string type, string start) =>
        new(id, null, type, id, null, start, start, null, null, null, null, null, [], null, null, [], [], [], null, [], null);

    [Fact]
    public void PoemsWisdomAndCustomsAreKinds()
    {
        var store = Store("""
            {
              "meta": { "title": "Poetry" },
              "records": [
                { "id": "gen-song", "type": "poem", "title": "Lamech's song",
                  "verses": { "start": "Genesis 4:23", "end": "Genesis 4:24" } },
                { "id": "gen-saying", "type": "wisdom", "title": "A saying",
                  "verses": { "start": "Genesis 10:9", "end": "Genesis 10:9" } },
                { "id": "gen-custom", "type": "custom", "title": "A custom",
                  "verses": { "start": "Genesis 32:32", "end": "Genesis 32:32" } },
                { "id": "gen-other", "type": "hymn", "title": "Not a kind",
                  "verses": { "start": "Genesis 4:25", "end": "Genesis 4:25" } }
              ]
            }
            """);

        EventChecks.Check(store, Hebrew).Issues.Select(i => (i.Record, i.Code)).Should().Equal(("gen-other", "type-unknown"));
    }

    [Fact]
    public void ReferencesOfDifferentBooksMayShareAnIdAndListsAndGenealogiesAreKinds()
    {
        var store = Store(Stubs);
        EventChecks.KeysOf(store.Records).Should().Equal(
            "gen-amalek-struck", "ref-amalek@genesis", "gen-perez", "exo-amalek-battle", "exo-officers", "num-oracles", "ref-amalek@numbers");

        var (issues, spans) = EventChecks.Check(store, Hebrew);
        issues.Select(i => (i.Key, i.Code)).Should().Equal(
            ("ref-amalek@genesis", "stub-no-target"), ("ref-amalek@numbers", "stub-no-target"));
        spans.Select(s => s.Key).Should().Contain(["ref-amalek@genesis", "ref-amalek@numbers"]);
        spans.Single(s => s.Key == "ref-amalek@numbers").Should().Match<EventSpan>(s => s.Id == "ref-amalek" && s.StartChapter == 24);
        EventChecks.KindOf("genealogy").Should().Be("genealogy-note");
        EventChecks.KindOf("list").Should().Be("list");

        // A reference standing for a record the store holds says nothing; one standing for no record is said.
        var resolved = store with
        {
            Records = [.. store.Records.Select(r => r.Id == "ref-amalek" && r.VerseStart!.StartsWith("Numbers")
                ? r.WithExtra((EventFiles.TargetKey, "exo-amalek-battle"), (EventFiles.TargetRationaleKey, "The battle the oracle recalls."))
                : r.Id == "ref-amalek" ? r.WithExtra((EventFiles.TargetKey, "exo-nowhere")) : r)],
        };
        EventChecks.Check(resolved, Hebrew).Issues.Select(i => (i.Key, i.Code, i.Detail)).Should().Equal(
            ("ref-amalek@genesis", "target-unknown", "exo-nowhere"));
        resolved.Records[6].Target.Should().Be("exo-amalek-battle");
        resolved.Records[6].TargetRationale.Should().Be("The battle the oracle recalls.");

        // An id a reference shares with a record of another kind, or two references of one book share, is a clash.
        var clash = With(store, Blank("ref-amalek", "event", "Exodus 17:14"));
        EventChecks.Check(clash, Hebrew).Issues.Where(i => i.Severity == EventChecks.Error).Select(i => i.Key)
            .Should().Equal("ref-amalek@genesis", "ref-amalek@numbers", "ref-amalek");
        var twice = With(store, Blank("ref-amalek", "reference", "Numbers 24:7"));
        EventChecks.Check(twice, Hebrew).Issues.Where(i => i.Severity == EventChecks.Error).Select(i => i.Key)
            .Should().Equal("ref-amalek@numbers", "ref-amalek@numbers");
    }

    [Fact]
    public void AnUploadChangesTheStubOfItsOwnBookAndLeavesTheOtherBooksStubs()
    {
        var stored = Store(Stubs);
        var numbers = Store("""
            {
              "records": [
                { "id": "num-oracles", "type": "event", "title": "Balaam's last oracles",
                  "verses": { "start": "Numbers 24:15", "end": "Numbers 24:25" }, "crossReferences": ["ref-amalek"] },
                { "id": "ref-amalek", "type": "reference", "title": "Reference: Amalek, first of the nations",
                  "verses": { "start": "Numbers 24:20", "end": "Numbers 24:20" } }
              ]
            }
            """);
        var (upload, scope, _) = EventBoard.Upload(numbers, null);
        var diff = EventPatch.Diff(stored, upload, scope);
        diff.Records.Select(r => (r.Id, r.Key, r.Change)).Should().Equal(("ref-amalek", "ref-amalek@numbers", "changed"));
        var kept = EventPatch.Merge(stored, upload, new EventAcceptance(new HashSet<string> { "ref-amalek@numbers" }, false, new HashSet<string>()), scope);
        kept.Records.Where(r => r.Id == "ref-amalek").Select(r => r.Title).Should().Equal("Reference: Amalek", "Reference: Amalek, first of the nations");

        var joshua = Store("""
            { "records": [ { "id": "ref-amalek", "type": "reference", "title": "Reference: Amalek (Joshua)",
                             "verses": { "start": "Joshua 13:1", "end": "Joshua 13:1" } } ] }
            """);
        var (fromJoshua, joshuaScope, _) = EventBoard.Upload(joshua, null);
        EventPatch.Diff(kept, fromJoshua, joshuaScope).Records.Select(r => (r.Key, r.Change)).Should().Equal(("ref-amalek@joshua", "added"));
        var three = EventPatch.Merge(kept, fromJoshua, new EventAcceptance(new HashSet<string> { "ref-amalek@joshua" }, false, new HashSet<string>()), joshuaScope);
        three.Records.Count(r => r.Id == "ref-amalek").Should().Be(3);
        EventChecks.Check(three, Hebrew).Issues.Should().NotContain(i => i.Severity == EventChecks.Error);
    }

    [Fact]
    public async Task SeveralBooksInOneFileUploadAsTheirFilesWouldOneByOne()
    {
        var exodus = JsonNode.Parse(Exodus)!.AsObject();
        var samuel = JsonNode.Parse("""
            { "meta": { "title": "1 Samuel" }, "records": [ { "id": "1sam-hannah", "type": "event", "title": "Hannah's prayer",
              "verses": { "start": "1Samuel 1:9", "end": "1Samuel 1:18" } } ] }
            """)!.AsObject();
        var collection = new JsonObject
        {
            ["meta"] = new JsonObject { ["title"] = "Historical books", ["booksIncluded"] = new JsonArray("exodus", "1samuel") },
            ["books"] = new JsonArray(
                new JsonObject { ["book"] = "exodus", ["meta"] = exodus["meta"]!.DeepClone(), ["records"] = exodus["records"]!.DeepClone() },
                new JsonObject { ["book"] = "1samuel", ["meta"] = samuel["meta"]!.DeepClone(), ["records"] = samuel["records"]!.DeepClone(), ["seam"] = "checked" }),
        };

        var read = EventFiles.FromJson(collection);
        read.Collection.Should().BeTrue();
        read.Books.Select(b => b.Key).Should().Equal("exodus", "1-samuel");
        read.Books["1-samuel"]!["$file"]!["seam"]!.GetValue<string>().Should().Be("checked");
        var (upload, scope, _) = EventBoard.Upload(read, null);
        scope.Whole.Should().BeFalse();
        scope.Books.Should().BeEquivalentTo([2, 9]);
        upload.Meta.Should().BeEmpty("the collection's own description is of the bundle, not of a book or of the store");

        var preview = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch",
            new StringContent(collection.ToJsonString(), Encoding.UTF8, "application/json")));
        preview.Books.Select(b => b.Book).Should().Equal("exodus", "1-samuel");
        var one = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(Exodus, Encoding.UTF8, "application/json")));
        var other = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(samuel.ToJsonString(), Encoding.UTF8, "application/json")));
        preview.Check.Diff!.Records.Select(r => r.Key).Should().Equal(
            [.. one.Check.Diff!.Records.Select(r => r.Key), .. other.Check.Diff!.Records.Select(r => r.Key)]);

        var kept = await Json<EventStoreView>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply", new
        {
            document = collection,
            accept = preview.Check.Diff.Records.Select(r => r.Key),
            meta = true,
            baseSha = (string?)null,
        }, Web));
        Ids(kept.Document).Should().Equal("exo-oppression", "exo-wilderness", "ref-exodus", "1sam-hannah");
        kept.Document!["books"]!["exodus"]!["title"]!.GetValue<string>().Should().Be("Exodus: events and periods");
        kept.Document["books"]!["1-samuel"]!["title"]!.GetValue<string>().Should().Be("1 Samuel");
        JsonNode.Parse(File.ReadAllLines(Log).Last())!["label"]!.GetValue<string>().Should().Be("Exodus, 1 Samuel");
    }

    /// <summary>A map as the model writes it beside the books' files: one stub resolved, one joint, one with no target, one the store lacks.</summary>
    private const string Map = """
        {
          "meta": { "name": "torah-crossrefs.json" },
          "entries": [
            { "stubId": "ref-amalek", "inFile": "numbers-events-periods.json", "topic": "Amalek",
              "mentionedAtVerses": [ { "recordId": "num-oracles", "verses": "Numbers 24:20" } ],
              "stubRecordVerses": "Numbers 24:20", "status": "resolved-candidate",
              "candidateTarget": { "file": "exodus-events-periods.json", "recordId": "exo-amalek-battle", "title": "The battle with Amalek",
                                   "verses": { "start": "Exodus 17:8", "end": "Exodus 17:16" }, "rationale": "The battle the oracle recalls." } },
            { "stubId": "ref-officers", "inFile": "genesis-events-periods.json", "topic": "The officers",
              "note": "Not a stub in the book file: the map carries the joint so the merge can add the link.",
              "mentionedAtVerses": [ { "recordId": "gen-amalek-struck", "verses": "Genesis 14:7" } ],
              "status": "resolved-candidate",
              "candidateTarget": { "file": "exodus-events-periods.json", "recordId": "exo-officers", "rationale": "A joint." } },
            { "stubId": "ref-amalek", "inFile": "genesis-events-periods.json", "topic": "Amalek",
              "mentionedAtVerses": [ { "recordId": "gen-amalek-struck", "verses": "Genesis 14:7" } ],
              "status": "no-target", "reason": "Amalek is not yet born." },
            { "stubId": "ref-ghost", "inFile": "ruth-events-periods.json", "mentionedAtVerses": [ { "recordId": "ruth-nobody" } ],
              "status": "resolved-candidate", "candidateTarget": { "recordId": "exo-amalek-battle", "rationale": "None." } }
          ],
          "coverage": { "verification": "by hand" }
        }
        """;

    [Fact]
    public async Task ACrossReferenceMapGivesStubsTheirTargetsPreviewedKeptAndLogged()
    {
        var refused = await Json<EventRefusal>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply",
            new { document = JsonNode.Parse(Map), accept = Array.Empty<string>(), meta = false, baseSha = (string?)null }, Web),
            HttpStatusCode.UnprocessableEntity);
        refused.Problem.Should().Contain("Upload the books first");

        var stubs = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(Stubs, Encoding.UTF8, "application/json")));
        var stored = await Json<EventStoreView>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply", new
        {
            document = JsonNode.Parse(Stubs),
            accept = stubs.Check.Diff!.Records.Select(r => r.Key),
            meta = true,
            baseSha = (string?)null,
        }, Web));
        stored.Check.Issues.Should().NotContain(i => i.Severity == EventChecks.Error);
        EventMaps.BookOfFile("1samuel-events-periods.json").Should().Be(9);
        EventMaps.BookOfFile("2chronicles-events-periods.json").Should().Be(14);

        var preview = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(Map, Encoding.UTF8, "application/json")));
        preview.Map!.Name.Should().Be("torah-crossrefs.json");
        preview.Map.Outcomes.Select(o => (o.Stub, o.Book, o.Applied)).Should().Equal(
            ("ref-amalek", "numbers", EventMaps.Applied), ("ref-officers", "genesis", EventMaps.Joined),
            ("ref-amalek", "genesis", EventMaps.Unresolved), ("ref-ghost", "ruth", EventMaps.NotFound));
        preview.Map.Outcomes[2].Reason.Should().Be("Amalek is not yet born.");
        preview.Check.Diff!.Records.Select(r => (r.Key, r.Change)).Should().Equal(
            ("gen-amalek-struck", "changed"), ("ref-amalek@numbers", "changed"));
        preview.Check.Diff.Records[1].Fields.Select(f => f.Field).Should().Equal("target", "targetRationale");
        preview.Check.Diff.Records[0].Fields.Select(f => f.Field).Should().Equal("crossReferences");
        preview.Check.Issues.Should().NotContain(i => i.Severity == EventChecks.Error);
        preview.Books.Select(b => b.Book).Should().Equal("genesis", "numbers");

        var kept = await Json<EventStoreView>(await _http.PostAsJsonAsync("/desk-api/events/patch/apply", new
        {
            document = JsonNode.Parse(Map),
            accept = preview.Check.Diff.Records.Select(r => r.Key),
            meta = false,
            note = "the Torah's map",
            baseSha = preview.BaseSha,
        }, Web));
        var records = kept.Document!["records"]!.AsArray();
        records[6]!["target"]!.GetValue<string>().Should().Be("exo-amalek-battle");
        records[6]!["targetRationale"]!.GetValue<string>().Should().Be("The battle the oracle recalls.");
        records[1]!["target"].Should().BeNull("the map gives Genesis's stub no target");
        records[0]!["crossReferences"]!.AsArray().Select(c => c!.GetValue<string>()).Should().Equal("ref-amalek", "exo-officers");
        kept.Check.Issues.Where(i => i.Code == "stub-no-target").Select(i => i.Key).Should().Equal("ref-amalek@genesis");

        var line = JsonNode.Parse(File.ReadAllLines(Log).Last())!;
        line["section"]!.GetValue<string>().Should().Be("events");
        line["action"]!.GetValue<string>().Should().Be("map");
        line["label"]!.GetValue<string>().Should().Be("Genesis, Numbers");
        line["after"]!["changed"]!["ref-amalek@numbers"]!["target"]!.AsArray().Select(v => v?.GetValue<string>())
            .Should().Equal(null, "exo-amalek-battle");
        line["note"]!.GetValue<string>().Should().Be("the Torah's map");

        var again = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(Map, Encoding.UTF8, "application/json")));
        again.Check.Diff!.IsEmpty.Should().BeTrue();
        again.Map!.Outcomes.Take(2).Select(o => o.Applied).Should().Equal(EventMaps.Same, EventMaps.Same);

        // The store's export carries the targets and uploads back as it is.
        var exported = await (await _http.GetAsync("/desk-api/events/export")).Content.ReadAsStringAsync();
        var whole = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(exported, Encoding.UTF8, "application/json")));
        whole.Check.Diff!.IsEmpty.Should().BeTrue();
    }
}
