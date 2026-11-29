using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using System.Text;
using Essenthos.Core.Strong;

namespace Essenthos.Core.Pages;

internal enum PageKind
{
    Home,
    Chapter,
    Verse,
    SingleVerse,
    Record,
    OccupationCatalogue,
    Occupation,
    FamilyTree,
    Event,
    Period,
    Strong,
    Verses,
    Text,
    Search,
    Section,
    Help,
    SharedDraft,
    NotFound,
}

/// <summary>A page of the site that is not about one record: an index, a tool, a page every site owes its readers.</summary>
/// <param name="Key">Its name in the reader's wording, <c>page.&lt;key&gt;</c>.</param>
/// <param name="Private">A reader's own page, which is nobody else's to find.</param>
/// <param name="Listed">Whether the sitemap offers it.</param>
/// <param name="Queries">The parameters that make it a list somebody asked for, which no search engine should keep.</param>
internal sealed record PageSection(string Key, string Path, bool Private = false, bool Listed = true, IReadOnlyList<string>? Queries = null);

internal static class PageSections
{
    public const string Encyclopedia = "encyclopedia";
    public const string Search = "search";
    public const string Syntax = "syntax";
    public const string FamilyTree = "familyTree";
    public const string NotFound = "notFound";

    /// <summary>
    /// How each reckoning counts, the page every event links to (TSK-1675). Not in <see cref="All"/> until
    /// the reader that serves it is released: the route test reads the released reader's routes, and the
    /// sitemap lists only what is there. Once both are merged it belongs in the list.
    /// </summary>
    public static readonly PageSection Reckonings = new("reckonings", "/events/reckonings", Listed: false);

    /// <summary>
    /// The AI search, where a reader asks a question in their own words. Not in <see cref="All"/> until the reader
    /// that serves it is released, for the same reason as <see cref="Reckonings"/>; a question asked is never indexed.
    /// </summary>
    public static readonly PageSection Ask = new("ask", "/ask", Listed: false, Queries: ["q"]);

    /// <summary>Every such page the reader has, by its English address, as the reader's own route table has them.</summary>
    public static readonly IReadOnlyList<PageSection> All =
    [
        new("texts", "/texts"),
        new("lexicon", "/lexicon", Queries: ["q"]),
        new("varied", "/lexicon/varied", Listed: false),
        new(Syntax, "/syntax", Queries: ["on", "feature", "word", "book"]),
        new(Encyclopedia, "/encyclopedia", Queries: ["q"]),
        new("occupations", "/occupations", Queries: ["q", "category", "skip"]),
        new(FamilyTree, "/family-tree"),
        new("genealogyOfJesus", "/genealogies/jesus"),
        new("events", "/events"),
        new("timeline", "/timeline"),
        new("kings", "/timeline/kings"),
        new("map", "/map"),
        new("concordance", "/concordance", Queries: ["word"]),
        new("word", "/word", Listed: false, Queries: ["word", "strong"]),
        new("parallels", "/parallels", Listed: false, Queries: ["a", "b"]),
        new(Search, "/search", Listed: false, Queries: ["q"]),
        new("about", "/about"),
        new("sources", "/sources"),
        new("licence", "/licence"),
        new("privacy", "/privacy"),
        new("terms", "/terms"),
        new("contact", "/contact"),
        new("support", "/support"),
        new("downloads", "/downloads"),
        new("api", "/api"),
        new("suggestions", "/suggestions", Listed: false),
        new("newSuggestion", "/suggestions/new", Private: true, Listed: false),
        new("allPages", "/pages", Listed: false),
        new("account", "/account", Private: true, Listed: false),
        new("settings", "/settings", Private: true, Listed: false),
        new("bookmarks", "/bookmarks", Private: true, Listed: false),
        new("drafts", "/drafts", Private: true, Listed: false),
        new("admin", "/admin", Private: true, Listed: false),
    ];

    public static PageSection Named(string key) => All.First(section => section.Key == key);
}

/// <summary>
/// A page address taken apart: which language, which kind of page, and what it names. Only the shape
/// is checked here — whether the record or the verse exists is the loader's question.
/// </summary>
/// <param name="English">The address without its language prefix, as the English page has it, in its one canonical spelling.</param>
internal sealed record PageAddress(SiteLanguage Language, PageKind Kind, string English)
{
    public int Book { get; init; }

    public int Chapter { get; init; }

    public int Verse { get; init; }

    public string? Slug { get; init; }

