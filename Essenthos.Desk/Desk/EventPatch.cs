using System.Text.Json.Nodes;
using Essenthos.Core.Corpus;

namespace Essenthos.Core.Desk;

/// <param name="Field">As the JSON names it: <c>title</c>, <c>verses.start</c>, <c>chronology.assumptions</c>, <c>parent</c>.</param>
internal sealed record EventFieldChange(string Field, JsonNode? Before, JsonNode? After);

/// <param name="Change"><c>added</c>, <c>changed</c> or <c>removed</c>.</param>
/// <param name="Title">The record's title in the version that stays: the new one, or the stored one of a removal.</param>
/// <param name="Parent">The record's parent in that version, null at the top.</param>
/// <param name="Fields">Field by field what moved: every field of an addition or removal that holds something, the changed ones of a change.</param>
/// <param name="Key">The record's key (<see cref="EventChecks.KeyOf"/>), which the owner's acceptance names: references of different books may share an id.</param>
internal sealed record EventRecordChange(
    string Id,
    string Change,
    string? Title,
    string? Type,
    string? Parent,
    IReadOnlyList<EventFieldChange> Fields,
    string Key);

/// <summary>The children of one parent (or the top level, <see cref="Parent"/> empty) stand in another order, read over the records both versions keep there; each named by its key.</summary>
internal sealed record EventOrderChange(string Parent, IReadOnlyList<string> Before, IReadOnlyList<string> After);

/// <summary>What a new version changes against the stored one.</summary>
/// <param name="Meta">The descriptions (each book's as <c>books.genesis.title</c>, the store's own as <c>meta.…</c>, any other top-level key), field by field.</param>
/// <param name="Unchanged">Records both hold the same.</param>
internal sealed record EventDiff(
    IReadOnlyList<EventRecordChange> Records,
    IReadOnlyList<EventFieldChange> Meta,
    IReadOnlyList<EventOrderChange> Order,
    int Unchanged)
{
    public bool IsEmpty => Records.Count == 0 && Meta.Count == 0 && Order.Count == 0;
}

/// <summary>What the owner took of an uploaded version, record by record.</summary>
/// <param name="Records">The keys of the records whose addition, change or removal he accepted.</param>
/// <param name="Meta">Whether the file's new description replaces the stored one.</param>
/// <param name="Order">The parents (empty for the top level) whose new order of children he accepted.</param>
internal sealed record EventAcceptance(IReadOnlySet<string> Records, bool Meta, IReadOnlySet<string> Order);

/// <summary>
/// What a version speaks for: the books whose records it holds (null for every book), and whether it describes the
/// store itself. An upload of a model's file of Numbers speaks for Numbers alone, so the records of other books are
/// neither shown as removed nor taken away; the page's own edit and the store's export speak for everything they hold.
/// </summary>
internal sealed record EventScope(IReadOnlySet<int>? Books, bool Whole)
{
    public static EventScope All { get; } = new(null, true);

    public bool Covers(int? book) => Books is null || (book is { } known && Books.Contains(known));

    /// <summary>The slugs of the books whose descriptions the version may replace; null for every book.</summary>
    public IEnumerable<string>? Slugs => Books?.Order().Select(BookReferences.Slug);
}

