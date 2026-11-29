using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Endpoints.River;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace Essenthos.Core.Tests.Records;

/// <summary>
/// Where a chapter stands in the story: the years a self-dating verse comes to in each reckoning, worked out from the
/// ruler's reign or the event it counts from, and a chapter placed by its own verses before its events, and by
/// nothing else.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class ChapterTimeTests : IDisposable
{
    private const int Exodus = 2;
    private const int Joshua = 6;
    private const int TwoKings = 12;
    private const int Ezekiel = 26;

    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;
    private readonly Chronology _ussher;
    private readonly Chronology _bibleData;

    public ChapterTimeTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();
        _ussher = new Chronology { Slug = "ussher", Name = "Ussher", LastYearBeforeTheCommonEra = 4003, IsDefault = true, Position = 1 };
        _bibleData = new Chronology { Slug = "bibledata", Name = "BibleData", LastYearBeforeTheCommonEra = 3961, Position = 2 };
        _db.Chronologies.AddRange(_ussher, _bibleData);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
    }

    [Theory]
    [InlineData(VerseDateCounts.Reign, 14, 3278, 3291)]
    [InlineData(VerseDateCounts.Accession, 19, 3397, 3416)]
    [InlineData(VerseDateCounts.Death, null, 3278, 3306)]
    public void AReignsYearIsCountedFromItsFirstYear(string counted, int? year, int first, int expected) =>
        ChapterTimeEndpoints.YearIn(counted, year, [first, 3306], null).Should().Equal(expected, expected);

    [Fact]
    public void InTheKingsDaysIsHisWholeReign() =>
        ChapterTimeEndpoints.YearIn(VerseDateCounts.Days, null, [3278, 3306], null).Should().Equal(3278, 3306);

    [Theory]
    [InlineData(VerseDateCounts.Captivity, 5, 3409)]
    [InlineData(VerseDateCounts.Event, 480, 3884)]
    [InlineData(VerseDateCounts.After, 14, 3419)]
    public void AnEventsYearIsCountedFromTheEvent(string counted, int year, int expected) =>
        ChapterTimeEndpoints.YearIn(counted, year, null, 3405).Should().Equal(expected, expected);

    [Fact]
    public void WhatTheReckoningDoesNotDateLeavesTheVerseUndated()
    {
        ChapterTimeEndpoints.YearIn(VerseDateCounts.Reign, 3, null, null).Should().BeNull();
        ChapterTimeEndpoints.YearIn(VerseDateCounts.Event, 3, null, null).Should().BeNull();
    }

    /// <summary>
    /// 2 Kings 18: the text states four years in two reigns (18:1, 18:9, 18:10, 18:13), and the chapter spans them in
    /// each reckoning by that reckoning's reigns. Its events (a birth told by an age, a reign's end told by its length)
    /// do not move it.
    /// </summary>
    [Fact]
    public async Task AChapterThatDatesItselfIsPlacedByItsOwnVerses()
    {
        var hezekiah = Ruler("hezekiah", ussher: (3278, 3306), bibleData: (3237, 3265));
        var hoshea = Ruler("hoshea", ussher: (3274, 3283), bibleData: (3231, 3239));
        Stated(TwoKings, 18, 1, hoshea, 3, VerseDateCounts.Reign);
        Stated(TwoKings, 18, 13, hezekiah, 14, VerseDateCounts.Reign);
        Event("birthhezekiah1", TwoKings, 18, 2, ussher: 3253);

        var response = await ChapterTimeEndpoints.Chapters(_db, "uk", default);

        var chapter = response.Chapters.Single(c => c.Book == "2-kings" && c.Chapter == 18);
        chapter.From.Should().Be(ChapterTimeEndpoints.FromTheText);
        chapter.Years["ussher"].Should().Equal(3276, 3291);
        chapter.Years["bibledata"].Should().Equal(3233, 3250);
    }

    /// <summary>A chapter with no verse that dates it is placed by its events; one with neither is not served at all.</summary>
    [Fact]
    public async Task AChapterWithoutADatingVerseIsPlacedByItsEventsOrNotAtAll()
    {
        Event("a", TwoKings, 20, 1, ussher: 3291);
        Event("b", TwoKings, 20, 12, ussher: 3292);
        Event("c", TwoKings, 20, 21, ussher: 3306);

        var response = await ChapterTimeEndpoints.Chapters(_db, null, default);

        var chapter = response.Chapters.Single(c => c.Book == "2-kings" && c.Chapter == 20);
        chapter.From.Should().Be(ChapterTimeEndpoints.FromItsEvents);
        chapter.Years["ussher"].Should().Equal(3291, 3306);
        chapter.At["ussher"].Should().Be(3292);
        response.Chapters.Should().NotContain(c => c.Book == "2-kings" && c.Chapter == 19);
    }

    /// <summary>
    /// A book as it tells it: Ezekiel's years counted from Jehoiachin's captivity, the ruler named in the reader's
    /// language, and a verse whose year opens a span the verse names kept apart from the dates.
    /// </summary>
    [Fact]
    public async Task ABookListsItsSelfDatingVersesWithTheirYearsInEachReckoning()
    {
        var jehoiachin = Ruler("jehoiachin", ussher: (3405, 3405), bibleData: (3364, 3365));
        var exile = Event("beginjehoiachin1exile", TwoKings, 24, 12, ussher: 3405);
        Stated(Ezekiel, 1, 2, jehoiachin, 5, VerseDateCounts.Captivity, exile);
        Stated(Ezekiel, 40, 1, jehoiachin, 25, VerseDateCounts.Captivity, exile);

        var book = await ChapterTimeEndpoints.Book(_db, Ezekiel, null, null, default);

        book.Book.Should().Be("ezekiel");
        book.Stated.Select(s => (s.Chapter, s.Verse, s.Years["ussher"][0])).Should().Equal((1, 2, 3409), (40, 1, 3429));
        book.Stated.Should().OnlyContain(s => s.Ruler!.Slug == "jehoiachin" && !s.Years.ContainsKey("bibledata"));
    }

    /// <summary>
    /// The chapters are counted against the River's fourteen eras, named in the reader's language, and the event an
    /// era's start stands on opens that era where its book tells it (the Exodus, Exodus 12:41, opens the wilderness).
    /// </summary>
    [Fact]
    public async Task TheErasAreTheRiversAndAnEraOpensAtTheEventItStandsOn()
    {
        Event("theexodus", Exodus, 12, 41, ussher: 2513);
        Event("israelenteredtheland", Joshua, 4, 19, ussher: 2553);

        var times = await ChapterTimeEndpoints.Chapters(_db, "ukr", default);
        var book = await ChapterTimeEndpoints.Book(_db, Exodus, "ukr", null, default);

        times.Eras.Select(e => e.Slug).Should().Equal(RiverFile.Read().Eras.Select(e => e.Id));
        times.Eras.Single(e => e.Slug == "divided").LocalName.Should().Be("Два царства");
        times.Eras.Single(e => e.Slug == "divided").Name.Should().Be("Two Kingdoms");
        times.Eras.Single(e => e.Slug == "wilderness").Years["ussher"][0].Should().Be(2513);
        book.Events.Single(e => e.Slug == "theexodus").Opens.Should().Be("wilderness");
    }

    /// <summary>
    /// The New Testament is placed by the River's dates: a chapter that narrates one (Acts 13, the first journey) takes
    /// its years in every reckoning with what they rest on; one that narrates none (Acts 22) gets no year, and stands
    /// in its era by its book.
    /// </summary>
    [Fact]
    public async Task ANewTestamentChapterTakesTheRiversDateOrOnlyItsBooksEra()
    {
        var times = await ChapterTimeEndpoints.Chapters(_db, "ukr", default);

        var journey = times.Chapters.Single(c => c.Book == "acts" && c.Chapter == 13);
        journey.From.Should().Be(ChapterTimeEndpoints.FromTheRiver);
        journey.Years.Keys.Should().BeEquivalentTo("ussher", "bibledata");
        journey.Rests!.Select(r => r.Name).Should().Equal("Перша подорож Павла");
        journey.Rests![0].Work["bibledata"].Should().Contain("Riesner 1998");
        times.Chapters.Should().NotContain(c => c.Book == "acts" && c.Chapter == 22);
        times.Eras.Single(e => e.Slug == "apostles").Books.Should().Contain("acts").And.Contain("revelation");
        times.Eras.Single(e => e.Slug == "christ").Books.Should().Equal("matthew", "mark", "luke", "john");
    }

    private Entity Ruler(string slug, (int First, int Last) ussher, (int First, int Last) bibleData)
    {
        var ruler = new Entity { Kind = EntityKind.Person, Slug = slug, Name = slug };
        _db.Entities.Add(ruler);
        var opens = Event($"begin{slug}", null, null, null, ussher.First, bibleData.First);
        var closes = Event($"end{slug}", null, null, null, ussher.Last, bibleData.Last);
        var period = new Period
        {
            Slug = $"period-{slug}", Name = slug, Kind = "reign", Level = 2, StartEventId = opens.Id, EndEventId = closes.Id, Source = "test",
        };
        _db.Periods.Add(period);
        _db.SaveChanges();
        _db.RulerReigns.Add(new RulerReign { EntityId = ruler.Id, Realm = "judah", PeriodId = period.Id, Source = "test" });
        _db.SaveChanges();
        return ruler;
    }

    private Event Event(string slug, int? book, int? chapter, int? verse, int ussher, int? bibleData = null)
    {
        var happened = new Event
        {
            Slug = slug, Name = slug, Source = "test", YearFromCreation = ussher,
            CanonicalBook = book, CanonicalChapter = chapter, CanonicalVerse = verse,
        };
        _db.Events.Add(happened);
        _db.SaveChanges();
        _db.EventDates.Add(new EventDate { EventId = happened.Id, ChronologyId = _ussher.Id, Year = ussher });
        if (bibleData is { } other)
        {
            _db.EventDates.Add(new EventDate { EventId = happened.Id, ChronologyId = _bibleData.Id, Year = other });
        }

        _db.SaveChanges();
        return happened;
    }

    private void Stated(int book, int chapter, int verse, Entity ruler, int year, string counted, Event? from = null)
    {
        _db.VerseDates.Add(new VerseDate
        {
            CanonicalBook = book, CanonicalChapter = chapter, CanonicalVerse = verse, RulerEntityId = ruler.Id, Year = year,
            CountedFrom = counted, EventId = from?.Id, Stands = VerseDateStands.Date, Source = "test",
        });
        _db.SaveChanges();
    }
}