    public EntityKind? RecordKind { get; init; }

    public PageSection? Section { get; init; }

    /// <summary>What was searched for, on a search page.</summary>
    public string? Query { get; init; }

    public string? Category { get; init; }

    public int Skip { get; init; }

    /// <summary>How many verses a page of a list of verses holds, where the address asks for other than the usual.</summary>
    public int Take { get; init; }

    /// <summary>
    /// The texts a chapter's address names to be read side by side (<c>?c=KJV,BSB,UBIO</c>), as written and
    /// each once; empty where it names none and the page's language decides.
    /// </summary>
    public IReadOnlyList<string> Texts { get; init; } = [];

    /// <summary>A reader's own page, or a list a query picked: a page to open and never one to index.</summary>
    public bool Private { get; init; }

    /// <summary>
    /// Where the page now is: the English-language address the same page has without a prefix, where the prefix was
    /// <c>/en</c>; the chapter where a moved chapter is held (<see cref="MovedChapters"/>), in the address's language.
    /// </summary>
    public string? RedirectTo { get; init; }

    public bool Indexed => Kind != PageKind.NotFound && !Private;

    private static readonly IReadOnlyDictionary<string, EntityKind> RecordRoutes = new Dictionary<string, EntityKind>(StringComparer.Ordinal)
    {
        ["people"] = EntityKind.Person,
        ["places"] = EntityKind.Place,
        ["peoples"] = EntityKind.People,
        ["terms"] = EntityKind.Term,
        ["titles"] = EntityKind.Title,
        ["objects"] = EntityKind.Object,
        ["observances"] = EntityKind.Observance,
        ["beings"] = EntityKind.Being,
    };

    public static string RecordPath(EntityKind kind, string slug) =>
        $"/{RecordRoutes.First(route => route.Value == kind).Key}/{slug}";

    /// <summary>
    /// The page a name in a record's line stands for: a record's, or an occupation's. Null for a kind
    /// the site has no page for, so the name is said without a link rather than the page failing.
    /// </summary>
    /// <param name="kind">The kind as the API spells it, <c>person</c> or <c>occupation</c>.</param>
    public static string? TargetPath(string kind, string slug)
    {
        if (kind == OccupationLines.TargetKind)
        {
            return $"/occupations/{slug}";
        }

        foreach (var (route, recordKind) in RecordRoutes)
        {
            if (EnumSpelling.Of(recordKind) == kind)
            {
                return $"/{route}/{slug}";
            }
        }

        return null;
    }

    /// <summary>
    /// An address as a header, a sitemap or a link to another site carries it: each letter outside
    /// ASCII, a space and a control character percent-encoded as UTF-8 (<c>/events/león</c> is
    /// <c>/events/le%C3%B3n</c>), and every other character, a query already formed included, as it is.
    /// </summary>
    public static string Escaped(string address)
    {
        if (!address.Any(Unsafe))
        {
            return address;
        }

        var escaped = new StringBuilder(address.Length + 16);
        Span<byte> bytes = stackalloc byte[4];
        for (var i = 0; i < address.Length; i++)
        {
            var c = address[i];
            if (!Unsafe(c))
            {
                escaped.Append(c);
                continue;
            }

            var length = char.IsHighSurrogate(c) && i + 1 < address.Length
                ? Encoding.UTF8.GetBytes(address.AsSpan(i++, 2), bytes)
                : Encoding.UTF8.GetBytes(address.AsSpan(i, 1), bytes);
            foreach (var b in bytes[..length])
            {
                escaped.Append('%').Append(b.ToString("X2"));
            }
        }

        return escaped.ToString();

        static bool Unsafe(char c) => c <= ' ' || c >= '\u007f' || c is '"' or '<' or '>';
    }

    public static string ChapterPath(int book, int chapter) => $"/read/{BookReferences.Slug(book)}/{chapter}";

    /// <summary>The page listing every verse of a record or of a Strong number, from the page of the record or the number.</summary>
    public static string VersesPath(string page) => $"{page}/verses";

    /// <summary>The page sizes a list of verses offers; any other asked for is the usual one.</summary>
    public static readonly IReadOnlyList<int> VersePageSizes = [10, 20, 50, 100, 200];

    public const int VersesPerPage = 20;

    /// <summary>A verse as the reader opens it: its chapter, with the verse marked.</summary>
    public static string VersePath(int book, int chapter, int verse) => $"{ChapterPath(book, chapter)}/{verse}";

