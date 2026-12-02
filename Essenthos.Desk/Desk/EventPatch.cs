using System.Text.Json.Nodes;

namespace Essenthos.Core.Desk;

/// <param name="Field">As the JSON names it: <c>title</c>, <c>verses.start</c>, <c>chronology.assumptions</c>, <c>parent</c>.</param>
internal sealed record EventFieldChange(string Field, JsonNode? Before, JsonNode? After);

/// <param name="Change"><c>added</c>, <c>changed</c> or <c>removed</c>.</param>
/// <param name="Title">The record's title in the version that stays: the new one, or the stored one of a removal.</param>
/// <param name="Parent">The record's parent in that version, null at the top.</param>
/// <param name="Fields">Field by field what moved: every field of an addition or removal that holds something, the changed ones of a change.</param>
internal sealed record EventRecordChange(
    string Id,
    string Change,
    string? Title,
    string? Type,
    string? Parent,
    IReadOnlyList<EventFieldChange> Fields);

/// <summary>The children of one parent (or the top level, <see cref="Parent"/> empty) stand in another order, read over the records both versions keep there.</summary>
internal sealed record EventOrderChange(string Parent, IReadOnlyList<string> Before, IReadOnlyList<string> After);

/// <summary>What a new version of a book changes against the stored one.</summary>
/// <param name="Meta">The file's description (<c>meta</c> and any other top-level key), field by field.</param>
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
/// <param name="Records">The ids whose addition, change or removal he accepted.</param>
/// <param name="Meta">Whether the file's new description replaces the stored one.</param>
/// <param name="Order">The parents (empty for the top level) whose new order of children he accepted.</param>
internal sealed record EventAcceptance(IReadOnlySet<string> Records, bool Meta, IReadOnlySet<string> Order);