internal sealed class EventMergeException(IReadOnlyList<string> problems)
    : Exception(string.Join(" ", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// The patch between two versions of the store: what an upload adds, changes and removes, field by field, and the
/// store the owner keeps when he accepts some of it. An upload speaks for the books it holds (<see cref="EventScope"/>):
/// a stored record of another book is never removed by it, though a record it holds with that record's id changes it.
/// </summary>
internal static class EventPatch
{
    public const string Added = "added";

    public const string Changed = "changed";

    public const string Removed = "removed";

    /// <summary>The key of the top level among the parents whose order moved.</summary>
    public const string Top = "";

    public static EventDiff Diff(EventStore before, EventStore after, EventScope? scope = null)
    {
        scope ??= EventScope.All;
        var stored = Index(before);
        var incoming = Index(after);
        var spoken = InScope(before, scope);
        var changes = new List<EventRecordChange>();
        var unchanged = 0;
        foreach (var (key, _, record) in incoming.Values)
        {
            if (!stored.TryGetValue(key, out var was))
            {
                changes.Add(new EventRecordChange(record.Id, Added, record.Title, record.Type, record.Parent,
                    [.. Fields(record).Where(f => Holds(f.Value)).Select(f => new EventFieldChange(f.Name, null, f.Value))], key));
                continue;
            }

            var moved = Fields(was.Record).Zip(Fields(record))
                .Where(pair => !JsonNode.DeepEquals(pair.First.Value, pair.Second.Value))
                .Select(pair => new EventFieldChange(pair.First.Name, pair.First.Value, pair.Second.Value))
                .ToList();
            if (moved.Count == 0)
            {
                unchanged++;
            }
            else
            {
                changes.Add(new EventRecordChange(record.Id, Changed, record.Title, record.Type, record.Parent, moved, key));
            }
        }

        foreach (var (key, _, record) in stored.Values.Where(e => !incoming.ContainsKey(e.Key) && spoken.Contains(e.Key)))
        {
            changes.Add(new EventRecordChange(record.Id, Removed, record.Title, record.Type, record.Parent,
                [.. Fields(record).Where(f => Holds(f.Value)).Select(f => new EventFieldChange(f.Name, f.Value, null))], key));
        }

        return new EventDiff(changes, MetaChanges(before, after, scope),
            OrderChanges(stored.Values.Where(e => spoken.Contains(e.Key)), incoming.Values), unchanged);
    }

    /// <summary>
    /// The store the owner keeps: each record as he chose it (the upload's where he accepted its addition or change, the
    /// stored one otherwise, none where he accepted its removal or declined its addition; a record of a book the
    /// upload does not speak for is never removed), every parent kept, and each parent's children in the order he
    /// chose. A record the other version alone places goes after the siblings that precede it there, or else before
    /// those that follow it, or else where its first verse falls among the rest.
    /// </summary>
    public static EventStore Merge(EventStore before, EventStore after, EventAcceptance accepted, EventScope? scope = null)
    {
        scope ??= EventScope.All;
        var stored = Index(before);
        var incoming = Index(after);
        var spoken = InScope(before, scope);
        var chosen = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var key in stored.Keys.Union(incoming.Keys))
        {
            var take = accepted.Records.Contains(key);
            switch (stored.TryGetValue(key, out var was), incoming.TryGetValue(key, out var now))
            {
                case (true, true):
                    chosen[key] = take ? now! : was!;
                    break;
                case (true, false) when !take || !spoken.Contains(key):
                    chosen[key] = was!;
                    break;
                case (false, true) when take:
                    chosen[key] = now!;
                    break;
            }
        }

        var problems = chosen.Values
            .Where(c => c.Parent is { } parent && !chosen.ContainsKey(parent))
            .Select(c => $"{c.Record.Id} would stay without its parent {c.Record.Parent}: keep the parent, or take {c.Record.Id} away with it.")
            .ToList();
        if (problems.Count > 0)
        {
            throw new EventMergeException(problems);
        }

        var storedChildren = Children(stored.Values);
        var incomingChildren = Children(incoming.Values);
        var children = chosen.Values
            .GroupBy(c => c.Parent ?? Top, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        List<string> Ordered(string parent)
        {
            var mine = children.GetValueOrDefault(parent) ?? [];
            var ids = mine.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
            var newOrder = accepted.Order.Contains(parent) || (parent != Top && !stored.ContainsKey(parent));
            var (primary, secondary) = newOrder
                ? (incomingChildren.GetValueOrDefault(parent) ?? [], storedChildren.GetValueOrDefault(parent) ?? [])
                : (storedChildren.GetValueOrDefault(parent) ?? [], incomingChildren.GetValueOrDefault(parent) ?? []);
            var order = primary.Where(ids.Contains).ToList();
            foreach (var source in new[] { secondary, primary })
            {
                for (var i = 0; i < source.Count; i++)
                {
                    var id = source[i];
                    if (!ids.Contains(id) || order.Contains(id))
                    {
                        continue;
                    }

                    order.Insert(Place(id, source, i, order), id);
                }
            }

            foreach (var key in mine.Select(c => c.Key).Where(key => !order.Contains(key)))
            {
                order.Add(key);
            }

            return order;
        }

        var records = new List<EventRecord>(chosen.Count);
        void Walk(string parent)
        {
            foreach (var key in Ordered(parent))
            {
                records.Add(chosen[key].Record);
                Walk(key);
            }
        }

        // Where a record goes among the siblings already placed: after those that precede it in its version, else
        // before those that follow it there, else by its first verse.
        int Place(string id, List<string> source, int at, List<string> order)
        {
            var preceding = source.Take(at).Select(sibling => order.IndexOf(sibling)).DefaultIfEmpty(-1).Max();
            if (preceding >= 0)
            {
                return preceding + 1;
            }

            var following = source.Skip(at + 1).Select(sibling => order.IndexOf(sibling)).Where(index => index >= 0).DefaultIfEmpty(-1).Min();
            if (following >= 0)
            {
                return following;
            }

            if (!EventChecks.TryRead(chosen[id].Record.VerseStart, out var verse, out _))
            {
                return order.Count;
            }

            var later = order.FindIndex(other => EventChecks.TryRead(chosen[other].Record.VerseStart, out var there, out _) && there > verse);
            return later < 0 ? order.Count : later;
        }

        Walk(Top);
        return accepted.Meta
            ? new EventStore(
                scope.Whole ? after.Meta.DeepClone().AsObject() : before.Meta.DeepClone().AsObject(),
                Described(before, after, scope),
                scope.Whole ? after.Root.DeepClone().AsObject() : before.Root.DeepClone().AsObject(),
                records)
            : new EventStore(before.Meta, before.Books, before.Root, records);
    }

    /// <summary>The books' descriptions after the owner took an upload's: those of the books it speaks for replaced by its own.</summary>
    private static JsonObject Described(EventStore before, EventStore after, EventScope scope)
    {
        if (scope.Slugs is not { } slugs)
        {
            return after.Books.DeepClone().AsObject();
        }

        var books = before.Books.DeepClone().AsObject();
        foreach (var slug in slugs)
        {
            if (after.Books[slug] is { } description)
            {
                books[slug] = description.DeepClone();
            }
        }

        return new JsonObject(books
            .OrderBy(b => BookReferences.ResolveOrdinal(b.Key) ?? int.MaxValue)
            .Select(b => KeyValuePair.Create(b.Key, b.Value?.DeepClone())));
    }

    /// <summary>The keys of the stored records of the books the version speaks for.</summary>
    private static HashSet<string> InScope(EventStore store, EventScope scope)
    {
        var books = EventChecks.BooksOf(store.Records);
        return store.Records
            .Select((record, index) => (Key: EventChecks.KeyOf(record, books[index]), Book: books[index]))
            .Where(r => scope.Covers(r.Book))
            .Select(r => r.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <param name="Parent">The parent's key: that of the nearest record before it with the parent's id.</param>
    private sealed record Entry(string Key, string? Parent, EventRecord Record);

    /// <summary>
    /// Each record by its key, in the version's order; where a key is used twice, its first record (the check refuses
    /// such a store).
    /// </summary>
    private static Dictionary<string, Entry> Index(EventStore store)
    {
        var keys = EventChecks.KeysOf(store.Records);
        var latest = new Dictionary<string, string>(StringComparer.Ordinal);
        var byKey = new Dictionary<string, Entry>(StringComparer.Ordinal);
        for (var index = 0; index < store.Records.Count; index++)
        {
            var record = store.Records[index];
            var parent = record.Parent is { } id ? latest.GetValueOrDefault(id) ?? id : null;
            byKey.TryAdd(keys[index], new Entry(keys[index], parent, record));
            latest[record.Id] = keys[index];
        }

        return byKey;
    }

    private static Dictionary<string, List<string>> Children(IEnumerable<Entry> entries) =>
        entries.GroupBy(e => e.Parent ?? Top, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Key).ToList(), StringComparer.Ordinal);

    private static List<EventOrderChange> OrderChanges(IEnumerable<Entry> stored, IEnumerable<Entry> incoming)
    {
        var before = Children(stored);
        var after = Children(incoming);
        var changes = new List<EventOrderChange>();
        foreach (var (parent, was) in before)
        {
            if (!after.TryGetValue(parent, out var now))
            {
                continue;
            }

            var kept = was.Intersect(now, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            if (!was.Where(kept.Contains).SequenceEqual(now.Where(kept.Contains), StringComparer.Ordinal))
            {
                changes.Add(new EventOrderChange(parent, was, now));
            }
        }

        return changes;
    }

    private static List<EventFieldChange> MetaChanges(EventStore before, EventStore after, EventScope scope)
    {
        var changes = new List<EventFieldChange>();
        var parts = new List<(string Prefix, JsonObject Was, JsonObject Now)>();
        if (scope.Whole)
        {
            parts.Add(("meta.", before.Meta, after.Meta));
            parts.Add((string.Empty, before.Root, after.Root));
        }

        var slugs = scope.Slugs ?? before.Books.Select(b => b.Key).Union(after.Books.Select(b => b.Key))
            .OrderBy(slug => BookReferences.ResolveOrdinal(slug) ?? int.MaxValue);
        foreach (var slug in slugs)
        {
            if (scope.Books is not null && after.Books[slug] is null)
            {
                continue;
            }

            parts.Add(($"books.{slug}.", before.Books[slug] as JsonObject ?? [], after.Books[slug] as JsonObject ?? []));
        }

        foreach (var (prefix, was, now) in parts)
        {
            foreach (var key in was.Select(p => p.Key).Union(now.Select(p => p.Key)))
            {
                var (from, to) = (was[key], now[key]);
                if (!JsonNode.DeepEquals(from, to) || was.ContainsKey(key) != now.ContainsKey(key))
                {
                    changes.Add(new EventFieldChange(prefix + key, from?.DeepClone(), to?.DeepClone()));
                }
            }
        }

        return changes;
    }

    private static bool Holds(JsonNode? value) => value switch
    {
        null => false,
        JsonArray array => array.Count > 0,
        JsonValue text when text.TryGetValue<string>(out var s) => s.Length > 0,
        _ => true,
    };

    /// <summary>Every field of a record as the patch compares it, in the schema's order.</summary>
    public static IEnumerable<(string Name, JsonNode? Value)> Fields(EventRecord record)
    {
        yield return ("parent", record.Parent);
        yield return ("type", record.Type);
        yield return ("title", record.Title);
        yield return ("summary", record.Summary);
        yield return ("verses.start", record.VerseStart);
        yield return ("verses.end", record.VerseEnd);
        yield return ("importance", record.Importance);
        yield return ("importanceRationale", record.ImportanceRationale);
        yield return ("chronology.amStart", record.AmStart);
        yield return ("chronology.amEnd", record.AmEnd);
        yield return ("chronology.precision", record.Precision);
        yield return ("chronology.assumptions", Strings(record.Assumptions));
        yield return ("location.name", record.LocationName);
        yield return ("location.verse", record.LocationVerse);
        yield return ("participants", Strings(record.Participants));
        yield return ("quotes", EventFiles.Record(record)["quotes"]!.DeepClone());
        yield return ("crossReferences", Strings(record.CrossReferences));
        yield return ("confidence", record.Confidence);
        yield return ("disputes", Strings(record.Disputes));
        var extra = record.Extra is null ? null : JsonNode.Parse(record.Extra)!.AsObject();
        yield return (EventFiles.TargetKey, extra?[EventFiles.TargetKey]?.DeepClone());
        yield return (EventFiles.TargetRationaleKey, extra?[EventFiles.TargetRationaleKey]?.DeepClone());
        extra?.Remove(EventFiles.TargetKey);
        extra?.Remove(EventFiles.TargetRationaleKey);
        yield return ("extra", extra is null || extra.Count == 0 ? null : extra);
    }

    private static JsonArray Strings(IEnumerable<string> items) => new([.. items.Select(item => (JsonNode?)JsonValue.Create(item))]);
}
