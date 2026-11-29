using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Descriptions;
using Essenthos.Core.Endpoints.River;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// Where a chapter stands in the story, from what the text itself says first.
///
/// <para>
/// <c>/v1/timeline/chapters</c> gives every chapter a reckoning can place, with what placed it: the verses of the
/// chapter that date themselves (<see cref="VerseDate"/>), else the events the sources set in it. A chapter neither
/// places is left out, never filled in from its neighbours; the eras ride along, so a reader's position against the
/// whole story is drawn from this answer alone. The eras are the River of eras' own (<c>/v1/timeline/river</c>), so
/// the reader and the timeline name the same eras. <c>/v1/timeline/books/{book}</c> gives one book as it tells its story:
/// its self-dating verses and its dated events in the book's own order, which is where it steps back in time.
/// </para>
///
/// <para>
/// A self-dating verse is held as it says it, a ruler's year or an event's, and its year is worked out here in each
/// reckoning from that ruler's reign or that event as the reckoning dates them.
/// </para>
/// </summary>
internal static class ChapterTimeEndpoints
{
    /// <summary>The chapter is placed by verses of its own that date themselves by a year.</summary>
    public const string FromTheText = "text";

    /// <summary>Its verses name the ruler in whose days it stands, without a year.</summary>
    public const string FromTheReign = "reign";

    /// <summary>It is placed by the events the sources set in it.</summary>
    public const string FromItsEvents = "events";

    /// <summary>It narrates a New Testament date the River of eras holds, with that date's source.</summary>
    public const string FromTheRiver = "river";

