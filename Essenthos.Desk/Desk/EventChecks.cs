using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Essenthos.Core.Corpus;
using Essenthos.Core.Products;

namespace Essenthos.Core.Desk;

/// <summary>Something wrong or doubtful in a record, said by kind so the page can say it in the owner's language.</summary>
/// <param name="Record">The record's id, or null for the file as a whole.</param>
/// <param name="Field">The field as the JSON names it: <c>verses.start</c>, <c>chronology.amEnd</c>, <c>quotes.2.ref</c>.</param>
/// <param name="Code">What is wrong: <c>id-duplicate</c>, <c>verse-not-there</c>, <c>outside-parent</c>, …</param>
/// <param name="Severity"><c>error</c>, which stops a save, or <c>warning</c>, which is shown and saved.</param>
/// <param name="Detail">The value it is about, where there is one: the reference, the id, the number.</param>
/// <param name="Key">The record's key (<see cref="EventChecks.KeyOf"/>), which tells apart references of different books sharing an id.</param>
internal sealed record EventIssue(string? Record, string Field, string Code, string Severity, string? Detail, string? Key = null);

/// <summary>
/// Where a record's verses lie, in the numbering its book's references are written in, for the page's verse text and
/// coverage: a period may start in one book and end in another.
/// </summary>
/// <param name="Key">The record's key (<see cref="EventChecks.KeyOf"/>): references of different books may share an id.</param>
internal sealed record EventSpan(
    string Id, string StartBook, int StartChapter, int StartVerse, string EndBook, int EndChapter, int EndVerse, string Key);

/// <summary>A verse a reference names: its book, chapter and verse.</summary>
internal readonly record struct EventVerse(int Book, int Chapter, int Verse) : IComparable<EventVerse>
{
    public int CompareTo(EventVerse other) =>
        Book != other.Book ? Book.CompareTo(other.Book)
        : Chapter != other.Chapter ? Chapter.CompareTo(other.Chapter)
        : Verse.CompareTo(other.Verse);

    public static bool operator <(EventVerse left, EventVerse right) => left.CompareTo(right) < 0;

    public static bool operator >(EventVerse left, EventVerse right) => left.CompareTo(right) > 0;

    public static bool operator <=(EventVerse left, EventVerse right) => left.CompareTo(right) <= 0;

    public static bool operator >=(EventVerse left, EventVerse right) => left.CompareTo(right) >= 0;
}

/// <summary>
/// The numbering a book's references are written in: the original's own, BHSA's for the Old Testament and the Nestle
/// text's for the New, unless the file's <c>meta.versification</c> names another text. References are kept as written;
/// the checks, the spans and the coverage read them in this numbering, and the page maps each verse to the shared frame
/// through the text's own numbering (<c>/v1/text/{text}/{book}/numbering</c>) to show it in the translations.
/// </summary>
internal static class EventNumbering
{
    public const string Key = "versification";

    public const string Original = "original";

    public const string Hebrew = "BHSA";

    public const string Greek = "NESTLE1904";

    private const int LastOfOldTestament = 39;

    private const int LastOfNewTestament = 66;

    /// <summary>The original text a book is numbered by, or null for a book outside both canons.</summary>
    public static string? OriginalOf(int book) =>
        book <= LastOfOldTestament ? Hebrew : book <= LastOfNewTestament ? Greek : null;

    /// <summary>
    /// The text the book's references are numbered by, and the value the file named where it named a text the build
    /// store has no verse list of (the original's numbering is used then).
    /// </summary>
    public static (string? Text, string? Unknown) Of(JsonObject meta, int book, Func<string, bool> known)
    {
        var named = meta[Key] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : null;
        if (string.IsNullOrEmpty(named) || named.Equals(Original, StringComparison.OrdinalIgnoreCase))
        {
            return (OriginalOf(book), null);
        }

        var slug = named.ToUpperInvariant();
        return known(slug) ? (slug, null) : (OriginalOf(book), named);
    }
}

/// <summary>
/// How many verses each chapter of a book has in a text's own numbering, from the text's verse list in the build store
/// (<c>texts/&lt;TEXT&gt;/verses</c>).
/// </summary>
internal sealed class EventVerses(BuildFiles build)
{
    public static string Product(string text) => $"texts/{text}/verses";

