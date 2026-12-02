using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Essenthos.Core.Desk;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Essenthos.Core.Tests.Platform;

/// <summary>
/// The console's events page: a model's JSON of a book kept as ESSX and read back whole, the patch an upload makes
/// against what is stored and the book the owner keeps of it, the checks, and the endpoints that save and log it.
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

    /// <summary>The last verse of each chapter of Genesis in the King James' numbering.</summary>
    private static readonly int[] EnglishGenesis =
    [
        31, 25, 24, 26, 32, 22, 24, 22, 29, 32, 32, 20, 18, 24, 21, 16, 27, 33, 38, 18, 34, 24, 20, 67, 34,
        35, 46, 22, 35, 43, 55, 32, 20, 31, 29, 43, 36, 30, 23, 23, 57, 38, 34, 34, 28, 34, 31, 22, 33, 26,
    ];

    /// <summary>The same in the Hebrew's (BHSA's): Laban's leaving is 32:1 there, and chapter 32 runs to 33.</summary>
    private static readonly int[] Chapters = [.. EnglishGenesis.Select((last, index) => index switch { 30 => 54, 31 => 33, _ => last })];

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

    private string Stored => Path.Combine(Resources, "Essenthos", "events", "genesis.essx");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(Repository, "Resources", "Essenthos"));
        Directory.CreateDirectory(Path.Combine(_root, "workspace", ".avioniq"));
        await WriteVerses("BHSA", Chapters);
        await WriteVerses("KJV", EnglishGenesis);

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

    /// <summary>A text's verse list in the build store, holding Genesis with the chapters given.</summary>
    private async Task WriteVerses(string text, int[] chapters)
    {
        var folder = Path.Combine(Resources, "Essenthos", "texts", text);
        Directory.CreateDirectory(folder);
        var verses = new StringBuilder("own\tseq\twords\th_text\th_ann\n");
        var seq = 0;
        for (var chapter = 1; chapter <= chapters.Length; chapter++)
        {
            for (var verse = 1; verse <= chapters[chapter - 1]; verse++)
            {
                verses.Append($"1.{chapter}:{verse}\t{++seq}\t5\t0000000000000000\t0000000000000000\n");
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

    private static EventBook Book(string json) => EventFiles.FromJson(JsonNode.Parse(json));

    private static JsonObject Edited(Action<JsonObject> edit)
    {
        var document = JsonNode.Parse(Genesis)!.AsObject();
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

    [Fact]
    public void ABookKeptAsEssxReadsBackAsTheSameJsonEveryFieldAndChildIncluded()
    {
        var path = Path.Combine(_root, "round-trip.essx");
        var book = Book(Genesis);
        book.Records.Select(r => (r.Id, r.Parent)).Should().Equal(
            ("gen-creation", null), ("gen-day-one", "gen-creation"), ("gen-day-two", "gen-creation"), ("gen-eden", null));

        EventFiles.Write(path, "genesis", book);
        var read = EventFiles.Read(path);

        JsonNode.DeepEquals(EventFiles.ToJson(read), JsonNode.Parse(Genesis)).Should().BeTrue(EventFiles.ToJson(read).ToJsonString());
        using var file = Essenthos.Core.Products.Essx.EssxReader.Open(path);
        file.Tables.Select(t => t.Name).Should().Equal("records", "assumptions", "participants", "cross_references", "disputes", "quotes", "meta");
        file.Table("records").RowCount.Should().Be(4);
        file.Table("participants").RowCount.Should().Be(5);
        file.Header.Product.Should().Be("Essenthos/events/genesis.essx");
        file.Header.IsHandWritten.Should().BeTrue();
        file.Verify().Should().BeTrue();
    }

    [Fact]
    public void AFileThatIsNotAnEventsFileIsRefusedSayingWhere()
    {
        var notText = () => Book("""{"records":[{"id":"a","title":3}]}""");
        notText.Should().Throw<EventFormatException>().WithMessage("The title of record a is not text.");
        var halfYear = () => Book("""{"records":[{"id":"a","chronology":{"amStart":1.5}}]}""");
        halfYear.Should().Throw<EventFormatException>().WithMessage("*1.5, not a whole number*");
        var noRecords = () => Book("""{"meta":{}}""");
        noRecords.Should().Throw<EventFormatException>();
    }

    [Fact]
    public void ThePatchSaysWhatIsAddedChangedAndRemovedFieldByField()
    {
        var after = Book(Edited(document =>
        {
            Record(document, 0)["title"] = "The Creation";
            Record(document, 0)["participants"]!.AsArray().Add("Light");
            Record(document, 0)["children"]!.AsArray().RemoveAt(1);
            document["records"]!.AsArray().Insert(1, NewRecord("gen-fall", "The fall", "Genesis 3:1", "Genesis 3:24"));
            document["meta"]!["title"] = "Genesis, revised";
        }).ToJsonString());

        var diff = EventPatch.Diff(Book(Genesis), after);

        diff.Records.Select(r => (r.Id, r.Change)).Should().Equal(("gen-creation", "changed"), ("gen-fall", "added"), ("gen-day-two", "removed"));
        diff.Records[0].Fields.Select(f => f.Field).Should().Equal("title", "participants");
        diff.Records[0].Fields[0].Before!.GetValue<string>().Should().Be("Creation");
        diff.Records[0].Fields[0].After!.GetValue<string>().Should().Be("The Creation");
        diff.Records[1].Fields.Select(f => f.Field).Should().Contain(["type", "title", "verses.start", "importance"]);
        diff.Meta.Should().ContainSingle().Which.Field.Should().Be("meta.title");
        diff.Order.Should().BeEmpty();
        diff.Unchanged.Should().Be(2);
        EventPatch.Diff(Book(Genesis), Book(Genesis)).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void TheOwnerKeepsOnlyWhatHeAcceptsAndTheOrderHeChose()
    {
        var after = Book(Edited(document =>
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
        var before = Book(Genesis);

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

        var orphan = () => EventPatch.Merge(before, Book("""{"records":[{"id":"gen-day-one","title":"alone"}]}"""),
            new EventAcceptance(new HashSet<string> { "gen-creation" }, false, new HashSet<string>()));
        orphan.Should().Throw<EventMergeException>().Which.Problems.Should().Contain(p => p.Contains("gen-day-two"));
    }

    [Fact]
    public void TheChecksSayWhatIsWrongAndOnlyIdsStopASave()
    {
        var book = Book(Edited(document =>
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
            Record(document, 1)["location"]!["verse"] = "Exodus 3:1";
            Record(document, 1)["quotes"] = new JsonArray(new JsonObject { ["ref"] = "Genesis three", ["text"] = "x" });
        }).ToJsonString());

        var (issues, spans) = EventChecks.Check(book, 1, Chapters);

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
            ("gen-eden", "location.verse", "verse-other-book"),
            ("gen-eden", "quotes.0.ref", "verse-unreadable"),
        ]);
        spans.Should().ContainSingle(s => s.Id == "gen-creation").Which.Should().Be(new EventSpan("gen-creation", 1, 1, 2, 3));
        spans.Should().NotContain(s => s.Id == "gen-eden");

        var outside = Book(Edited(document => Record(document, 0, 0)["verses"]!["end"] = "Genesis 2:10").ToJsonString());
        EventChecks.Check(outside, 1, Chapters).Issues.Should().ContainSingle()
            .Which.Should().Be(new EventIssue("gen-day-one", "verses.start", "outside-parent", EventChecks.Warning, "gen-creation"));
        EventChecks.Check(Book(Genesis), 1, Chapters).Issues.Should().BeEmpty();
        EventChecks.BookOf(Book(Genesis)).Should().Be(1);
    }

    [Fact]
    public async Task AnUploadIsPreviewedThenKeptLoggedEditedAndPatched()
    {
        var empty = await Json<EventBooksResponse>(await _http.GetAsync("/desk-api/events"));
        empty.Books.Should().BeEmpty();
        empty.Folder.Should().Be("Essenthos/events");

        var preview = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(Genesis, Encoding.UTF8, "application/json")));
        preview.Book.Should().Be("genesis");
        preview.Detected.Should().BeTrue();
        preview.Stored.Should().BeFalse();
        preview.BaseSha.Should().BeNull();
        preview.Numbering.Should().Be("BHSA");
        preview.Chapters.Should().Equal(Chapters);
        preview.Check.Diff!.Records.Should().HaveCount(4).And.OnlyContain(r => r.Change == "added");
        File.Exists(Stored).Should().BeFalse();

        var first = await Json<EventBookView>(await _http.PostAsJsonAsync("/desk-api/events/genesis/patch", new
        {
            document = JsonNode.Parse(Genesis),
            accept = preview.Check.Diff.Records.Select(r => r.Id),
            meta = true,
            order = Array.Empty<string>(),
            note = "first upload",
            baseSha = (string?)null,
        }, Web));
        File.Exists(Stored).Should().BeTrue();
        JsonNode.DeepEquals(first.Document, JsonNode.Parse(Genesis)).Should().BeTrue();
        first.File!.Path.Should().Be("Essenthos/events/genesis.essx");
        first.Check.Spans.Should().HaveCount(4);
        first.Numbering.Should().Be("BHSA");
        first.Chapters![31].Should().Be(33);

        var line = JsonNode.Parse(File.ReadAllLines(Log).Last())!;
        line["section"]!.GetValue<string>().Should().Be("events");
        line["action"]!.GetValue<string>().Should().Be("create");
        line["target"]!.GetValue<string>().Should().Be("events/genesis");
        line["label"]!.GetValue<string>().Should().Be("Genesis");
        line["after"]!["added"]!.AsArray().Should().HaveCount(4);
        line["needs"].Should().BeNull();
        line["note"]!.GetValue<string>().Should().Be("first upload");

        var listed = await Json<EventBooksResponse>(await _http.GetAsync("/desk-api/events"));
        listed.Books.Should().ContainSingle().Which.Records.Should().Be(4);

        var edited = Edited(document => Record(document, 1)["title"] = "The garden of Eden");
        var stale = await _http.PutAsJsonAsync("/desk-api/events/genesis", new { document = edited, note = (string?)null, baseSha = "0" }, Web);
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var checkedEdit = await Json<EventCheckView>(await _http.PostAsJsonAsync("/desk-api/events/genesis/check", new { document = edited }, Web));
        checkedEdit.Diff!.Records.Should().ContainSingle().Which.Fields.Single().Field.Should().Be("title");

        var duplicate = Edited(document => Record(document, 1)["id"] = "gen-creation");
        var refused = await Json<EventRefusal>(
            await _http.PutAsJsonAsync("/desk-api/events/genesis", new { document = duplicate, baseSha = first.File.Sha256 }, Web),
            HttpStatusCode.UnprocessableEntity);
        refused.Issues.Should().OnlyContain(i => i.Code == "id-duplicate");

        var saved = await Json<EventBookView>(await _http.PutAsJsonAsync("/desk-api/events/genesis",
            new { document = edited, note = "renamed", baseSha = first.File.Sha256 }, Web));
        Record(saved.Document!.AsObject(), 1)["title"]!.GetValue<string>().Should().Be("The garden of Eden");
        saved.File!.Versions.Should().Be(1);
        var edit = JsonNode.Parse(File.ReadAllLines(Log).Last())!;
        edit["action"]!.GetValue<string>().Should().Be("edit");
        edit["before"]!["records"]!.GetValue<int>().Should().Be(4);
        edit["after"]!["changed"]!["gen-eden"]!["title"]!.AsArray().Select(v => v!.GetValue<string>())
            .Should().Equal("Eden", "The garden of Eden");

        var lines = File.ReadAllLines(Log).Length;
        var again = await Json<EventBookView>(await _http.PutAsJsonAsync("/desk-api/events/genesis",
            new { document = edited, baseSha = saved.File.Sha256 }, Web));
        again.File!.Sha256.Should().Be(saved.File.Sha256);
        File.ReadAllLines(Log).Length.Should().Be(lines);

        var upload = Edited(document =>
        {
            Record(document, 0)["title"] = "The Creation";
            document["records"]!.AsArray().RemoveAt(1);
            document["records"]!.AsArray().Add(NewRecord("gen-fall", "The fall", "Genesis 3:1", "Genesis 3:24"));
        });
        var patch = await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch?book=genesis",
            new StringContent(upload.ToJsonString(), Encoding.UTF8, "application/json")));
        patch.Stored.Should().BeTrue();
        patch.Detected.Should().BeFalse();
        patch.Check.Diff!.Records.Select(r => (r.Id, r.Change)).Should().Equal(
            ("gen-creation", "changed"), ("gen-fall", "added"), ("gen-eden", "removed"));

        var kept = await Json<EventBookView>(await _http.PostAsJsonAsync("/desk-api/events/genesis/patch", new
        {
            document = upload,
            accept = new[] { "gen-creation", "gen-fall" },
            meta = false,
            order = Array.Empty<string>(),
            baseSha = patch.BaseSha,
        }, Web));
        kept.Document!["records"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()).Should().Equal("gen-creation", "gen-fall", "gen-eden");
        var applied = JsonNode.Parse(File.ReadAllLines(Log).Last())!;
        applied["action"]!.GetValue<string>().Should().Be("upload");
        applied["after"]!["removed"]!.AsArray().Should().BeEmpty();

        var unreadable = await _http.PostAsync("/desk-api/events/patch", new StringContent("{ not json", Encoding.UTF8, "application/json"));
        unreadable.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await _http.GetAsync("/desk-api/events/nowhere")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void ReferencesAreReadInTheOriginalsNumberingUnlessTheFileNamesAnother()
    {
        var book = Book(JacobLeavesLaban);
        EventNumbering.Of(book.Meta, 1, _ => true).Should().Be(("BHSA", (string?)null));
        EventNumbering.OriginalOf(40).Should().Be("NESTLE1904");

        var (issues, spans) = EventChecks.Check(book, 1, Chapters);
        issues.Select(i => (i.Record, i.Field, i.Code, i.Detail)).Should().Equal(
            ("gen-paddan-aram", "verses.end", "verse-not-there", "Genesis 31:55"));
        spans.Should().Contain(new EventSpan("gen-jacob-wrestles", 32, 23, 32, 33));
        spans.Should().Contain(new EventSpan("gen-laban-departs", 32, 1, 32, 1));
        var events = book.Records.Where(r => r.Type == "event").Select(r => r.Id).ToHashSet();
        var covered = spans.Where(s => events.Contains(s.Id)).ToList();
        Enumerable.Range(1, Chapters[31])
            .Where(verse => !covered.Any(s => (s.StartChapter, s.StartVerse).CompareTo((32, verse)) <= 0
                                              && (s.EndChapter, s.EndVerse).CompareTo((32, verse)) >= 0))
            .Should().BeEmpty("every verse of Genesis 32, 24-32 among them, lies in an event");

        var english = Book(Versified("kjv"));
        EventNumbering.Of(english.Meta, 1, text => text == "KJV").Should().Be(("KJV", (string?)null));
        EventChecks.Check(english, 1, EnglishGenesis).Issues.Select(i => (i.Record, i.Field, i.Code)).Should().Equal(
            ("gen-jacob-wrestles", "verses.end", "verse-not-there"));

        EventNumbering.Of(Book(Versified("Vulgate")).Meta, 1, text => text == "KJV").Should().Be(("BHSA", "Vulgate"));
    }

    [Fact]
    public async Task TheBookIsCheckedInTheNumberingItsFileNames()
    {
        async Task<EventPatchView> Preview(string json) =>
            await Json<EventPatchView>(await _http.PostAsync("/desk-api/events/patch", new StringContent(json, Encoding.UTF8, "application/json")));

        var hebrew = await Preview(JacobLeavesLaban);
        hebrew.Numbering.Should().Be("BHSA");
        hebrew.Chapters![30].Should().Be(54);
        hebrew.Check.Issues.Select(i => i.Detail).Should().Equal("Genesis 31:55");

        var english = await Preview(Versified("KJV"));
        english.Numbering.Should().Be("KJV");
        english.Chapters.Should().Equal(EnglishGenesis);
        english.Check.Issues.Select(i => i.Detail).Should().Equal("Genesis 32:33");

        var unknown = await Preview(Versified("Vulgate"));
        unknown.Numbering.Should().Be("BHSA");
        unknown.Check.Issues.Select(i => (i.Record, i.Field, i.Code, i.Detail)).Should().Equal(
            ((string?)null, "meta.versification", "versification-unknown", "Vulgate"),
            ("gen-paddan-aram", "verses.end", "verse-not-there", "Genesis 31:55"));
    }
}