    public static void MapChapterTimes(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/timeline/chapters", async (
                [FromQuery] string? language,
                [FromQuery] string? prose,
                AppDbContext db,
                [FromServices] RiverLists? rivers,
                CancellationToken cancellationToken) =>
            Results.Ok(await Chapters(db, language, cancellationToken, rivers, prose)))
            .KeptUntilRelease();

        routes.MapGet("/timeline/books/{book}", async (
                string book,
                [FromQuery] string? language,
                [FromQuery] string? prose,
                AppDbContext db,
                [FromServices] RiverLists? rivers,
                CancellationToken cancellationToken) =>
            BookReferences.ResolveOrdinal(book) is { } ordinal
                ? Results.Ok(await Book(db, ordinal, language, prose, cancellationToken, rivers))
                : Results.NotFound())
            .KeptUntilRelease();
    }

    internal static async Task<ChapterTimesResponse> Chapters(
        AppDbContext db, string? language, CancellationToken cancellationToken, RiverLists? rivers = null, string? prose = null)
    {
        var stated = await Stated(db, null, cancellationToken);
        var events = await db.Events
            .Where(e => e.Realm == Realms.Scripture && e.CanonicalBook != null && e.CanonicalChapter != null)
            .Select(e => new { e.Id, Book = e.CanonicalBook!.Value, Chapter = e.CanonicalChapter!.Value })
            .ToListAsync(cancellationToken);
        var years = await EncyclopediaEndpoints.EventYears(
            db,
            db.EventDates.Where(d => d.Event!.Realm == Realms.Scripture && d.Event.CanonicalBook != null && d.Event.CanonicalChapter != null),
            cancellationToken);
        var byChapter = events
            .Where(e => years.ContainsKey(e.Id))
            .GroupBy(e => (e.Book, e.Chapter))
            .ToDictionary(g => g.Key, g => g.Select(e => years[e.Id]).ToList());

        var chapters = new SortedDictionary<(int Book, int Chapter), ChapterTimeResponse>();
        foreach (var key in stated.Select(s => (s.Book, s.Chapter)).Concat(byChapter.Keys).Distinct())
        {
            if (Placed(stated.Where(s => (s.Book, s.Chapter) == key).ToList(), byChapter.GetValueOrDefault(key)) is { } placed)
            {
                chapters[key] = new ChapterTimeResponse(BookReferences.Slug(key.Book), key.Chapter, placed.From, placed.Years, placed.At);
            }
        }

        var river = await RiverIn(db, ReaderLanguages.Prose(prose, language), rivers, cancellationToken);
        var reckonings = (await db.Chronologies.Select(c => c.Slug).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, told) in Told(river, reckonings))
        {
            // The River's date, sourced in every reckoning, goes before what events alone place in one or two.
            if (told.Years.Count > 0 && (!chapters.TryGetValue(key, out var held) || held.From == FromItsEvents))
            {
                chapters[key] = new ChapterTimeResponse(
                    BookReferences.Slug(key.Book), key.Chapter, FromTheRiver, told.Years,
                    told.Years.ToDictionary(y => y.Key, y => (y.Value[0] + y.Value[1]) / 2))
                {
                    Rests = told.Rests,
                };
            }
        }

        return new ChapterTimesResponse(
            EncyclopediaEndpoints.LastYearBeforeChrist,
            await EncyclopediaEndpoints.Chronologies(db, cancellationToken),
            await Eras(db, river, rivers, reckonings, cancellationToken),
            [.. chapters.Values]);
    }

    internal static async Task<BookTimeResponse> Book(
        AppDbContext db, int book, string? language, string? prose, CancellationToken cancellationToken, RiverLists? rivers = null)
    {
        var stated = await Stated(db, book, cancellationToken);
        var events = await db.Events
            .Where(e => e.Realm == Realms.Scripture && e.CanonicalBook == book && e.CanonicalChapter != null && e.CanonicalVerse != null)
            .OrderBy(e => e.CanonicalChapter).ThenBy(e => e.CanonicalVerse).ThenBy(e => e.YearFromCreation).ThenBy(e => e.InYearRank)
            .ThenBy(e => e.Slug)
            .Select(e => new { e.Id, e.Slug, e.Name, e.Kind, Chapter = e.CanonicalChapter!.Value, Verse = e.CanonicalVerse!.Value })
            .ToListAsync(cancellationToken);
        var turns = await db.ReignEvents
            .Where(r => r.CanonicalBook == book)
            .OrderBy(r => r.CanonicalChapter).ThenBy(r => r.CanonicalVerse).ThenBy(r => r.Slug)
            .Select(r => new
            {
                r.Slug, r.Kind, r.Realm, r.CanonicalChapter, r.CanonicalVerse, r.EndVerse,
                r.TimelineEventId,
                Event = r.TimelineEvent == null ? null : r.TimelineEvent.Slug,
                EventName = r.TimelineEvent == null ? null : r.TimelineEvent.Name,
            })
            .ToListAsync(cancellationToken);
        var ids = events.Select(e => e.Id).ToList();
        var dated = ids.Concat(turns.Where(t => t.TimelineEventId is not null).Select(t => t.TimelineEventId!.Value)).Distinct().ToList();
        var years = await EncyclopediaEndpoints.EventYears(db, db.EventDates.Where(d => dated.Contains(d.EventId)), cancellationToken);
        var opened = await Openings(db, await RiverIn(db, language, rivers, cancellationToken), cancellationToken);
        var titles = await TextTranslations.Of(
            db, [.. events.Select(e => e.Name), .. stated.Select(s => s.EventName), .. turns.Select(t => t.EventName)],
            ReaderLanguages.Prose(prose, language),
            cancellationToken);
        var rulers = await EntityNames.Of(
            db, [.. stated.Where(s => s.RulerId is not null).Select(s => s.RulerId!.Value).Distinct()], language, cancellationToken);

        return new BookTimeResponse(
            BookReferences.Slug(book),
            [
                .. stated.Select(s => new StatedDateResponse(
                    s.Chapter,
                    s.Verse,
                    s.EndVerse,
                    s.Ruler is null ? null : new StatedRulerResponse(s.Ruler, s.RulerName!, rulers.GetValueOrDefault(s.RulerId!.Value), s.RulerSex),
                    s.Year,
                    s.CountedFrom,
                    s.Event is null
                        ? null
                        : new StatedEventResponse(
                            s.Event, EventMarks.Unstarred(s.EventName!), EventMarks.UnstarredOrNull(TextTranslations.In(titles, s.EventName))),
                    s.Stands,
                    s.Years)),
            ],
            [
                .. events.Select(e => new BookEventResponse(
                    e.Slug,
                    EventMarks.Unstarred(e.Name),
                    EventMarks.UnstarredOrNull(TextTranslations.In(titles, e.Name)),
                    e.Kind,
                    e.Chapter,
                    e.Verse,
                    years.GetValueOrDefault(e.Id) ?? [],
                    opened.GetValueOrDefault(e.Slug))),
            ],
            [
                .. turns.Select(t => new BookTurnResponse(
                    t.Slug, t.Kind, t.Realm, t.CanonicalChapter, t.CanonicalVerse, t.EndVerse, t.Event,
                    t.EventName is null ? null : EventMarks.Unstarred(t.EventName),
                    EventMarks.UnstarredOrNull(TextTranslations.In(titles, t.EventName)),
                    t.TimelineEventId is { } at ? years.GetValueOrDefault(at) ?? [] : [])),
            ]);
    }

    /// <summary>
    /// A chapter's place in each reckoning: what its self-dating verses say, where they say it; else what its events
    /// say. Its span runs from the earliest year to the latest; <c>At</c> is the one year it is drawn at, the middle of
    /// what its verses say, or the middle one of its events, so that an event a verse dates only by an age it gives
    /// (a king's birth, told at his accession) does not carry the chapter decades back. Null where neither places it.
    /// </summary>
    internal static (string From, Dictionary<string, int[]> Years, Dictionary<string, int> At)? Placed(
        IReadOnlyList<Statement> stated, IReadOnlyList<Dictionary<string, int>>? events)
    {
        var dating = stated.Where(s => s.Stands == VerseDateStands.Date && s.Years.Count > 0).ToList();
        if (dating.Count > 0)
        {
            var spans = new Dictionary<string, int[]>();
            foreach (var (chronology, span) in dating.SelectMany(s => s.Years))
            {
                spans[chronology] = spans.TryGetValue(chronology, out var held)
                    ? [Math.Min(held[0], span[0]), Math.Max(held[1], span[1])]
                    : [span[0], span[1]];
            }

            var from = dating.Any(s => s.CountedFrom != VerseDateCounts.Days) ? FromTheText : FromTheReign;
            return (from, spans, spans.ToDictionary(s => s.Key, s => (s.Value[0] + s.Value[1]) / 2));
        }

        if (events is not { Count: > 0 })
        {
            return null;
        }

        var dated = events.SelectMany(e => e).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.Select(e => e.Value).Order().ToList());
        return (FromItsEvents,
            dated.ToDictionary(d => d.Key, d => new[] { d.Value[0], d.Value[^1] }),
            dated.ToDictionary(d => d.Key, d => d.Value[(d.Value.Count - 1) / 2]));
    }

    /// <summary>
    /// The year a statement comes to in one reckoning, as a span (one year but for <see cref="VerseDateCounts.Days"/>),
    /// from the ruler's reign there (its first and last years) or the event's year there. Null where the reckoning does
    /// not date what it is counted from.
    /// </summary>
    internal static int[]? YearIn(string countedFrom, int? year, int[]? reign, int? eventYear) => countedFrom switch
    {
        VerseDateCounts.Reign when reign is not null && year is { } n => [reign[0] + n - 1, reign[0] + n - 1],
        VerseDateCounts.Accession when reign is not null && year is { } n => [reign[0] + n, reign[0] + n],
        VerseDateCounts.Death when reign is not null => [reign[1], reign[1]],
        VerseDateCounts.Days when reign is not null => [reign[0], reign[1]],
        VerseDateCounts.Event or VerseDateCounts.Captivity when eventYear is { } at && year is { } n => [at + n - 1, at + n - 1],
        VerseDateCounts.After when eventYear is { } at && year is { } n => [at + n, at + n],
        _ => null,
    };

    /// <summary>A self-dating verse with its years in every reckoning that dates what it counts from.</summary>
    internal sealed record Statement(
        int Book,
        int Chapter,
        int Verse,
        int? EndVerse,
        int? RulerId,
        string? Ruler,
        string? RulerName,
        string? RulerSex,
        int? Year,
        string CountedFrom,
        string? Event,
        string? EventName,
        string Stands,
        Dictionary<string, int[]> Years);

    private static async Task<List<Statement>> Stated(AppDbContext db, int? book, CancellationToken cancellationToken)
    {
        var rows = await db.VerseDates
            .Where(d => book == null || d.CanonicalBook == book)
            .OrderBy(d => d.CanonicalBook).ThenBy(d => d.CanonicalChapter).ThenBy(d => d.CanonicalVerse).ThenBy(d => d.Id)
            .Select(d => new
            {
                d.CanonicalBook, d.CanonicalChapter, d.CanonicalVerse, d.EndVerse, d.RulerEntityId,
                Ruler = d.Ruler == null ? null : d.Ruler.Slug,
                RulerName = d.Ruler == null ? null : d.Ruler.Name,
                RulerSex = d.Ruler == null ? null : d.Ruler.Sex,
                d.Year, d.CountedFrom, d.EventId,
                Event = d.Event == null ? null : d.Event.Slug,
                EventName = d.Event == null ? null : d.Event.Name,
                d.Stands,
            })
            .ToListAsync(cancellationToken);

        var rulers = rows.Where(r => r.RulerEntityId is not null).Select(r => r.RulerEntityId!.Value).Distinct().ToList();
        var reigns = await db.RulerReigns
            .Where(r => rulers.Contains(r.EntityId) && r.Period != null)
            .Select(r => new { r.EntityId, r.Period!.StartEventId, r.Period.EndEventId, r.Period.StartYear, r.Period.EndYear })
            .ToListAsync(cancellationToken);
        var anchors = reigns.SelectMany(r => new[] { r.StartEventId, r.EndEventId })
            .Concat(rows.Select(r => r.EventId))
            .OfType<int>()
            .Distinct()
            .ToList();
        var years = await EncyclopediaEndpoints.EventYears(db, db.EventDates.Where(d => anchors.Contains(d.EventId)), cancellationToken);

        // A ruler's reign in a reckoning runs from the first year of any period he is drawn by, a co-regency
        // included, to the last; a reign no reckoning dates is left out rather than guessed.
        var reignOf = new Dictionary<int, Dictionary<string, int[]>>();
        foreach (var reign in reigns)
        {
            var held = reignOf.TryGetValue(reign.EntityId, out var found) ? found : reignOf[reign.EntityId] = [];
            foreach (var (chronology, span) in EncyclopediaEndpoints.Span(years, reign.StartEventId, reign.EndEventId, reign.StartYear, reign.EndYear))
            {
                if (chronology.Length == 0)
                {
                    continue;
                }

                held[chronology] = held.TryGetValue(chronology, out var wider)
                    ? [Math.Min(wider[0], span[0]), Math.Max(wider[1], span[1])]
                    : span;
            }
        }

        var chronologies = years.Values.SelectMany(y => y.Keys).Concat(reignOf.Values.SelectMany(r => r.Keys)).Distinct().ToList();
        return
        [
            .. rows.Select(r =>
            {
                var reign = r.RulerEntityId is { } ruler ? reignOf.GetValueOrDefault(ruler) : null;
                var at = r.EventId is { } anchor ? years.GetValueOrDefault(anchor) : null;
                var dated = new Dictionary<string, int[]>();
                foreach (var chronology in chronologies)
                {
                    if (YearIn(r.CountedFrom, r.Year, reign?.GetValueOrDefault(chronology),
                            at is not null && at.TryGetValue(chronology, out var y) ? y : null) is { } span)
                    {
                        dated[chronology] = span;
                    }
                }

                return new Statement(
                    r.CanonicalBook, r.CanonicalChapter, r.CanonicalVerse, r.EndVerse, r.RulerEntityId, r.Ruler, r.RulerName, r.RulerSex,
                    r.Year, r.CountedFrom, r.Event, r.EventName, r.Stands, dated);
            }),
        ];
    }

    private static Task<RiverResponse> RiverIn(AppDbContext db, string? language, RiverLists? rivers, CancellationToken cancellationToken) =>
        rivers is null ? RiverAnswer.Make(db, language, cancellationToken) : rivers.Get(language, cancellationToken);

    /// <summary>
    /// The chapters that narrate the River's New Testament dates (its points and the spans such as Paul's journeys), each
    /// with the years those dates take in every reckoning the corpus holds and what each rests on. A chapter told by
    /// several runs from the earliest to the latest; only the chapters the River names are placed.
    /// </summary>
    internal static Dictionary<(int Book, int Chapter), (Dictionary<string, int[]> Years, List<ChapterRestResponse> Rests)> Told(
        RiverResponse river, IReadOnlySet<string> reckonings)
    {
        var told = new Dictionary<(int Book, int Chapter), (Dictionary<string, int[]> Years, List<ChapterRestResponse> Rests)>();

        void Tell(IList<int[]>? tells, string name, Dictionary<string, int[]> years, IDictionary<string, string>? by, Dictionary<string, string> works)
        {
            years = years.Where(y => reckonings.Contains(y.Key)).ToDictionary(y => y.Key, y => y.Value, StringComparer.Ordinal);
            if (tells is null || years.Count == 0)
            {
                return;
            }

            var rest = new ChapterRestResponse(
                name,
                (by ?? new Dictionary<string, string>()).Where(b => years.ContainsKey(b.Key)).ToDictionary(b => b.Key, b => b.Value, StringComparer.Ordinal),
                works.Where(w => years.ContainsKey(w.Key)).ToDictionary(w => w.Key, w => w.Value, StringComparer.Ordinal));
            foreach (var chapter in tells.Where(t => t.Length >= 2).Select(t => (t[0], t[1])).Distinct())
            {
                var held = told.TryGetValue(chapter, out var found) ? found : told[chapter] = (new Dictionary<string, int[]>(StringComparer.Ordinal), []);
                foreach (var (reckoning, span) in years)
                {
                    held.Years[reckoning] = held.Years.TryGetValue(reckoning, out var wider)
                        ? [Math.Min(wider[0], span[0]), Math.Max(wider[1], span[1])]
                        : [span[0], span[1]];
                }

                held.Rests.Add(rest);
            }
        }

        foreach (var point in river.Nt)
        {
            Tell(
                point.Tells,
                point.Name,
                point.Years.ToDictionary(y => y.Key, y => new[] { y.Value, y.Value }),
                point.By,
                point.Sources.Where(s => s.Value.Work is not null).ToDictionary(s => s.Key, s => s.Value.Work!));
        }

        foreach (var span in river.Periods.Where(p => p.Nt))
        {
            Tell(
                span.Tells,
                span.Name,
                span.Years.ToDictionary(y => y.Key, y => y.Value),
                span.By,
                span.Sources.ToDictionary(
                    s => s.Key,
                    s => string.Join("; ", s.Value.Select(v => v?.Work).OfType<string>().Distinct())));
        }

        return told;
    }

    /// <summary>
    /// The River's eras in every reckoning the corpus holds, each from where it opens to where the next opens, so that
    /// a year between two eras whose meeting is in doubt (the crucifixion, AD 30 or 33) still falls in one. An era
    /// opens at the earliest year its boundary allows; the last runs to its own latest end. The books an era holds
    /// place their chapters in it where no year does.
    /// </summary>
    private static async Task<IList<ChapterEraResponse>> Eras(
        AppDbContext db, RiverResponse local, RiverLists? rivers, IReadOnlySet<string> reckonings, CancellationToken cancellationToken)
    {
        var english = await RiverIn(db, null, rivers, cancellationToken);
        var englishNames = english.Eras.ToDictionary(e => e.Id, e => e.Name, StringComparer.Ordinal);
        var spans = local.Eras.Select(_ => new Dictionary<string, int[]>(StringComparer.Ordinal)).ToList();
        foreach (var reckoning in reckonings)
        {
            var dated = local.Eras
                .Select((era, index) => (Era: era, Index: index))
                .Where(e => e.Era.Years.ContainsKey(reckoning))
                .ToList();
            for (var i = 0; i < dated.Count; i++)
            {
                var (era, index) = dated[i];
                spans[index][reckoning] =
                [
                    Opening(era, reckoning),
                    i + 1 < dated.Count ? Opening(dated[i + 1].Era, reckoning) : Closing(era, reckoning),
                ];
            }
        }

        return
        [
            .. local.Eras.Select((era, index) => new ChapterEraResponse(
                era.Id,
                englishNames.GetValueOrDefault(era.Id) ?? era.Name,
                era.Name,
                spans[index])
            {
                Books = era.Books?.Select(BookReferences.Slug).ToList(),
            }),
        ];
    }

    private static int Opening(RiverEraResponse era, string reckoning) =>
        era.Late.TryGetValue(reckoning, out var late) ? Math.Min(late[0], era.Years[reckoning][0]) : era.Years[reckoning][0];

    private static int Closing(RiverEraResponse era, string reckoning) =>
        era.Late.TryGetValue(reckoning, out var late) ? Math.Max(late[1], era.Years[reckoning][1]) : era.Years[reckoning][1];

    /// <summary>
    /// The events that open an era, by slug: the event an era's start stands on in some reckoning, or the event that
    /// opens or closes the period it stands on.
    /// </summary>
    private static async Task<Dictionary<string, string>> Openings(AppDbContext db, RiverResponse river, CancellationToken cancellationToken)
    {
        var starts = river.Eras
            .SelectMany(era => era.How.Values.Select(how => (Era: era.Id, Anchor: how[0])))
            .Where(s => s.Anchor is { Kind: "event" or "period", Slug: not null })
            .ToList();
        var periods = starts.Where(s => s.Anchor.Kind == "period").Select(s => s.Anchor.Slug!).Distinct().ToList();
        var edges = await db.Periods
            .Where(p => periods.Contains(p.Slug))
            .Select(p => new
            {
                p.Slug,
                Start = p.StartEvent == null ? null : p.StartEvent.Slug,
                End = p.EndEvent == null ? null : p.EndEvent.Slug,
            })
            .ToDictionaryAsync(p => p.Slug, cancellationToken);
        var opened = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (era, anchor) in starts)
        {
            var slug = anchor.Kind == "event"
                ? anchor.Slug
                : edges.GetValueOrDefault(anchor.Slug!) is { } edge ? (anchor.Edge == "end" ? edge.End : edge.Start) : null;
            if (slug is not null)
            {
                opened.TryAdd(slug, era);
            }
        }

        return opened;
    }
}