    /// <summary>
    /// A verse's own page: the verse alone, in several texts, with a way to its chapter. It is the address
    /// search engines are given for a verse; the reader's address of the verse names it as its canonical.
    /// </summary>
    public static string SingleVersePath(int book, int chapter, int verse) =>
        $"/verse/{BookReferences.Slug(book)}/{chapter}/{verse}";

    /// <param name="path">The path as the reader asked for it, without the query.</param>
    /// <param name="query">The address's query parameters, by name.</param>
    public static PageAddress Parse(string path, IReadOnlyDictionary<string, string>? query = null)
    {
        query ??= new Dictionary<string, string>();
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var language = SiteLanguage.English;
        if (segments.Length > 0 && SiteLanguage.Prefixed(segments[0]) is { } prefixed)
        {
            language = prefixed;
            segments = segments[1..];
        }
        else if (segments.Length > 0 && segments[0] == SiteLanguage.English.Code)
        {
            var english = "/" + string.Join('/', segments[1..]);
            return new PageAddress(language, PageKind.NotFound, english) { RedirectTo = english };
        }

        var rest = "/" + string.Join('/', segments);
        if (MovedChapters.Moved(segments, BookOf) is { } moved)
        {
            return new PageAddress(language, PageKind.NotFound, rest) { RedirectTo = language.Path(moved) };
        }

        var notFound = new PageAddress(language, PageKind.NotFound, rest);
        var verseParameter = query.TryGetValue("v", out var v) ? Number(v) : null;
        IReadOnlyList<string> texts = query.TryGetValue("c", out var named)
            ? [.. named.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)]
            : [];
        PageAddress Reading(PageAddress? address) => address is null ? notFound : address with { Texts = texts };

        switch (segments)
        {
            case []:
                return new PageAddress(language, PageKind.Home, "/");

            case ["read", var book, var chapter] when verseParameter is { } atVerse:
                return Reading(AtVerse(language, book, chapter, atVerse.ToString()));

            case ["read", var book, var chapter]:
                return Reading(BookOf(book) is { } ordinal && Number(chapter) is { } inChapter
                    ? new PageAddress(language, PageKind.Chapter, ChapterPath(ordinal, inChapter))
                    {
                        Book = ordinal, Chapter = inChapter,
                    }
                    : null);

            case ["read", var book, var chapter, var verse]:
                return Reading(AtVerse(language, book, chapter, verse));

            case ["verse", var book, var chapter, var verse]:
                return AtVerse(language, book, chapter, verse) is { } at
                    ? at.Kind == PageKind.Verse
                        ? at with { Kind = PageKind.SingleVerse, English = SingleVersePath(at.Book, at.Chapter, at.Verse) }
                        : at
                    : notFound;

            case ["strong", var number]:
                return StrongNumbers.Normalize(number) is { } strong
                    ? new PageAddress(language, PageKind.Strong, $"/strong/{strong}") { Slug = strong }
                    : notFound;

            case ["strong", var number, "verses"]:
                return StrongNumbers.Normalize(number) is { } listed
                    ? Listing(new PageAddress(language, PageKind.Verses, VersesPath($"/strong/{listed}")) { Slug = listed }, query)
                    : notFound;

            case [var route, var slug, "verses"] when RecordRoutes.TryGetValue(route, out var kind):
                return Listing(
                    new PageAddress(language, PageKind.Verses, VersesPath($"/{route}/{slug}")) { Slug = slug, RecordKind = kind },
                    query);

            case ["events", "reckonings"]:
                return InSection(language, rest, PageSections.Reckonings);

            case ["ask"]:
                return InSection(language, rest, PageSections.Ask) with
                {
                    Private = query.TryGetValue("q", out var question) && question.Length > 0,
                };

            case ["events", var slug]:
                return new PageAddress(language, PageKind.Event, $"/events/{slug}") { Slug = slug };

            case ["occupations"]:
                query.TryGetValue("q", out var occupationQuery);
                query.TryGetValue("category", out var category);
                var skip = query.TryGetValue("skip", out var offset) && int.TryParse(offset, out var parsed) ? Math.Max(0, parsed) : 0;
                return new PageAddress(language, PageKind.OccupationCatalogue, "/occupations")
                {
                    Query = occupationQuery, Category = category, Skip = skip,
                    Private = !string.IsNullOrEmpty(occupationQuery) || !string.IsNullOrEmpty(category) || skip > 0,
                };

            case ["occupations", var slug]:
                return new PageAddress(language, PageKind.Occupation, $"/occupations/{slug}") { Slug = slug };

            case ["periods", var slug]:
                return new PageAddress(language, PageKind.Period, $"/periods/{slug}") { Slug = slug };

            case ["help"]:
                return new PageAddress(language, PageKind.Help, "/help");

            case ["help", var topic]:
                return new PageAddress(language, PageKind.Help, $"/help/{topic}") { Slug = topic };

            case ["texts", var id]:
                return new PageAddress(language, PageKind.Text, $"/texts/{id}") { Slug = id };

            case [var route, var slug] when RecordRoutes.TryGetValue(route, out var kind):
                return new PageAddress(language, PageKind.Record, rest) { Slug = slug, RecordKind = kind };

            case ["family-tree"] when query.TryGetValue("person", out var person) && person.Length > 0:
                return new PageAddress(language, PageKind.FamilyTree, $"/family-tree?person={Uri.EscapeDataString(person)}")
                {
                    Slug = person,
                };

            case ["search"] when query.TryGetValue("q", out var searched) && searched.Length > 0:
                return new PageAddress(language, PageKind.Search, rest) { Query = searched, Private = true };

            // A syntax group is addressed by a row id, which a rebuild renumbers, so it is a page to
            // open and never one to index.
            case ["syntax", var id] when long.TryParse(id, out _):
                return InSection(language, rest, PageSections.Named(PageSections.Syntax)) with { Private = true };

            case ["suggestions", var id] when id != "new":
                return InSection(language, rest, PageSections.Named("suggestions"));

            // A draft its author made public, read by its link's slug: answered with a preview, never indexed.
            case ["drafts", "shared", var shared]:
                return new PageAddress(language, PageKind.SharedDraft, rest) { Slug = shared, Private = true };

            // A draft is its author's alone (FTR-2045): the page server answers its address, never indexes it.
            case ["drafts", _]:
                return InSection(language, rest, PageSections.Named("drafts"));

            case ["admin", ..]:
                return InSection(language, rest, PageSections.Named("admin"));
        }

