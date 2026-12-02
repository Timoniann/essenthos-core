using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Essenthos.Core.Corpus;

namespace Essenthos.Core.Desk;

/// <summary>One line of a cross-reference map: which record of another book a book's reference stub stands for.</summary>
/// <param name="Stub">The stub's id (<c>stubId</c>), usually <c>ref-…</c>.</param>
/// <param name="File">The book file it is in (<c>inFile</c>), as the map names it.</param>
/// <param name="Book">That file's book, where it can be read from the name.</param>
/// <param name="Status"><c>resolved-candidate</c> where the map names a target, <c>no-target</c> where none exists yet.</param>
/// <param name="Mentioned">The records of the stub's book that mention it (<c>mentionedAtVerses[].recordId</c>).</param>
/// <param name="Target">The record it stands for (<c>candidateTarget.recordId</c>).</param>
/// <param name="Reason">Why there is no target, where the map says (<c>reason</c>), or its note on the entry (<c>note</c>).</param>
internal sealed record EventMapEntry(
    string Stub,
    string? File,
    int? Book,
    string? Status,
    IReadOnlyList<string> Mentioned,
    string? Topic,
    string? Target,
    string? Rationale,
    string? Reason);

/// <summary>What applying one entry did.</summary>
/// <param name="Applied">
/// <c>target</c> (set on the stub), <c>crossReferences</c> (the book holds no such stub, so the target was added to the
/// cross references of the records that mention it), <c>same</c> (the store says so already), <c>unresolved</c> (the
/// map names no target), <c>not-found</c> (the store holds neither the stub nor a record that mentions it).
/// </param>
/// <param name="Records">The ids of the records it changed, or would have.</param>
internal sealed record EventMapOutcome(
    string Stub,
    string? Book,
    string? Status,
    string? Target,
    string Applied,
    IReadOnlyList<string> Records,
    string? Reason);

/// <param name="Name">The map's own name (<c>meta.name</c>).</param>
internal sealed record EventMapView(string? Name, int Entries, IReadOnlyList<EventMapOutcome> Outcomes);

/// <summary>
/// A cross-reference map: a sidecar the model writes beside the books' files, saying for each reference stub of a book
/// (a record of type <c>reference</c>, named in other records' <c>crossReferences</c>) which record of another book it
/// stands for. Applying it sets that record's id as the stub's <c>target</c> and the map's rationale as its
/// <c>targetRationale</c>; where the book holds no such stub (a joint the map adds), the target goes into the cross
/// references of the records that mention it instead. Entries with no target leave the stub as it is.
/// </summary>
internal static partial class EventMaps
{
    public const string Resolved = "resolved-candidate";

    public const string Applied = "target";

    public const string Joined = "crossReferences";

    public const string Same = "same";

    public const string Unresolved = "unresolved";

    public const string NotFound = "not-found";

    [GeneratedRegex(@"(-events-periods)?(\.[a-z0-9_]+)*\.json$", RegexOptions.IgnoreCase)]
    private static partial Regex FileSuffix();

    /// <summary>Whether a file is a cross-reference map rather than an events file.</summary>
    public static bool Is(JsonNode? root) => root is JsonObject file && file["entries"] is JsonArray && file["records"] is null;

    /// <summary>The book a map's file name stands for: <c>1samuel-events-periods.json</c> is 1 Samuel.</summary>
    public static int? BookOfFile(string? file) =>
        file is null ? null : EventFiles.ResolveBook(FileSuffix().Replace(Path.GetFileName(file.Trim()), string.Empty));