/// <param name="Eras">The River's eras in order, each with its span in every reckoning that dates it.</param>
/// <param name="Chapters">Every chapter a reckoning can place, in canonical order.</param>
internal record ChapterTimesResponse(
    int LastAnnoMundiBeforeTheCommonEra,
    IList<ChronologyResponse> Chronologies,
    IList<ChapterEraResponse> Eras,
    IList<ChapterTimeResponse> Chapters);

/// <param name="Slug">The River's id for the era.</param>
/// <param name="LocalName">The name in the language asked for.</param>
/// <param name="Years">Years from creation by reckoning: where it opens and where the next era opens.</param>
internal record ChapterEraResponse(string Slug, string Name, string? LocalName, Dictionary<string, int[]> Years)
{
    /// <summary>The books whose chapters stand in this era where no year places them.</summary>
    public IList<string>? Books { get; init; }
}

/// <param name="From"><c>text</c>, <c>reign</c>, <c>events</c> or <c>river</c>: what placed the chapter.</param>
/// <param name="Years">The earliest and latest year it speaks of, from creation, by reckoning.</param>
/// <param name="At">The one year it is drawn at, by reckoning.</param>
internal record ChapterTimeResponse(string Book, int Chapter, string From, Dictionary<string, int[]> Years, Dictionary<string, int> At)
{
    /// <summary>For a chapter the River places, the dates it narrates and their sources.</summary>
    public IList<ChapterRestResponse>? Rests { get; init; }
}

