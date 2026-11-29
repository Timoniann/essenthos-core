using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Descriptions;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Loading;
using Essenthos.Core.Loading.Encyclopedia;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Essenthos.Core.Tests.Reader;

/// <summary>
/// What a chapter speaks of: who and where it names in any of its texts, what happened in it, and
/// which periods it falls in.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class ContextEndpointTests : IDisposable
{
    private const int Genesis = 1;

    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;
    private readonly Text _hebrew;
    private readonly Text _english;

    public ContextEndpointTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();

        _hebrew = Corpus.Add(_db, BhsaTextSource.Slug, TextKind.CriticalEdition, "hbo",
            (10, 1, ["אלה", "תולדת", "בני", "נח"]),
            (10, 2, ["בני", "יפת", "גמר"]),
            (10, 3, ["ובני", "גמר"]),
            (11, 1, ["ויהי"]));
        _english = Corpus.Add(_db, "test-english", TextKind.Translation, "eng",
            (10, 1, ["These", "are", "the", "sons", "of", "Noah"]),
            (10, 2, ["The", "sons", "of", "Japheth"]),
            (10, 3, ["And", "the", "sons", "of", "him"]),
            (11, 1, ["And"]));
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
    }

    /// <summary>
    /// The English says <em>him</em> in verse 3 and the Hebrew says Gomer, so Gomer is named in
    /// verse 3 all the same; and the record's own verse list adds a verse no word was resolved in.
    /// </summary>
    [Fact]
    public async Task ARecordIsNamedWhereverAnyTextOrItsOwnListNamesIt()
    {
        var noah = Record("noah", EntityKind.Person);
        var gomer = Record("gomer", EntityKind.Person);
        await _db.SaveChangesAsync();
        Names(_db.WordAt(_english, 10, 1, 6), noah);
        Names(_db.WordAt(_hebrew, 10, 1, 4), noah);
        Names(_db.WordAt(_hebrew, 10, 2, 3), gomer);
        Names(_db.WordAt(_hebrew, 10, 3, 2), gomer);
        NamedAt(gomer, 10, 1);
        await _db.SaveChangesAsync();

        await ReadOffTheWords();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Entities.Select(e => (e.Slug, string.Join(',', e.Verses))).Should().Equal(
            ("gomer", "1,2,3"),
            ("noah", "1"));
    }

    /// <summary>
    /// A being says what sort it is, so the panel shows the gods and the creatures apart; a person says none.
    /// </summary>
    [Fact]
    public async Task ABeingSaysWhetherItIsAGodOrACreature()
    {
        var noah = Record("noah", EntityKind.Person);
        var dagon = Record("dagon", EntityKind.Being);
        dagon.Subtype = "god";
        var leviathan = Record("leviathan", EntityKind.Being);
        leviathan.Subtype = "creature";
        await _db.SaveChangesAsync();
        NamedAt(noah, 10, 1);
        NamedAt(dagon, 10, 2);
        NamedAt(leviathan, 10, 3);
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Entities.Select(e => (e.Slug, e.Subtype)).Should().BeEquivalentTo(
            [("noah", (string?)null), ("dagon", "god"), ("leviathan", "creature")]);
    }

    /// <summary>
    /// A person's or a being's row carries the picture its page leads with, small, and nothing else's
    /// does; with the site's own portraits switched off, only a credited public picture is left.
    /// </summary>
    [Fact]
    public async Task APersonOrABeingCarriesThePictureItsPageLeadsWith()
    {
        var noah = Record("noah", EntityKind.Person);
        var gomer = Record("gomer", EntityKind.Person);
        var ararat = Record("ararat", EntityKind.Place);
        var tannin = Record("tannin", EntityKind.Being);
        tannin.Subtype = "creature";
        await _db.SaveChangesAsync();
        Names(_db.WordAt(_english, 10, 1, 6), noah);
        Names(_db.WordAt(_hebrew, 10, 2, 3), gomer);
        NamedAt(ararat, 10, 1);
        NamedAt(tannin, 10, 3);
        _db.EntityImages.AddRange(
            new EntityImage
            {
                EntityId = tannin.Id, Kind = "generated", Role = "primary", File = "generated/tannin.webp",
                Digest = "cccccccccccc", Width = 512, Height = 768, Credit = "Essenthos", Licence = "Ours", Source = "Essenthos",
            },
            new EntityImage
            {
                EntityId = noah.Id, Kind = "generated", Role = "primary", File = "generated/noah.webp",
                Digest = "0123456789ab", Width = 512, Height = 768, Credit = "Essenthos", Licence = "Ours", Source = "Essenthos",
            },
            new EntityImage
            {
                EntityId = gomer.Id, Kind = "public", Role = "primary", File = "commons/Gomer.jpg",
                Digest = "ba9876543210", Width = 300, Height = 400, Credit = "James Tissot",
                Licence = "Public domain", Source = "Wikimedia Commons",
            },
            new EntityImage
            {
                EntityId = ararat.Id, Kind = "public", Role = "primary", File = "commons/Ararat.jpg",
                Digest = "aaaaaaaaaaaa", Width = 800, Height = 600, Credit = "Somebody",
                Licence = "CC BY 4.0", Source = "Wikimedia Commons",
            });
        await _db.SaveChangesAsync();

        await ReadOffTheWords();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Entities.Single(e => e.Slug == "noah").Thumbnail!.Url
            .Should().Be("/v1/images/generated/noah.webp?v=0123456789ab");
        context.Entities.Single(e => e.Slug == "gomer").Thumbnail!.Kind.Should().Be("public");
        context.Entities.Single(e => e.Slug == "ararat").Thumbnail.Should().BeNull();
        context.Entities.Single(e => e.Slug == "tannin").Thumbnail!.Url
            .Should().Be("/v1/images/generated/tannin.webp?v=cccccccccccc");

        var withoutOurs = await ContextEndpoints.Context(
            _db, Genesis, 10, null, await ContextWeights.Count(_db, default), default, generated: false);

        withoutOurs.Entities.Single(e => e.Slug == "noah").Thumbnail.Should().BeNull();
        withoutOurs.Entities.Single(e => e.Slug == "tannin").Thumbnail.Should().BeNull();
        withoutOurs.Entities.Single(e => e.Slug == "gomer").Thumbnail.Should().NotBeNull();
    }

    /// <summary>
    /// Two readings of equal standing that name two different men are the corpus saying it does
    /// not know, and the panel does not pick one of them any more than the reader does.
    /// </summary>
    [Fact]
    public async Task AWordTwoEqualReadingsDisagreeOnNamesNobody()
    {
        var japheth = Record("japheth", EntityKind.Person);
        var other = Record("japheth-2", EntityKind.Person);
        await _db.SaveChangesAsync();
        var word = _db.WordAt(_hebrew, 10, 2, 2);
        Names(word, japheth, LinkMethod.ModelReading, 0.8);
        Names(word, other, LinkMethod.ModelReading, 0.8);
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Entities.Should().BeEmpty();
    }

    [Fact]
    public async Task AReferenceTheSourceCannotResolveIsLeftOut()
    {
        var lord = Record("yhvh", EntityKind.Person);
        await _db.SaveChangesAsync();
        NamedAt(lord, 10, 1, disputed: true);
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Entities.Should().BeEmpty();
    }

    [Fact]
    public async Task APlaceCarriesWhereItIsAndAnotherChapterIsNotAsked()
    {
        var shinar = Record("shinar", EntityKind.Place);
        await _db.SaveChangesAsync();
        _db.PlaceLocations.Add(new PlaceLocation
        {
            EntityId = shinar.Id,
            Longitude = 44.4,
            Latitude = 32.5,
            Kind = "point",
            Score = 500,
            ModernId = "test",
            CoordinatesSource = "test",
            Source = "test",
        });
        NamedAt(shinar, 10, 3);
        NamedAt(Record("babel", EntityKind.Place), 11, 1);
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        var place = context.Entities.Should().ContainSingle().Subject;
        place.Kind.Should().Be("place");
        place.Location!.Lon.Should().Be(44.4);
        place.Location.Confidence.Should().Be(0.5);
    }

    /// <summary>
    /// The event that ends one reign begins the next, and the chapter it is set in belongs to the
    /// period it opens; a one-year period holds only its own year.
    /// </summary>
    [Fact]
    public async Task AChapterFallsInThePeriodsItsEventsOpenOrFallInside()
    {
        var begins = Event("reign-begins", 10, 2, 3031);
        Event("first-verse", 10, 1, 3040);
        await _db.SaveChangesAsync();
        Period("united", 0, 2939, 3031);
        Period("divided", 0, 3031, 3376);
        Period("jeroboam", 1, 3031, 3052, opens: begins);
        Period("shamgar", 1, 2749, 2749);
        Period("solomon-lifetime", 2, 2971, 3031, kind: "life");
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Events.Select(e => e.Slug).Should().Equal("first-verse", "reign-begins");
        context.Periods.Select(p => p.Slug).Should().Equal("divided", "jeroboam");
        context.PeriodsFrom.Should().Be(ChapterPeriods.FromItsEvents);
    }

    /// <summary>
    /// A chapter with no event of its own is placed by its dated neighbours in the book, and only in
    /// a period that holds both of them.
    /// </summary>
    [Fact]
    public async Task AChapterWithoutEventsIsPlacedBetweenItsNeighbours()
    {
        Event("before", 9, 1, 2515);
        Event("after", 11, 1, 2516);
        await _db.SaveChangesAsync();
        Period("wilderness", 0, 2515, 2555);
        Period("egypt", 0, 2300, 2515);
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Events.Should().BeEmpty();
        context.Periods.Select(p => p.Slug).Should().Equal("wilderness");
        context.PeriodsFrom.Should().Be(ChapterPeriods.FromTheEventsAround);
    }

    [Fact]
    public async Task OneNeighbourAlonePlacesNothing()
    {
        Event("before", 9, 1, 2515);
        await _db.SaveChangesAsync();
        Period("wilderness", 0, 2300, 2555);
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Periods.Should().BeEmpty();
        context.PeriodsFrom.Should().BeNull();
    }

    /// <summary>
    /// The meaning shown is the headword's; a title's meaning is not the name's, and a record whose
    /// proper names are several and none of them its headword says nothing.
    /// </summary>
    [Fact]
    public async Task ANameMeansWhatItsHeadwordMeans()
    {
        var jacob = Record("jacob", EntityKind.Person);
        var shinar = Record("shinar", EntityKind.Place);
        var many = Record("many-names", EntityKind.Person);
        await _db.SaveChangesAsync();
        Name(jacob, "Israel", "he struggles with God");
        Name(jacob, "Jacob", "follower");
        Name(jacob, "Jacob My servant", "Jacob my servant", kind: "title");
        Name(shinar, "Sennaar", "country of two rivers");
        Name(many, "First", "one");
        Name(many, "Second", "two");
        foreach (var named in new[] { jacob, shinar, many })
        {
            NamedAt(named, 10, 1);
        }

        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Entities.ToDictionary(e => e.Slug, e => e.Meaning).Should().BeEquivalentTo(
            new Dictionary<string, string?>
            {
                ["jacob"] = "follower",
                ["shinar"] = "country of two rivers",
                ["many-names"] = null,
            });
    }

    /// <summary>
    /// A row carries our own line in the reader's language where it was rendered from the English the
    /// record still holds, as the record's page does; a changed English line has no rendering, and an
    /// English reader is given none.
    /// </summary>
    [Fact]
    public async Task ARowCarriesOurLineInTheReadersLanguage()
    {
        var spirit = Record("holy-spirit", EntityKind.Person);
        var altered = Record("altered", EntityKind.Person);
        spirit.Distinguisher = "whom the text calls the Holy Spirit (MAT 28:19; 1CO 3:16)";
        altered.Distinguisher = "a line changed since it was rendered";
        await _db.SaveChangesAsync();
        Rendered(spirit, spirit.Distinguisher, "той, кого текст називає Святим Духом (MAT 28:19; 1CO 3:16)");
        Rendered(altered, "the line as it was", "рядок, яким він був");
        NamedAt(spirit, 10, 1);
        NamedAt(altered, 10, 1);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var ukrainian = await ContextEndpoints.Context(_db, Genesis, 10, "ukr", default);
        var english = await ContextEndpoints.Context(_db, Genesis, 10, "eng", default);

        ukrainian.Entities.ToDictionary(e => e.Slug, e => e.LocalDistinguisher).Should().BeEquivalentTo(
            new Dictionary<string, string?>
            {
                ["holy-spirit"] = "той, кого текст називає Святим Духом (MAT 28:19; 1CO 3:16)",
                ["altered"] = null,
            });
        english.Entities.Should().OnlyContain(e => e.LocalDistinguisher == null);

        var overTheSynodal = await ContextEndpoints.Context(
            _db, Genesis, 10, "rus", await ContextWeights.Count(_db, default), default, prose: "ukr");
        overTheSynodal.Entities.Single(e => e.Slug == "holy-spirit").LocalDistinguisher
            .Should().Be("той, кого текст називає Святим Духом (MAT 28:19; 1CO 3:16)");
    }

    /// <summary>
    /// A record's English line is our own where it has been rendered from the English it still holds:
    /// the reader's card on an English page shows it then, and a dataset's line, never rendered as ours, and a
    /// line changed since its rendering are not counted ours (PRB-1708).
    /// </summary>
    [Fact]
    public async Task OnlyARenderedLineIsOurOwn()
    {
        var ours = Record("darius-the-persian", EntityKind.Person);
        var dataset = Record("from-a-dataset", EntityKind.Person);
        var altered = Record("altered-since", EntityKind.Person);
        ours.Distinguisher = "king of Persia to whose reign the priests were recorded (NEH 12:22)";
        dataset.Distinguisher = "son of Jesse (RUT 4:17), King of Israel (2SA 5:3)";
        altered.Distinguisher = "a line changed since it was rendered";
        await _db.SaveChangesAsync();
        Rendered(ours, ours.Distinguisher, "цар Персії, до царювання якого записано священиків (NEH 12:22)");
        Rendered(altered, "the line as it was", "рядок, яким він був");
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        (await EntityDistinguishers.IsOwn(_db, ours.Id, default)).Should().BeTrue();
        (await EntityDistinguishers.IsOwn(_db, dataset.Id, default)).Should().BeFalse();
        (await EntityDistinguishers.IsOwn(_db, altered.Id, default)).Should().BeFalse();
    }

    /// <summary>
    /// A dataset's line, rendered as a text the dataset gave, is given in the reader's language where the
    /// record has no rendering of its own, and stays the dataset's: it is not counted ours, and a
    /// rendering of the line as it was before a change is not given.
    /// </summary>
    [Fact]
    public async Task ADatasetsLineIsGivenInTheReadersLanguageAndStaysTheDatasets()
    {
        var john = Record("john", EntityKind.Person);
        var ours = Record("ours", EntityKind.Person);
        var changed = Record("changed", EntityKind.Person);
        john.Distinguisher = "the baptist (MAT 3:1)";
        ours.Distinguisher = "a line of our own (GEN 10:1)";
        changed.Distinguisher = "a dataset's line changed since (GEN 10:2)";
        await _db.SaveChangesAsync();
        Rendered(ours, ours.Distinguisher, "наш власний рядок (GEN 10:1)");
        Translated(john.Distinguisher, "Хреститель (MAT 3:1)");
        Translated(ours.Distinguisher, "той самий рядок, перекладений як текст (GEN 10:1)");
        Translated("a dataset's line as it was (GEN 10:2)", "рядок, яким він був (GEN 10:2)");
        NamedAt(john, 10, 1);
        NamedAt(ours, 10, 1);
        NamedAt(changed, 10, 1);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var expected = new Dictionary<string, string>
        {
            ["john"] = "Хреститель (MAT 3:1)",
            ["ours"] = "наш власний рядок (GEN 10:1)",
        };
        (await EntityDistinguishers.Of(_db, [john.Id, ours.Id, changed.Id], "ukr", default)).Should().BeEquivalentTo(
            new Dictionary<int, string> { [john.Id] = expected["john"], [ours.Id] = expected["ours"] });
        (await EntityDistinguishers.OfSlugs(_db, ["john", "ours", "changed"], "ukr", default)).Should().BeEquivalentTo(expected);
        (await EntityDistinguishers.Own(_db, [john.Id, ours.Id], "ukr", default)).Keys.Should().Equal(ours.Id);
        (await EntityDistinguishers.Of(_db, [john.Id], "eng", default)).Should().BeEmpty();
        (await EntityDistinguishers.IsOwn(_db, john.Id, default)).Should().BeFalse();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, "ukr", default);
        context.Entities.Where(e => e.LocalDistinguisher != null).ToDictionary(e => e.Slug, e => e.LocalDistinguisher)
            .Should().BeEquivalentTo(expected);
    }

    /// <summary>
    /// A unit is counted once a verse, whichever texts carry its number, and a number that is not
    /// only a unit is not counted at all.
    /// </summary>
    [Fact]
    public async Task TheChaptersUnitsAreItsWordsNumbers()
    {
        _db.WordAt(_hebrew, 10, 2, 1).StrongNumber = "H520";
        _db.WordAt(_english, 10, 2, 2).StrongNumber = "H520";
        _db.WordAt(_hebrew, 10, 1, 1).StrongNumber = "H8255";
        _db.WordAt(_hebrew, 10, 3, 1).StrongNumber = "H520";
        _db.WordAt(_hebrew, 10, 3, 2).StrongNumber = "H3603";
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Measures.Select(m => (m.Number, string.Join(',', m.Verses))).Should().Equal(
            ("H8255", "1"),
            ("H520", "2,3"));
    }

    /// <summary>A period carries its span in every reckoning that dates both its ends, as the timeline does.</summary>
    [Fact]
    public async Task APeriodCarriesItsYearsInEachReckoning()
    {
        var opens = Event("opens", 10, 1, 3031);
        var closes = Event("closes", 12, 1, 3052);
        var basis = new Chronology { Slug = "test-basis", Name = "Basis", LastYearBeforeTheCommonEra = 3961 };
        var other = new Chronology { Slug = "test-other", Name = "Other", LastYearBeforeTheCommonEra = 4003 };
        _db.Chronologies.AddRange(basis, other);
        await _db.SaveChangesAsync();
        _db.EventDates.AddRange(
            new EventDate { EventId = opens.Id, ChronologyId = basis.Id, Year = 3031 },
            new EventDate { EventId = closes.Id, ChronologyId = basis.Id, Year = 3052 },
            new EventDate { EventId = opens.Id, ChronologyId = other.Id, Year = 3029 });
        Period("reign", 1, 3031, 3052, opens: opens, closes: closes);
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        var reign = context.Periods.Should().ContainSingle().Subject;
        reign.Years.Should().ContainKey("test-basis").WhoseValue.Should().Equal(3031, 3052);
        reign.Years.Should().NotContainKey("test-other");
    }

    /// <summary>
    /// The commandments a chapter gives are the ones resting on its verses, in the order the chapter
    /// gives them; one resting on another chapter too is here only with this chapter's verses.
    /// </summary>
    [Fact]
    public async Task TheChaptersCommandmentsAreThoseItsVersesGive()
    {
        Commandment(CommandmentKinds.Negative, 5, "Not to bow down", (10, 2, 3));
        Commandment(CommandmentKinds.Positive, 9, "To sanctify", (10, 2, 2), (11, 1, 1));
        Commandment(CommandmentKinds.Positive, 1, "To know", (10, 1, 1));
        Commandment(CommandmentKinds.Positive, 2, "Elsewhere", (11, 1, 1));
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Commandments.Select(c => (c.Kind, c.Number, string.Join(',', c.Verses))).Should().Equal(
            (CommandmentKinds.Positive, 1, "1"),
            (CommandmentKinds.Positive, 9, "2"),
            (CommandmentKinds.Negative, 5, "2,3"));
    }

    /// <summary>
    /// A topic's verses are the verses of the chapter its entry cites, a whole chapter being every
    /// verse the frame holds in it, and the heading each run is filed under is kept. The order is the
    /// ranking's, which <see cref="ContextRankingTests"/> holds.
    /// </summary>
    [Fact]
    public async Task TheChaptersTopicsKeepTheLinesTheyAreFiledUnder()
    {
        Topic("NATIONS", ("The table of", null, null), ("Scattered", 3, 3));
        Topic("NOAH", ("DESCENDANTS OF", 1, 1));
        Topic("JAPHETH", (null, 2, 3));
        Topic("BABEL", ("Tower of", 1, 1)).References[0].CanonicalChapter = 11;
        await _db.SaveChangesAsync();

        var context = await ContextEndpoints.Context(_db, Genesis, 10, null, default);

        context.Topics.Select(t => (t.Name, string.Join(',', t.Verses))).Should().BeEquivalentTo(
        [
            ("Nations", "1,2,3"),
            ("Japheth", "2,3"),
            ("Noah", "1"),
        ]);
        context.Topics.Single(t => t.Name == "Noah").Entries.Should().ContainSingle()
            .Which.Heading.Should().Be("Descendants of");
        context.Topics.Single(t => t.Name == "Nations").Entries
            .Select(e => (e.Heading, string.Join(',', e.Verses), e.WholeChapter)).Should().Equal(
                ("The table of", "1,2,3", true),
                ("Scattered", "3", false));
    }

    [Theory]
    [InlineData("AARON", "Aaron")]
    [InlineData("LORD'S SUPPER", "Lord's Supper")]
    [InlineData("GOD, SOVEREIGNTY OF", "God, Sovereignty of")]
    [InlineData("ABEL-BETH-MAACHAH", "Abel-Beth-Maachah")]
    [InlineData("RULES OF DISCIPLINE IN, MOSAIC AND CHRISTIAN", "Rules of Discipline in, Mosaic and Christian")]
    public void ATopicIsNamedAsAHeadingIsWritten(string printed, string shown) =>
        ChapterTopics.Title(printed).Should().Be(shown);

    private void Commandment(string kind, int number, string title, params (int Chapter, int First, int Last)[] verses) =>
        _db.Commandments.Add(new Commandment
        {
            Kind = kind,
            Number = number,
            MishnehTorahNumber = number,
            Title = title,
            Source = "test",
            References =
            [
                .. verses.Select(v => new CommandmentReference
                {
                    CanonicalBook = Genesis, CanonicalChapter = v.Chapter, FirstVerse = v.First, LastVerse = v.Last,
                }),
            ],
        });

    private Topic Topic(string name, params (string? Heading, int? First, int? Last)[] verses)
    {
        var topic = new Topic
        {
            Slug = name.ToLowerInvariant(),
            Name = name,
            Source = "test",
            References =
            [
                .. verses.Select(v => new TopicReference
                {
                    CanonicalBook = Genesis, CanonicalChapter = 10, FirstVerse = v.First, LastVerse = v.Last,
                    Heading = v.Heading,
                }),
            ],
        };
        _db.Topics.Add(topic);
        return topic;
    }

    private void Name(Entity entity, string label, string meaning, string kind = "proper name") =>
        _db.EntityNames.Add(new EntityName { EntityId = entity.Id, Label = label, Meaning = meaning, Kind = kind });

    /// <summary>The verses the words name, as the load writes them; the test's transaction leaves the loader out.</summary>
    /// <summary>
    /// The base text's settled names are the chapter's records even where no list of the record's verses was read off them;
    /// a translation's added name and its differing name come only with that translation open, each flagged with it, and the
    /// base's record a differing word replaces stays.
    /// </summary>
    [Fact]
    public async Task TheBaseNamesTheChapterAndAnOpenTextsExceptionsAreFlagged()
    {
        var noah = Record("noah", EntityKind.Person);
        var japheth = Record("japheth", EntityKind.Person);
        var gomer = Record("gomer", EntityKind.Person);
        var magog = Record("magog", EntityKind.Person);
        await _db.SaveChangesAsync();
        Names(_db.WordAt(_hebrew, 10, 1, 4), noah, origin: WordEntityOrigins.Settled);
        Names(_db.WordAt(_hebrew, 10, 2, 2), japheth, origin: WordEntityOrigins.Settled);
        Names(_db.WordAt(_english, 10, 1, 6), noah, LinkMethod.Aligner, 0.9, WordEntityOrigins.Projected);
        Names(_db.WordAt(_english, 10, 3, 5), gomer, LinkMethod.Manual, origin: WordEntityOrigins.Added);
        Names(_db.WordAt(_english, 10, 2, 4), magog, LinkMethod.Manual, origin: WordEntityOrigins.Differs);
        Names(_db.WordAt(_english, 10, 2, 4), japheth, LinkMethod.Aligner, 0.9, WordEntityOrigins.BaseReading);
        await _db.SaveChangesAsync();

        var closed = await ContextEndpoints.Context(_db, Genesis, 10, null, default);
        var open = await ContextEndpoints.Context(
            _db, Genesis, 10, null, await ContextWeights.Count(_db, default), default, open: [Open(_english)]);

        closed.Entities.Select(e => (e.Slug, string.Join(',', e.Verses), e.Exceptions is null))
            .Should().BeEquivalentTo([("noah", "1", true), ("japheth", "2", true)]);
        open.Entities.Select(e => e.Slug).Should().BeEquivalentTo("noah", "japheth", "gomer", "magog");
        var gomerRow = open.Entities.Single(e => e.Slug == "gomer");
        gomerRow.How.Should().Equal("exception");
        gomerRow.Exceptions!.Select(x => (x.Text, x.Origin, string.Join(',', x.Verses)))
            .Should().Equal(("test-english", WordEntityOrigins.Added, "3"));
        open.Entities.Single(e => e.Slug == "magog").Exceptions!.Single().Origin.Should().Be(WordEntityOrigins.Differs);
        open.Entities.Single(e => e.Slug == "japheth").Exceptions.Should().BeEmpty("the base names him; nothing is excepted");
    }

    /// <summary>A canon mode leaves off the chapter's records only canons it does not receive attest.</summary>
    [Fact]
    public async Task ACanonModeHidesWhatOnlyTheCanonsItDoesNotReceiveAttest()
    {
        var noah = Record("noah", EntityKind.Person);
        var gomer = Record("gomer", EntityKind.Person);
        await _db.SaveChangesAsync();
        Names(_db.WordAt(_hebrew, 10, 1, 4), noah, origin: WordEntityOrigins.Settled);
        Names(_db.WordAt(_hebrew, 10, 2, 3), gomer, origin: WordEntityOrigins.Settled);
        _db.EntityCanons.Add(new EntityCanon { EntityId = gomer.Id, Canon = RecordCanonGroups.Deuterocanon });
        await _db.SaveChangesAsync();

        var protestant = await ContextEndpoints.Context(
            _db, Genesis, 10, null, await ContextWeights.Count(_db, default), default, mode: Canons.Find("protestant"));
        var catholic = await ContextEndpoints.Context(
            _db, Genesis, 10, null, await ContextWeights.Count(_db, default), default, mode: Canons.Find("catholic"));

        protestant.Entities.Select(e => e.Slug).Should().Equal("noah");
        catholic.Entities.Select(e => e.Slug).Should().BeEquivalentTo("noah", "gomer");
    }

    private async Task ReadOffTheWords()
    {
        await _db.SaveChangesAsync();
        var named = await (
                from annotation in _db.WordEntities
                join word in _db.Words on annotation.WordId equals word.Id
                join reference in _db.VerseReferences on word.VerseId equals reference.VerseId
                where reference.IsPrimary
                select new { annotation.EntityId, reference.CanonicalBook, reference.CanonicalChapter, reference.CanonicalVerse })
            .Distinct()
            .ToListAsync();
        _db.EntityVerses.AddRange(named.Select(n => new EntityVerse
        {
            EntityId = n.EntityId, CanonicalBook = n.CanonicalBook, CanonicalChapter = n.CanonicalChapter,
            CanonicalVerse = n.CanonicalVerse, Names = true,
            Source = "Essenthos, from the words this corpus annotates to the person or the place they name",
        }));
        await _db.SaveChangesAsync();
    }

    private Entity Record(string slug, EntityKind kind)
    {
        var entity = new Entity
        {
            Kind = kind,
            Slug = slug,
            Name = char.ToUpperInvariant(slug[0]) + slug[1..],
        };
        _db.Entities.Add(entity);
        return entity;
    }

    private void Names(
        Word word, Entity entity, LinkMethod method = LinkMethod.StatedBySource, double? confidence = null, string? origin = null) =>
        _db.WordEntities.Add(new WordEntity
        {
            WordId = word.Id,
            EntityId = entity.Id,
            Method = method,
            Confidence = confidence,
            Source = $"test:{method}:{entity.Slug}",
            Origin = origin,
            Role = origin is null ? null : WordEntityRoles.Name,
        });

    private TextEntry Open(Text text) => new(text.Id, text.Slug, [Genesis], true);

    private void Rendered(Entity entity, string english, string ukrainian) =>
        _db.EntityDistinguishers.Add(new EntityDistinguisher
        {
            Entity = entity, Language = "ukr", Text = ukrainian, English = english, Source = "Essenthos, a test",
        });

    private void Translated(string english, string ukrainian) =>
        _db.TextTranslations.Add(new TextTranslation
        {
            Language = "ukr", EnglishSha256 = EnglishNotes.Digest(english), Text = ukrainian, Source = "Essenthos, a test",
        });

    private void NamedAt(Entity entity, int chapter, int verse, bool disputed = false) =>
        _db.EntityVerses.Add(new EntityVerse
        {
            Entity = entity,
            CanonicalBook = Genesis,
            CanonicalChapter = chapter,
            CanonicalVerse = verse,
            Disputed = disputed,
            Source = "test",
        });

    private Database.Entities.Event Event(string slug, int chapter, int verse, int year)
    {
        var happened = new Database.Entities.Event
        {
            Slug = slug,
            Name = slug,
            YearFromCreation = year,
            CanonicalBook = Genesis,
            CanonicalChapter = chapter,
            CanonicalVerse = verse,
            Source = "test",
        };
        _db.Events.Add(happened);
        return happened;
    }

    private void Period(
        string slug,
        int level,
        int start,
        int end,
        Database.Entities.Event? opens = null,
        string kind = "era",
        Database.Entities.Event? closes = null) =>
        _db.Periods.Add(new Period
        {
            Slug = slug,
            Name = slug,
            Kind = kind,
            Level = level,
            StartYear = start,
            EndYear = end,
            StartEventId = opens?.Id,
            EndEventId = closes?.Id,
            Source = "test",
        });
}
