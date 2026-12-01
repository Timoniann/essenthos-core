using System.Text.Json.Nodes;
using Essenthos.Core.Configuration;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Loading.Encyclopedia;
using Essenthos.Core.Records;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Essenthos.Core.Tests.Records;

/// <summary>
/// The Wikipedia links of the records: written for the languages an item has an article in, left
/// exactly as they were by a second run, decided by the owner's answers over the matching, and never
/// lost to a load that could not read the Wikidata items.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class WikipediaLinkLoaderTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly string _resources = Path.Combine(Path.GetTempPath(), $"wikipedia-links-{Guid.NewGuid():n}");
    private readonly string _owner;
    private readonly string _review;

    public WikipediaLinkLoaderTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        Clear();
        _owner = _db.Database.GetDbConnection().Database;
        _review = Path.Combine(_resources, "Essenthos", "review", WikipediaReviewList.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(_review)!);
        Directory.CreateDirectory(Path.Combine(_resources, WikidataItems.Folder));
        File.WriteAllLines(Path.Combine(_resources, WikidataItems.Folder, WikidataItems.ItemsFile),
        [
            Item("Q1", "Habakkuk", "prophet", """{"enwiki":"Habakkuk","ukwiki":"Авакум","dewiki":"Habakuk"}"""),
            Item("Q2", "Zechariah", "King of Israel", """{"enwiki":"Zechariah of Israel"}"""),
            Item("Q3", "Zechariah", "prophet", """{"enwiki":"Zechariah (prophet)","eswiki":"Zacarías","ptwiki":"Zacarias (profeta)"}"""),
            Item("Q4", "Zechariah", "priest", "{}"),
        ]);
    }

    public void Dispose()
    {
        Clear();
        _db.Dispose();
        if (Directory.Exists(_resources))
        {
            Directory.Delete(_resources, recursive: true);
        }
    }

    private void Clear()
    {
        _db.Database.ExecuteSqlRaw("DELETE FROM entity");
    }

    private static string Item(string id, string label, string description, string sitelinks) =>
        new JsonObject
        {
            ["id"] = id,
            ["kind"] = "person",
            ["seeds"] = new JsonArray("class"),
            ["labels"] = new JsonObject { ["en"] = label },
            ["descriptions"] = new JsonObject { ["en"] = description },
            ["aliases"] = new JsonObject(),
            ["sitelinks"] = JsonNode.Parse(sitelinks),
            ["claims"] = new JsonObject(),
        }.ToJsonString();

    private Matching Loader(string? ownerDatabase = null) => new(this, new ReviewLists(ownerDatabase ?? _owner));

    /// <summary>
    /// The matching, then the links records-derive makes from the list it wrote (<see cref="RecordProducers.Wikipedia"/>),
    /// written into this database by record so a test can read them as a page does.
    /// </summary>
    private sealed class Matching(WikipediaLinkLoaderTests tests, ReviewLists lists)
    {
        public async Task<WikipediaOutcome> Load(string resources)
        {
            var outcome = await new WikipediaLinkLoader(tests._db, lists, NullLogger<WikipediaLinkLoader>.Instance).Load(resources);
            if (!outcome.Skipped)
            {
                await tests.Link(lists.For(resources, WikipediaReviewList.FileName, tests._owner));
            }

            return outcome;
        }
    }

    private async Task Link(string list)
    {
        var wikidata = WikidataItems.Read(_resources);
        var records = await _db.Entities.ToDictionaryAsync(e => e.Slug, e => e.Id, StringComparer.Ordinal);
        _db.ChangeTracker.Clear();
        await _db.EntityWikipedia.ExecuteDeleteAsync();
        foreach (var (slug, (qid, by)) in WikipediaReviewList.Links(list))
        {
            if (records.TryGetValue(slug, out var id) && wikidata.TryGet(qid, out var item) && item.HasArticle)
            {
                _db.EntityWikipedia.AddRange(WikipediaLinkLoader.Links(item, by, id));
            }
        }

        await _db.SaveChangesAsync();
    }

    private Entity Person(string slug, string name, string line = "")
    {
        var entity = new Entity
        {
            Kind = EntityKind.Person, Slug = slug, Name = name, Distinguisher = line,
        };
        _db.Entities.Add(entity);
        _db.SaveChanges();
        return entity;
    }

    private async Task<List<string>> Held() =>
        await _db.EntityWikipedia.AsNoTracking().OrderBy(w => w.Entity!.Slug).ThenBy(w => w.Language)
            .Select(w => $"{w.Entity!.Slug} {w.Language} {w.Title} {w.Qid} {w.MatchedBy}").ToListAsync();

    private JsonObject Review() => (JsonObject)JsonNode.Parse(File.ReadAllText(_review))!;

    private void Answer(string slug, string answer, string? note = null)
    {
        var root = File.Exists(_review) ? Review() : new JsonObject { ["entries"] = new JsonArray() };
        var entries = (JsonArray)root["entries"]!;
        var entry = entries.OfType<JsonObject>().FirstOrDefault(e => (string?)e["record"] == slug);
        if (entry is null)
        {
            entries.Add(entry = new JsonObject { ["record"] = slug, ["candidates"] = new JsonArray() });
        }

        entry["decision"] = new JsonObject { ["answer"] = answer, ["note"] = note, ["at"] = "2026-10-08T10:00:00.000Z" };
        File.WriteAllText(_review, root.ToJsonString());
    }

    [Fact]
    public async Task ARecordTiedToAnItemIsLinkedInEveryLanguageTheItemHasAnArticleIn()
    {
        Person("habakkuk", "Habakkuk");

        var outcome = await Loader().Load(_resources);

        (await Held()).Should().Equal(
            "habakkuk de Habakuk Q1 name",
            "habakkuk en Habakkuk Q1 name",
            "habakkuk uk Авакум Q1 name");
        outcome.Rows.Should().Be(3);
        outcome.Linked.Should().Equal(new Dictionary<string, int> { ["name"] = 1 });
    }

    [Fact]
    public async Task ANamesakeTheEvidenceCannotTellApartIsNotLinkedAndIsListedForTheOwner()
    {
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");

        var outcome = await Loader().Load(_resources);

        (await Held()).Should().BeEmpty();
        outcome.Ambiguous.Should().Be(1);
        outcome.Questions.Should().Be(1);
        var entry = ((JsonArray)Review()["entries"]!).OfType<JsonObject>().Single();
        ((string)entry["record"]!).Should().Be("zechariah");
        ((JsonArray)entry["candidates"]!).Select(c => (string)c!["qid"]!).Should().BeEquivalentTo("Q2", "Q3");
        ((int)entry["others"]!).Should().Be(1, "the third namesake has no article to offer");
        ((JsonArray)entry["references"]!).Select(r => (string)r!).Should().Equal("2KI 14:29");
    }

    private void ZechariahTiedByAVerse() =>
        File.WriteAllLines(Path.Combine(_resources, WikidataItems.Folder, WikidataItems.ItemsFile),
        [
            Item("Q5", "Zechariah", "male human biblical figure in 2 Kings 14:29, King of Israel", """{"enwiki":"Zechariah of Israel"}"""),
            Item("Q3", "Zechariah", "prophet", """{"enwiki":"Zechariah (prophet)","eswiki":"Zacarías","ptwiki":"Zacarias (profeta)"}"""),
        ]);

    [Fact]
    public async Task ARecordTheMatchingTiedOnItsOwnIsListedWithTheTieAndTheOtherItemsItMightBe()
    {
        ZechariahTiedByAVerse();
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");

        var outcome = await Loader().Load(_resources);

        (await Held()).Should().Equal("zechariah en Zechariah of Israel Q5 verse");
        outcome.Questions.Should().Be(0, "nothing is left undecided");
        outcome.Ties.Should().Be(1);
        var entry = ((JsonArray)Review()["entries"]!).OfType<JsonObject>().Single();
        ((string)entry["tied"]!["qid"]!).Should().Be("Q5");
        ((string)entry["tied"]!["by"]!).Should().Be("verse");
        ((JsonArray)entry["candidates"]!).Select(c => (string)c!["qid"]!).Should().Equal("Q5", "Q3");
    }

    [Fact]
    public async Task ATieTheOwnerSetsToAnotherItemIsLinkedByHisWordAndHisListKeepsBothTheTieAndTheAnswer()
    {
        ZechariahTiedByAVerse();
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");
        await Loader().Load(_resources);
        Answer("zechariah", "Q3", "owner in chat: the prophet");

        await Loader().Load(_resources);
        var again = await Loader().Load(_resources);

        (await Held()).Should().Equal("zechariah en Zechariah (prophet) Q3 owner", "zechariah es Zacarías Q3 owner", "zechariah pt Zacarias (profeta) Q3 owner");
        var entry = ((JsonArray)Review()["entries"]!).OfType<JsonObject>().Single();
        ((string)entry["decision"]!["answer"]!).Should().Be("Q3");
        ((string)entry["tied"]!["qid"]!).Should().Be("Q5");
        ((JsonArray)entry["candidates"]!).Select(c => (string)c!["qid"]!).Should().Contain("Q3");
    }

    [Fact]
    public async Task ATieTheOwnerTakesBackWithNoneLeavesTheRecordUnlinkedOnEveryLoad()
    {
        ZechariahTiedByAVerse();
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");
        await Loader().Load(_resources);
        Answer("zechariah", WikipediaReviewList.None, "owner in chat: not him");

        await Loader().Load(_resources);
        await Loader().Load(_resources);

        (await Held()).Should().BeEmpty();
    }

    [Fact]
    public async Task ATieTheListHoldsStaysWhenANewRecordOfTheSameNameWouldMakeTheMatchingDoubtIt()
    {
        Person("habakkuk", "Habakkuk");
        await Loader().Load(_resources);
        Person("habakkuk-2", "Habakkuk", "another man of the name");

        var outcome = await Loader().Load(_resources);
        var again = await Loader().Load(_resources);

        (await Held()).Should().Equal(
            "habakkuk de Habakuk Q1 name",
            "habakkuk en Habakkuk Q1 name",
            "habakkuk uk Авакум Q1 name");
        outcome.Held.Should().Be(1);
        again.Held.Should().Be(1, "the held tie is on the list again, so every later load holds it too");
        var entries = Review()["entries"]!.AsArray().OfType<JsonObject>().ToList();
        entries.Select(e => (string)e["record"]!).Should().Equal(["habakkuk"], "the item is taken, so the newcomer has nothing to be offered");
        ((string)entries[0]["tied"]!["qid"]!).Should().Be("Q1");
    }

    [Fact]
    public async Task AFoldedRecordsTiePassesToTheRecordItWentIntoUnderAnotherName()
    {
        ZechariahTiedByAVerse();
        var zechariah = Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");
        await Loader().Load(_resources);
        _db.Entities.Remove(zechariah);
        await _db.SaveChangesAsync();
        var zachariah = Person("zachariah", "Zachariah");
        _db.MergedRecords.Add(new MergedRecord
        {
            Slug = "zechariah", EntityId = zachariah.Id, Name = "Zechariah", Reason = "one king", Source = "test",
        });
        await _db.SaveChangesAsync();

        var outcome = await Loader().Load(_resources);

        (await Held()).Should().Equal("zachariah en Zechariah of Israel Q5 verse");
        outcome.Held.Should().Be(1);
        Review()["entries"]!.AsArray().OfType<JsonObject>().Select(e => (string)e["record"]!).Should().Equal("zachariah");
    }

    [Fact]
    public async Task AHeldTieIsLetGoOnlyWhenTheOwnerAnswersOrTheItemIsGone()
    {
        Person("habakkuk", "Habakkuk");
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");
        File.WriteAllLines(Path.Combine(_resources, WikidataItems.Folder, WikidataItems.ItemsFile),
        [
            Item("Q1", "Habakkuk", "prophet", """{"enwiki":"Habakkuk"}"""),
            Item("Q5", "Zechariah", "male human biblical figure in 2 Kings 14:29, King of Israel", """{"enwiki":"Zechariah of Israel"}"""),
            Item("Q3", "Zechariah", "prophet", """{"enwiki":"Zechariah (prophet)","eswiki":"Zacarías"}"""),
        ]);
        await Loader().Load(_resources);
        (await Held()).Should().Equal("habakkuk en Habakkuk Q1 name", "zechariah en Zechariah of Israel Q5 verse");
        File.WriteAllLines(Path.Combine(_resources, WikidataItems.Folder, WikidataItems.ItemsFile),
        [
            Item("Q1", "Habakkuk", "prophet", """{"enwiki":"Habakkuk"}"""),
            Item("Q6", "Habakkuk", "another man", "{}"),
            Item("Q3", "Zechariah", "prophet", """{"enwiki":"Zechariah (prophet)","eswiki":"Zacarías"}"""),
            Item("Q4", "Zechariah", "priest", "{}"),
        ]);
        await Loader().Load(_resources);
        (await Held()).Should().Equal("habakkuk en Habakkuk Q1 name");

        Answer("habakkuk", WikipediaReviewList.None, "owner in chat: not him");
        var outcome = await Loader().Load(_resources);

        (await Held()).Should().BeEmpty("the owner took the held tie back, and Wikidata no longer holds the king's item");
        outcome.Held.Should().Be(0);
    }

    [Fact]
    public async Task TheOwnersChoiceLinksTheRecordToTheItemHeChose()
    {
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");
        await Loader().Load(_resources);
        Answer("zechariah", "Q2", "owner in chat: the king");

        var outcome = await Loader().Load(_resources);

        (await Held()).Should().Equal("zechariah en Zechariah of Israel Q2 owner");
        outcome.Decided.Should().Be(1);
        (await _db.EntityWikipedia.SingleAsync()).Confidence.Should().Be(1);
        Review()["entries"]!.AsArray().OfType<JsonObject>().Single()["decision"]!["answer"]!.GetValue<string>()
            .Should().Be("Q2", "the load keeps his answer in the list");
    }

    [Fact]
    public async Task NoneAsTheAnswerLeavesTheRecordWithoutALinkEvenWhereTheMatchingWouldHaveGivenOne()
    {
        Person("habakkuk", "Habakkuk");
        await Loader().Load(_resources);
        (await Held()).Should().NotBeEmpty();
        Answer("habakkuk", WikipediaReviewList.None);

        var outcome = await Loader().Load(_resources);

        (await Held()).Should().BeEmpty();
        outcome.Decided.Should().Be(1);
    }

    [Fact]
    public async Task ATakenBackAnswerReturnsTheRecordToTheMatching()
    {
        Person("habakkuk", "Habakkuk");
        Answer("habakkuk", WikipediaReviewList.None);
        await Loader().Load(_resources);
        (await Held()).Should().BeEmpty();

        var root = Review();
        root["entries"]!.AsArray().OfType<JsonObject>().Single().Remove("decision");
        File.WriteAllText(_review, root.ToJsonString());
        await Loader().Load(_resources);

        (await Held()).Should().HaveCount(3);
    }

    [Fact]
    public async Task AnItemTheOwnerChoseThatWikidataNoLongerHoldsLeavesTheRecordUnlinked()
    {
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");
        Answer("zechariah", "Q999");

        var outcome = await Loader().Load(_resources);

        (await Held()).Should().BeEmpty();
        outcome.Decided.Should().Be(1);
    }

    [Fact]
    public async Task ALoadThatCannotReadWikidataLeavesTheLinksAsTheyWere()
    {
        Person("habakkuk", "Habakkuk");
        await Loader().Load(_resources);
        File.Delete(Path.Combine(_resources, WikidataItems.Folder, WikidataItems.ItemsFile));

        var outcome = await Loader().Load(_resources);

        outcome.Skipped.Should().BeTrue();
        (await Held()).Should().HaveCount(3);
    }

    [Fact]
    public async Task ARecordTheCorpusNoLongerHoldsLosesItsLinks()
    {
        var habakkuk = Person("habakkuk", "Habakkuk");
        await Loader().Load(_resources);

        _db.Entities.Remove(habakkuk);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        (await _db.EntityWikipedia.CountAsync()).Should().Be(0, "a link belongs to its record");
    }

    [Fact]
    public async Task ALoadIntoAnotherDatabaseReadsTheOwnersAnswersAndLeavesHisListAsItWas()
    {
        Person("zechariah", "Zechariah", "son of Jeroboam (2KI 14:29)");
        Answer("zechariah", "Q3");
        var his = File.ReadAllText(_review);
        var elsewhere = new ReviewLists("essenthos_owner")
            .For(_resources, WikipediaReviewList.FileName, _db.Database.GetDbConnection().Database);

        try
        {
            var outcome = await Loader("essenthos_owner").Load(_resources);

            outcome.Decided.Should().Be(1);
            (await Held()).Should().Equal("zechariah en Zechariah (prophet) Q3 owner", "zechariah es Zacarías Q3 owner", "zechariah pt Zacarias (profeta) Q3 owner");
            File.ReadAllText(_review).Should().Be(his);
            File.Exists(elsewhere).Should().BeTrue();
            elsewhere.Should().NotStartWith(_resources);
        }
        finally
        {
            File.Delete(elsewhere);
        }
    }
}