internal sealed class EventMergeException(IReadOnlyList<string> problems)
    : Exception(string.Join(" ", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// The patch between two versions of a book: what an upload adds, changes and removes, field by field, and the book
/// the owner keeps when he accepts some of it.
/// </summary>
internal static class EventPatch
{
    public const string Added = "added";

    public const string Changed = "changed";

    public const string Removed = "removed";

    /// <summary>The key of the top level among the parents whose order moved.</summary>
    public const string Top = "";

    public static EventDiff Diff(EventBook before, EventBook after)
    {
        var stored = First(before);
        var incoming = First(after);
        var changes = new List<EventRecordChange>();
        var unchanged = 0;
        foreach (var record in incoming.Values)
        {
            if (!stored.TryGetValue(record.Id, out var was))
            {
                changes.Add(new EventRecordChange(record.Id, Added, record.Title, record.Type, record.Parent,
                    [.. Fields(record).Where(f => Holds(f.Value)).Select(f => new EventFieldChange(f.Name, null, f.Value))]));
                continue;
            }

            var moved = Fields(was).Zip(Fields(record))
                .Where(pair => !JsonNode.DeepEquals(pair.First.Value, pair.Second.Value))
                .Select(pair => new EventFieldChange(pair.First.Name, pair.First.Value, pair.Second.Value))
                .ToList();
            if (moved.Count == 0)
            {
                unchanged++;
            }
            else
            {
                changes.Add(new EventRecordChange(record.Id, Changed, record.Title, record.Type, record.Parent, moved));
            }
        }

        foreach (var record in stored.Values.Where(r => !incoming.ContainsKey(r.Id)))
        {
            changes.Add(new EventRecordChange(record.Id, Removed, record.Title, record.Type, record.Parent,
                [.. Fields(record).Where(f => Holds(f.Value)).Select(f => new EventFieldChange(f.Name, f.Value, null))]));
        }

        return new EventDiff(changes, MetaChanges(before, after), OrderChanges(stored, incoming), unchanged);
    }

    /// <summary>
    /// The book the owner keeps: each record as he chose it (the upload's where he accepted its addition or change, the
    /// stored one otherwise, none where he accepted its removal or declined its addition), every parent kept, and each
    /// parent's children in the order he chose; a child the other version alone places goes after every sibling that
    /// precedes it there.
    /// </summary>
    public static EventBook Merge(EventBook before, EventBook after, EventAcceptance accepted)
    {
        var stored = First(before);
        var incoming = First(after);
        var chosen = new Dictionary<string, (EventRecord Record, bool New)>(StringComparer.Ordinal);
        foreach (var id in stored.Keys.Union(incoming.Keys))
        {
            var take = accepted.Records.Contains(id);
            switch (stored.TryGetValue(id, out var was), incoming.TryGetValue(id, out var now))
            {
                case (true, true):
                    chosen[id] = take ? (now!, true) : (was!, false);
                    break;
                case (true, false) when !take:
                    chosen[id] = (was!, false);
                    break;
                case (false, true) when take:
                    chosen[id] = (now!, true);
                    break;
            }
        }

        var problems = chosen.Values
            .Where(c => c.Record.Parent is { } parent && !chosen.ContainsKey(parent))
            .Select(c => $"{c.Record.Id} would stay without its parent {c.Record.Parent}: keep the parent, or take {c.Record.Id} away with it.")
            .ToList();
        if (problems.Count > 0)
        {
            throw new EventMergeException(problems);
        }

        var storedChildren = Children(before.Records.Where(r => stored[r.Id] == r));
        var incomingChildren = Children(after.Records.Where(r => incoming[r.Id] == r));
        var children = chosen.Values
            .GroupBy(c => c.Record.Parent ?? Top, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        List<string> Ordered(string parent)
        {
            var mine = children.GetValueOrDefault(parent) ?? [];
            var ids = mine.Select(c => c.Record.Id).ToHashSet(StringComparer.Ordinal);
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

                    var after = source.Take(i).Select(sibling => order.IndexOf(sibling)).DefaultIfEmpty(-1).Max();
                    order.Insert(after + 1, id);
                }
            }

            foreach (var id in mine.Select(c => c.Record.Id).Where(id => !order.Contains(id)))
            {
                order.Add(id);
            }

            return order;
        }

        var records = new List<EventRecord>(chosen.Count);
        void Walk(string parent)
        {
            foreach (var id in Ordered(parent))
            {
                records.Add(chosen[id].Record);
                Walk(id);
            }
        }

        Walk(Top);
        return accepted.Meta ? new EventBook(after.Meta, after.Root, records) : new EventBook(before.Meta, before.Root, records);
    }

    /// <summary>Each record by its id; where an id is used twice, its first record (the check refuses such a book).</summary>
    private static Dictionary<string, EventRecord> First(EventBook book)
    {
        var byId = new Dictionary<string, EventRecord>(StringComparer.Ordinal);
        foreach (var record in book.Records)
        {
            byId.TryAdd(record.Id, record);
        }

        return byId;
    }

    private static Dictionary<string, List<string>> Children(IEnumerable<EventRecord> records) =>
        records.GroupBy(r => r.Parent ?? Top, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Id).ToList(), StringComparer.Ordinal);

    private static List<EventOrderChange> OrderChanges(Dictionary<string, EventRecord> stored, Dictionary<string, EventRecord> incoming)
    {
        var before = Children(stored.Values);
        var after = Children(incoming.Values);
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

    private static List<EventFieldChange> MetaChanges(EventBook before, EventBook after)
    {
        var changes = new List<EventFieldChange>();
        foreach (var (prefix, was, now) in new[] { ("meta.", before.Meta, after.Meta), (string.Empty, before.Root, after.Root) })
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
        yield return ("extra", record.Extra is null ? null : JsonNode.Parse(record.Extra));
    }

    private static JsonArray Strings(IEnumerable<string> items) => new([.. items.Select(item => (JsonNode?)JsonValue.Create(item))]);
}