/// <summary>
/// A New Testament date a chapter narrates: its name in the reader's language, whose year each reckoning shows
/// (<c>ussher</c>, <c>eusebius</c> or <c>mainstream</c>), and the work that year comes from.
/// </summary>
internal record ChapterRestResponse(string Name, Dictionary<string, string> By, Dictionary<string, string> Work);

/// <param name="Stated">The verses of the book that date themselves, in the book's order.</param>
/// <param name="Events">The book's dated events, in the book's order.</param>
/// <param name="Turns">The carryings away and the return the book dates, at their verses.</param>
internal record BookTimeResponse(
    string Book,
    IList<StatedDateResponse> Stated,
    IList<BookEventResponse> Events,
    IList<BookTurnResponse> Turns);

/// <param name="Ruler">Whose year it is; null where it is counted from an event alone.</param>
/// <param name="Year">The year the verse gives; null for <c>death</c> and <c>days</c>.</param>
/// <param name="CountedFrom"><c>reign</c>, <c>accession</c>, <c>captivity</c>, <c>death</c>, <c>days</c>, <c>event</c> or <c>after</c>.</param>
/// <param name="Event">The event it is counted from, where it is.</param>
/// <param name="Stands"><c>date</c> where the passage stands in the year, <c>from</c> or <c>until</c> where the year opens or closes a span the verse names.</param>
/// <param name="Years">The year it comes to, from creation, by reckoning, as a span: the whole reign for <c>days</c>, else one year twice.</param>
internal record StatedDateResponse(
    int Chapter,
    int Verse,
    int? EndVerse,
    StatedRulerResponse? Ruler,
    int? Year,
    string CountedFrom,
    StatedEventResponse? Event,
    string Stands,
    Dictionary<string, int[]> Years);

internal record StatedRulerResponse(string Slug, string Name, string? LocalName, string? Sex);

internal record StatedEventResponse(string Slug, string Name, string? LocalName);

/// <param name="Opens">The era the event opens, where it opens one.</param>
internal record BookEventResponse(
    string Slug,
    string Name,
    string? LocalName,
    string? Kind,
    int Chapter,
    int Verse,
    Dictionary<string, int> Years,
    string? Opens);

/// <param name="Kind"><c>exile</c> or <c>return</c>.</param>
/// <param name="Event">The same event on the timeline, where the reckonings date one; its name, in English and in the reader's language, and its years.</param>
internal record BookTurnResponse(
    string Slug,
    string Kind,
    string Realm,
    int Chapter,
    int Verse,
    int? EndVerse,
    string? Event,
    string? EventName,
    string? EventLocalName,
    Dictionary<string, int> Years);
