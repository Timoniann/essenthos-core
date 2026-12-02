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
internal sealed record EventIssue(string? Record, string Field, string Code, string Severity, string? Detail);

/// <summary>Where a record's verses lie in its book, in the numbering its file is written in, for the page's verse text and coverage.</summary>
internal sealed record EventSpan(string Id, int StartChapter, int StartVerse, int EndChapter, int EndVerse);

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
/// What is wrong or doubtful in a book of events before it is saved: ids missing or used twice (which stop the save,
/// since a child names its parent by id), and, said but saved, verses that cannot be read or are not in the book, a
/// start after its end, a child outside its parent's verses, years in the wrong order, an importance outside 1-20, a
/// kind or confidence the schema does not know, a cross reference to no record of the book.
/// </summary>
internal static partial class EventChecks
{
    public const string Error = "error";

    public const string Warning = "warning";

    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal)
    {
        "event", "period", "genealogy-note", "reference",
    };

    public static readonly IReadOnlySet<string> Confidences = new HashSet<string>(StringComparer.Ordinal) { "high", "medium", "low" };

    public const int MostImportant = 1;

    public const int LeastImportant = 20;

    [GeneratedRegex(@"^\s*(?<book>.+?)\s+(?<chapter>\d+):(?<verse>\d+)(?:\s*[-–]\s*(?:(?<chapter2>\d+):)?(?<verse2>\d+))?\s*$")]
    private static partial Regex ReferencePattern();

    /// <summary>A reference as the files write it, <c>Genesis 1:1</c>, or a run of verses, <c>Genesis 1:1-3</c> or <c>Genesis 1:31-2:3</c>.</summary>
    public static bool TryRead(string? reference, out EventVerse start, out EventVerse end)
    {
        start = end = default;
        if (reference is null || ReferencePattern().Match(reference) is not { Success: true } match
            || BookReferences.ResolveOrdinal(match.Groups["book"].Value) is not { } book)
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

    /// <summary>The book most of the records' first verses are in, or null where none can be read.</summary>
    public static int? BookOf(EventBook events) =>
        events.Records
            .Select(record => TryRead(record.VerseStart, out var start, out _) ? start.Book : (int?)null)
            .OfType<int>()
            .GroupBy(book => book)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => (int?)g.Key)
            .FirstOrDefault();

    public static (IReadOnlyList<EventIssue> Issues, IReadOnlyList<EventSpan> Spans) Check(
        EventBook events, int book, IReadOnlyList<int>? chapters)
    {
        var issues = new List<EventIssue>();
        var spans = new Dictionary<string, (EventVerse Start, EventVerse End)>(StringComparer.Ordinal);
        var counts = events.Records.GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        void Say(EventRecord record, string field, string code, string? detail = null, string severity = Warning) =>
            issues.Add(new EventIssue(record.Id.Length == 0 ? null : record.Id, field, code, severity, detail));

        // A verse the reference names, said wrong where it cannot be read, is in another book, or is not in the book.
        bool Verse(EventRecord record, string field, string? reference, out EventVerse start, out EventVerse end)
        {
            if (!TryRead(reference, out start, out end))
            {
                Say(record, field, "verse-unreadable", reference);
                return false;
            }

            if (start.Book != book || end.Book != book)
            {
                Say(record, field, "verse-other-book", reference);
                return false;
            }

            if (chapters is not null && (!There(start, chapters) || !There(end, chapters)))
            {
                Say(record, field, "verse-not-there", reference);
                return false;
            }

            return true;
        }

        foreach (var record in events.Records)
        {
            if (record.Id.Trim().Length == 0)
            {
                Say(record, "id", "id-empty", null, Error);
            }
            else if (counts[record.Id] > 1)
            {
                Say(record, "id", "id-duplicate", record.Id, Error);
            }

            if (record.Type is null || !Types.Contains(record.Type))
            {
                Say(record, "type", "type-unknown", record.Type);
            }

            if (string.IsNullOrWhiteSpace(record.Title))
            {
                Say(record, "title", "title-empty");
            }

            var hasStart = record.VerseStart is not null;
            var hasEnd = record.VerseEnd is not null;
            EventVerse first = default, last = default;
            var startRead = hasStart && Verse(record, "verses.start", record.VerseStart, out first, out _);
            var endRead = hasEnd && Verse(record, "verses.end", record.VerseEnd, out _, out last);
            if (!hasStart)
            {
                Say(record, "verses.start", "verse-missing");
            }

            if (!hasEnd)
            {
                Say(record, "verses.end", "verse-missing");
            }

            if (startRead && endRead && first > last)
            {
                Say(record, "verses.end", "verse-order", $"{record.VerseStart} > {record.VerseEnd}");
            }
            else if (startRead)
            {
                spans[record.Id] = (first, endRead ? last : first);
            }

            if (record.LocationVerse is not null)
            {
                Verse(record, "location.verse", record.LocationVerse, out _, out _);
            }

            for (var i = 0; i < record.Quotes.Count; i++)
            {
                if (record.Quotes[i].Ref is { } reference)
                {
                    Verse(record, $"quotes.{i}.ref", reference, out _, out _);
                }
            }

            if (record.AmStart is { } from && record.AmEnd is { } to && from > to)
            {
                Say(record, "chronology.amEnd", "am-order", $"{from} > {to}");
            }

            if (record.Importance is { } importance && importance is < MostImportant or > LeastImportant)
            {
                Say(record, "importance", "importance-range", importance.ToString(CultureInfo.InvariantCulture));
            }

            if (record.Confidence is { } confidence && !Confidences.Contains(confidence))
            {
                Say(record, "confidence", "confidence-unknown", confidence);
            }

            foreach (var target in record.CrossReferences)
            {
                if (target == record.Id)
                {
                    Say(record, "crossReferences", "crossref-self", target);
                }
                else if (!counts.ContainsKey(target))
                {
                    Say(record, "crossReferences", "crossref-unknown", target);
                }
            }
        }

        // A child's verses within its parent's.
        foreach (var record in events.Records)
        {
            if (record.Parent is { } parent && spans.TryGetValue(record.Id, out var child) && spans.TryGetValue(parent, out var outer)
                && (child.Start < outer.Start || child.End > outer.End))
            {
                Say(record, "verses.start", "outside-parent", parent);
            }
        }

        var shown = events.Records
            .Where(record => spans.ContainsKey(record.Id))
            .DistinctBy(record => record.Id)
            .Select(record =>
            {
                var (start, end) = spans[record.Id];
                return new EventSpan(record.Id, start.Chapter, start.Verse, end.Chapter, end.Verse);
            })
            .ToList();
        return (issues, shown);
    }

    private static bool There(EventVerse verse, IReadOnlyList<int> chapters) =>
        verse.Chapter >= 1 && verse.Chapter <= chapters.Count && verse.Verse >= 1 && verse.Verse <= chapters[verse.Chapter - 1];
}