    public static (JsonObject Meta, IReadOnlyList<EventMapEntry> Entries) Read(JsonNode? root)
    {
        if (root is not JsonObject file || file["entries"] is not JsonArray entries)
        {
            throw new EventFormatException("The file is not a cross-reference map: it has no entries list.");
        }

        var meta = file["meta"] as JsonObject ?? new JsonObject();
        var read = new List<EventMapEntry>();
        for (var index = 0; index < entries.Count; index++)
        {
            var at = $"entries[{index}]";
            if (entries[index] is not JsonObject entry)
            {
                throw new EventFormatException($"{at} is not an object.");
            }

            var stub = Text(entry, "stubId", at) ?? throw new EventFormatException($"{at} names no stubId.");
            var named = $"the entry for {stub}";
            var inFile = Text(entry, "inFile", named);
            var mentioned = new List<string>();
            if (entry["mentionedAtVerses"] is JsonArray mentions)
            {
                foreach (var mention in mentions.OfType<JsonObject>())
                {
                    if (Text(mention, "recordId", named) is { } id)
                    {
                        mentioned.Add(id);
                    }
                }
            }

            var candidate = entry["candidateTarget"] as JsonObject;
            read.Add(new EventMapEntry(
                stub,
                inFile,
                BookOfFile(inFile),
                Text(entry, "status", named),
                mentioned,
                Text(entry, "topic", named),
                candidate is null ? null : Text(candidate, "recordId", named),
                candidate is null ? null : Text(candidate, "rationale", named),
                Text(entry, "reason", named) ?? Text(entry, "note", named)));
        }

        return (meta, read);
    }

    private static string? Text(JsonObject owner, string key, string where) => owner[key] switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => throw new EventFormatException($"The {key} of {where} is not text."),
    };

    /// <summary>The store as the map would leave it, and what each entry did.</summary>
    public static (EventStore After, IReadOnlyList<EventMapOutcome> Outcomes) Apply(EventStore store, IReadOnlyList<EventMapEntry> entries)
    {
        var records = store.Records.ToList();
        var books = EventChecks.BooksOf(records);
        var outcomes = new List<EventMapOutcome>();
        string? Slug(int? book) => book is { } known ? BookReferences.Slug(known) : null;

        // The records of the book with the id: one book's where the map says which, else every record with it.
        List<int> Find(string id, int? book) =>
            [.. Enumerable.Range(0, records.Count).Where(i => records[i].Id == id && (book is null || books[i] == book))];

        foreach (var entry in entries)
        {
            EventMapOutcome Said(string applied, IReadOnlyList<string> changed, string? reason = null) =>
                new(entry.Stub, Slug(entry.Book), entry.Status, entry.Target, applied, changed, reason ?? entry.Reason);

            if (entry.Status != Resolved || string.IsNullOrWhiteSpace(entry.Target))
            {
                outcomes.Add(Said(Unresolved, []));
                continue;
            }

            var stubs = Find(entry.Stub, entry.Book);
            if (stubs.Count > 0)
            {
                var changed = new List<string>();
                foreach (var at in stubs)
                {
                    var record = records[at];
                    if (record.Target == entry.Target && record.TargetRationale == entry.Rationale)
                    {
                        continue;
                    }

                    records[at] = record.WithExtra((EventFiles.TargetKey, entry.Target), (EventFiles.TargetRationaleKey, entry.Rationale));
                    changed.Add(record.Id);
                }

                outcomes.Add(Said(changed.Count > 0 ? Applied : Same, [entry.Stub]));
                continue;
            }

            var mentioning = entry.Mentioned.SelectMany(id => Find(id, entry.Book)).Distinct().ToList();
            if (mentioning.Count == 0)
            {
                outcomes.Add(Said(NotFound, entry.Mentioned));
                continue;
            }

            var joined = new List<string>();
            foreach (var at in mentioning)
            {
                var record = records[at];
                if (!record.CrossReferences.Contains(entry.Target, StringComparer.Ordinal))
                {
                    records[at] = record with { CrossReferences = [.. record.CrossReferences, entry.Target] };
                    joined.Add(record.Id);
                }
            }

            outcomes.Add(Said(joined.Count > 0 ? Joined : Same, [.. mentioning.Select(i => records[i].Id)]));
        }

        return (store with { Records = records }, outcomes);
    }
}