    private readonly Lock _lock = new();

    private readonly Dictionary<string, (BuildTable Read, Dictionary<int, int[]> Chapters)> _counted = new(StringComparer.Ordinal);

    /// <summary>Whether the build store holds the text's verse list.</summary>
    public bool Has(string text) => build.Read(Product(text)) is not null;

    /// <summary>The last verse of each chapter of the book in the text, in order from chapter 1; null where the store has no verse list.</summary>
    public IReadOnlyList<int>? Chapters(string? text, int book)
    {
        if (text is null || build.Read(Product(text)) is not { } table)
        {
            return null;
        }

        lock (_lock)
        {
            if (!_counted.TryGetValue(text, out var counted) || !ReferenceEquals(counted.Read, table))
            {
                _counted[text] = counted = (table, Count(table));
            }

            return counted.Chapters.GetValueOrDefault(book);
        }
    }

    private static Dictionary<int, int[]> Count(BuildTable table)
    {
        var own = table.Column("own");
        var last = new Dictionary<int, SortedDictionary<int, int>>();
        foreach (var row in table.Rows)
        {
            if (row[own] is not { } text || !VerseKey.TryParse(text, out var key) || key.ChapterLabel.Length > 0)
            {
                continue;
            }

            if (!last.TryGetValue(key.Book, out var chapters))
            {
                last[key.Book] = chapters = [];
            }

            chapters[key.Chapter] = Math.Max(chapters.GetValueOrDefault(key.Chapter), key.Verse);
        }

        return last.ToDictionary(
            book => book.Key,
            book => Enumerable.Range(1, book.Value.Keys.Max()).Select(chapter => book.Value.GetValueOrDefault(chapter)).ToArray());
    }
}

/// <summary>
/// What is wrong or doubtful in the store before it is saved: ids missing or used twice (which stop the save, since a
/// child names its parent by id; references of different books may share an id, since a model writes the stub of a
/// record of another book once in each book that mentions it), and, said but saved, verses that cannot be read or are
/// not in their book, a start after its end, a child outside its parent's verses, years in the wrong order, an
/// importance outside 1-20, a kind or confidence the schema does not know, a cross reference to no record, a reference
/// that stands for no record or for one the store does not hold, and two records of different books that are probably
/// one (the same kind, much the same title, the same years), until the owner says they are not.
/// </summary>
internal static partial class EventChecks
{
    public const string Error = "error";

    public const string Warning = "warning";

    /// <summary>The kind of a record standing for a record of another book: a stub, which may share its id across books.</summary>
    public const string Reference = "reference";

    /// <summary>
    /// The kinds the schema knows. <c>poem</c> (a psalm, a song, a lament) and <c>wisdom</c> (a speech of Job, a
    /// collection of Proverbs, a reflection of Ecclesiastes) came with the poetic and prophetic books, <c>custom</c> (a
    /// practice or tradition the churches received, as head coverings or the collection) with the New Testament.
    /// </summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal)
    {
        "event", "period", "genealogy-note", "genealogy", "law-note", "list", "poem", "wisdom", "custom", Reference,
    };