        if (PageSections.All.FirstOrDefault(section => section.Path == rest) is not { } found)
        {
            return notFound;
        }

        var asked = (found.Queries ?? []).Any(parameter => query.TryGetValue(parameter, out var value) && value.Length > 0);
        return InSection(language, rest, found) with { Private = found.Private || asked };
    }

    /// <remarks>
    /// Verse 0 is the shared frame's place for a psalm's superscription, which most translations print
    /// inside their verse 1: it is not a page of its own, and its address is the chapter's, at whose head
    /// the superscription stands.
    /// </remarks>
    private static PageAddress? AtVerse(SiteLanguage language, string book, string chapter, string verse) =>
        BookOf(book) is not { } ordinal || Number(chapter) is not { } c
            ? null
            : verse == "0"
                ? new PageAddress(language, PageKind.Chapter, ChapterPath(ordinal, c)) { Book = ordinal, Chapter = c }
                : Number(verse) is { } v
                    ? new PageAddress(language, PageKind.Verse, VersePath(ordinal, c, v)) { Book = ordinal, Chapter = c, Verse = v }
                    : null;

    /// <summary>
    /// A list of verses at the page the address asks for. Only its first page at the usual size is a
    /// page to index; every other is the same list cut elsewhere.
    /// </summary>
    private static PageAddress Listing(PageAddress address, IReadOnlyDictionary<string, string> query)
    {
        var skip = query.TryGetValue("skip", out var offset) && int.TryParse(offset, out var parsed) ? Math.Max(0, parsed) : 0;
        var take = query.TryGetValue("take", out var size) && int.TryParse(size, out var asked) && VersePageSizes.Contains(asked)
            ? asked
            : VersesPerPage;
        return address with { Skip = skip, Take = take, Private = skip > 0 || take != VersesPerPage };
    }

    private static PageAddress InSection(SiteLanguage language, string rest, PageSection section) =>
        new(language, PageKind.Section, rest) { Section = section, Private = section.Private };

    private static int? BookOf(string book) =>
        BookReferences.ResolveOrdinal(book) is { } ordinal && !int.TryParse(book, out _) ? ordinal : null;

    private static int? Number(string value) =>
        value.Length is > 0 and <= 4 && value.All(char.IsAsciiDigit) && int.Parse(value) is > 0 and var number ? number : null;
}