    /// <summary>Kinds written two ways: the later files write <c>genealogy</c> where the Torah's wrote <c>genealogy-note</c>.</summary>
    private static readonly IReadOnlyDictionary<string, string> SameKind = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["genealogy"] = "genealogy-note",
    };

    /// <summary>The kind a type is, its other spelling read as the one it stands for; the type stays as written.</summary>
    public static string? KindOf(string? type) => type is not null && SameKind.TryGetValue(type, out var kind) ? kind : type;

    /// <summary>
    /// What tells a record apart in the store: its id, and for a reference its id with its book's slug
    /// (<c>ref-amalek@genesis</c>), since references of different books may share an id.
    /// </summary>
    public static string KeyOf(EventRecord record, int? book) =>
        record.Type == Reference && book is { } known ? $"{record.Id}@{BookReferences.Slug(known)}" : record.Id;

    /// <summary>The key of each record, by its place in the list.</summary>
    public static string[] KeysOf(IReadOnlyList<EventRecord> records)
    {
        var books = BooksOf(records);
        return [.. records.Select((record, index) => KeyOf(record, books[index]))];
    }

    public static readonly IReadOnlySet<string> Confidences = new HashSet<string>(StringComparer.Ordinal) { "high", "medium", "low" };

    public const int MostImportant = 1;

    public const int LeastImportant = 20;

    /// <summary>The store's <c>meta</c> key listing the pairs of records the owner said are not one, as <c>[[id, id], …]</c>.</summary>
    public const string Distinct = "distinct";

    [GeneratedRegex(@"^\s*(?<book>.+?)\s+(?<chapter>\d+):(?<verse>\d+)(?:\s*[-–]\s*(?:(?<chapter2>\d+):)?(?<verse2>\d+))?\s*$")]
    private static partial Regex ReferencePattern();

    /// <summary>A reference as the files write it, <c>Genesis 1:1</c>, or a run of verses, <c>Genesis 1:1-3</c> or <c>Genesis 1:31-2:3</c>.</summary>
    public static bool TryRead(string? reference, out EventVerse start, out EventVerse end)
    {
        start = end = default;
        if (reference is null || ReferencePattern().Match(reference) is not { Success: true } match
            || EventFiles.ResolveBook(match.Groups["book"].Value) is not { } book)
        {
            return false;
        }

        var chapter = Number(match.Groups["chapter"].Value);
        start = new EventVerse(book, chapter, Number(match.Groups["verse"].Value));
        end = match.Groups["verse2"].Success
            ? new EventVerse(book, match.Groups["chapter2"].Success ? Number(match.Groups["chapter2"].Value) : chapter, Number(match.Groups["verse2"].Value))
            : start;
        return true;
    }

    private static int Number(string digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : int.MaxValue;

    /// <summary>
    /// The book each record is of, by its place in the list: the book of its first verse, or else its nearest
    /// parent's; null where neither can be read.
    /// </summary>
    public static int?[] BooksOf(IReadOnlyList<EventRecord> records)
    {
        var books = new int?[records.Count];
        var latest = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < records.Count; index++)
        {
            var record = records[index];
            books[index] = TryRead(record.VerseStart, out var start, out _) ? start.Book
                : record.Parent is { } parent && latest.TryGetValue(parent, out var at) ? books[at]
                : null;
            latest[record.Id] = index;
        }

        return books;
    }

    /// <summary>The books an uploaded file is of: those of its records' first verses (or their parents'), in canonical order.</summary>
    public static IReadOnlyList<int> BooksIn(EventStore events) =>
        [.. BooksOf(events.Records).OfType<int>().Distinct().Order()];

    /// <param name="chapters">The last verse of each chapter of a book in the numbering its references are written in; null where unknown.</param>
    public static (IReadOnlyList<EventIssue> Issues, IReadOnlyList<EventSpan> Spans) Check(
        EventStore events, Func<int, IReadOnlyList<int>?> chapters)
    {
        var issues = new List<EventIssue>();
        var records = events.Records;
        var counts = records.GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var books = BooksOf(records);
        var keys = records.Select((record, index) => KeyOf(record, books[index])).ToArray();
        var keyCounts = keys.GroupBy(k => k, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var heldByOthers = records.Where(r => r.Type != Reference).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var rowSpans = new (EventVerse Start, EventVerse End)?[records.Count];

        void Say(int index, string field, string code, string? detail = null, string severity = Warning)
        {
            var record = records[index];
            issues.Add(new EventIssue(record.Id.Length == 0 ? null : record.Id, field, code, severity, detail, keys[index]));
        }

        // A verse the reference names, said wrong where it cannot be read or is not in its book.
        bool Verse(int index, string field, string? reference, out EventVerse start, out EventVerse end)
        {
            if (!TryRead(reference, out start, out end))
            {
                Say(index, field, "verse-unreadable", reference);
                return false;
            }

            if (!There(start, chapters(start.Book)) || !There(end, chapters(end.Book)))
            {
                Say(index, field, "verse-not-there", reference);
                return false;
            }

            return true;
        }

        for (var index = 0; index < records.Count; index++)
        {
            var record = records[index];
            if (record.Id.Trim().Length == 0)
            {
                Say(index, "id", "id-empty", null, Error);
            }
            else if (keyCounts[keys[index]] > 1 || (counts[record.Id] > 1 && heldByOthers.Contains(record.Id)))
            {
                Say(index, "id", "id-duplicate", books[index] is { } book ? BookReferences.Name(book) : record.Id, Error);
            }

            if (record.Type is null || !Types.Contains(record.Type))
            {
                Say(index, "type", "type-unknown", record.Type);
            }

            if (string.IsNullOrWhiteSpace(record.Title))
            {
                Say(index, "title", "title-empty");
            }

            var hasStart = record.VerseStart is not null;
            var hasEnd = record.VerseEnd is not null;
            EventVerse first = default, last = default;
            var startRead = hasStart && Verse(index, "verses.start", record.VerseStart, out first, out _);
            var endRead = hasEnd && Verse(index, "verses.end", record.VerseEnd, out _, out last);
            if (!hasStart)
            {
                Say(index, "verses.start", "verse-missing");
            }

            if (!hasEnd)
            {
                Say(index, "verses.end", "verse-missing");
            }

            if (startRead && endRead && first > last)
            {
                Say(index, "verses.end", "verse-order", $"{record.VerseStart} > {record.VerseEnd}");
            }
            else if (startRead)
            {
                rowSpans[index] = (first, endRead ? last : first);
            }

            if (record.LocationVerse is not null)
            {
                Verse(index, "location.verse", record.LocationVerse, out _, out _);
            }

            for (var i = 0; i < record.Quotes.Count; i++)
            {
                if (record.Quotes[i].Ref is { } reference)
                {
                    Verse(index, $"quotes.{i}.ref", reference, out _, out _);
                }
            }

            if (record.AmStart is { } from && record.AmEnd is { } to && from > to)
            {
                Say(index, "chronology.amEnd", "am-order", $"{from} > {to}");
            }

            if (record.Importance is { } importance && importance is < MostImportant or > LeastImportant)
            {
                Say(index, "importance", "importance-range", importance.ToString(CultureInfo.InvariantCulture));
            }

            if (record.Confidence is { } confidence && !Confidences.Contains(confidence))
            {
                Say(index, "confidence", "confidence-unknown", confidence);
            }

            foreach (var target in record.CrossReferences)
            {
                if (target == record.Id)
                {
                    Say(index, "crossReferences", "crossref-self", target);
                }
                else if (!counts.ContainsKey(target))
                {
                    Say(index, "crossReferences", "crossref-unknown", target);
                }
            }

            var stands = record.Target;
            if (stands is not null && (stands == record.Id || !counts.ContainsKey(stands)))
            {
                Say(index, EventFiles.TargetKey, "target-unknown", stands);
            }
            else if (stands is null && record.Type == Reference)
            {
                Say(index, EventFiles.TargetKey, "stub-no-target");
            }
        }

        // A child's verses within its parent's: the nearest record before it with the parent's id.
        var latest = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < records.Count; index++)
        {
            var record = records[index];
            if (record.Parent is { } parent && rowSpans[index] is { } child && latest.TryGetValue(parent, out var at)
                && rowSpans[at] is { } outer && (child.Start < outer.Start || child.End > outer.End))
            {
                Say(index, "verses.start", "outside-parent", parent);
            }

            latest[record.Id] = index;
        }

        var rowOf = new Dictionary<EventRecord, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < records.Count; index++)
        {
            rowOf.TryAdd(records[index], index);
        }

        foreach (var (one, other) in ProbablyOne(events, books))
        {
            Say(rowOf[one], "id", "probable-duplicate", other.Id);
            Say(rowOf[other], "id", "probable-duplicate", one.Id);
        }

        var shown = new List<EventSpan>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < records.Count; index++)
        {
            if (rowSpans[index] is { } span && seen.Add(keys[index]))
            {
                shown.Add(new EventSpan(records[index].Id, BookReferences.Slug(span.Start.Book), span.Start.Chapter, span.Start.Verse,
                    BookReferences.Slug(span.End.Book), span.End.Chapter, span.End.Verse, keys[index]));
            }
        }

        return (issues, shown);
    }

    private static bool There(EventVerse verse, IReadOnlyList<int>? chapters) =>
        chapters is null
        || (verse.Chapter >= 1 && verse.Chapter <= chapters.Count && verse.Verse >= 1 && verse.Verse <= chapters[verse.Chapter - 1]);

    // Two records of different books that are probably one.

    /// <summary>How alike two titles must be, as the share of their words they have in common.</summary>
    private const double AlikeDated = 0.5;

    /// <summary>The same where one has no year, which leaves only the title to go by.</summary>
    private const double AlikeUndated = 0.6;

    /// <summary>The years two records may lie apart and still be one: the books date the same retold event a year apart.</summary>
    private const int YearsApart = 1;

    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "the", "a", "an", "of", "and", "in", "to", "for", "from", "with", "on", "at", "by", "is", "are", "be", "his",
        "her", "their", "its", "into", "over", "under", "as",
    };

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parenthesis();

    [GeneratedRegex(@"[a-z]+")]
    private static partial Regex Word();

    /// <summary>A title's words, lowercased, its parentheses and a leading "Reference:" dropped, a plural's s cut.</summary>
    private static HashSet<string> Words(string? title)
    {
        var text = Parenthesis().Replace((title ?? string.Empty).ToLowerInvariant(), " ");
        if (text.TrimStart().StartsWith("reference:", StringComparison.Ordinal))
        {
            text = text.TrimStart()["reference:".Length..];
        }

        return Word().Matches(text)
            .Select(m => m.Value)
            .Where(w => !Stopwords.Contains(w))
            .Select(w => w.Length > 3 && w.EndsWith('s') ? w[..^1] : w)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The pairs of records of different books, of one kind, whose titles share most of their words and whose years
    /// (where both have them) lie within a year of each other: one event or period told in two books, or split
    /// between them. Ids used twice are said as such and left out; so are the pairs the owner said are not one, and
    /// references, whose stubs in two books standing for one record are as they should be.
    /// </summary>
    public static IEnumerable<(EventRecord One, EventRecord Other)> ProbablyOne(EventStore events, int?[] books)
    {
        var distinct = new HashSet<(string, string)>();
        if (events.Meta[Distinct] is JsonArray pairs)
        {
            foreach (var pair in pairs.OfType<JsonArray>().Where(p => p.Count == 2))
            {
                if (pair[0] is JsonValue a && a.TryGetValue<string>(out var x) && pair[1] is JsonValue b && b.TryGetValue<string>(out var y))
                {
                    distinct.Add((x, y));
                    distinct.Add((y, x));
                }
            }
        }

        var candidates = events.Records
            .Select((record, index) => (Record: record, Book: books[index], Words: Words(record.Title)))
            .Where(c => c.Book is not null && c.Words.Count > 0 && c.Record.Type is not null and not Reference)
            .GroupBy(c => KindOf(c.Record.Type), StringComparer.Ordinal);
        foreach (var kind in candidates)
        {
            var list = kind.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                for (var j = i + 1; j < list.Count; j++)
                {
                    var (one, other) = (list[i], list[j]);
                    if (one.Book == other.Book || one.Record.Id == other.Record.Id || distinct.Contains((one.Record.Id, other.Record.Id)))
                    {
                        continue;
                    }

                    var shared = one.Words.Count(other.Words.Contains);
                    var alike = (double)shared / (one.Words.Count + other.Words.Count - shared);
                    var dated = one.Record.AmStart is not null && other.Record.AmStart is not null;
                    if (dated
                            ? alike >= AlikeDated && Near(one.Record, other.Record)
                            : alike >= AlikeUndated)
                    {
                        yield return (one.Record, other.Record);
                    }
                }
            }
        }
    }

    private static bool Near(EventRecord one, EventRecord other)
    {
        var (a, b) = (one.AmStart!.Value, one.AmEnd ?? one.AmStart.Value);
        var (c, d) = (other.AmStart!.Value, other.AmEnd ?? other.AmStart.Value);
        return a <= d + YearsApart && c <= b + YearsApart;
    }
}
