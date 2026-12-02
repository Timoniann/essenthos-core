using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Essenthos.Core.Corpus;
using Essenthos.Core.Products;
using Essenthos.Core.Products.Essx;

namespace Essenthos.Core.Desk;

/// <summary>A book the store's records reach, with what the page needs to show it.</summary>
/// <param name="Records">The records whose first verse (or whose parent's) is in the book.</param>
/// <param name="Numbering">The text whose numbering the book's references are written in (<see cref="EventNumbering"/>).</param>
/// <param name="Chapters">The last verse of each chapter in that numbering; null where the build store has no verse list.</param>
/// <param name="Described">Whether the store keeps a description of the book (the meta of the file it came from).</param>
internal sealed record EventBookInfo(
    string Book,
    string Name,
    int Ordinal,
    long Records,
    string? Numbering,
    IReadOnlyList<int>? Chapters,
    bool Described);

/// <summary>A book's file of the first version, one per book, waiting to be merged into the store.</summary>
/// <param name="Path">Relative to the corpus folder.</param>
internal sealed record EventPerBookFile(string Book, string Name, int Ordinal, long Records, long Bytes, string Path);

/// <param name="Diff">What the version checked changes against the stored one; null where nothing was compared.</param>
internal sealed record EventCheckView(IReadOnlyList<EventIssue> Issues, IReadOnlyList<EventSpan> Spans, EventDiff? Diff);

/// <param name="Path">Relative to the corpus folder.</param>
/// <param name="Sha256">The stored file's hash, which a save names so that it never overwrites a version it did not see.</param>
internal sealed record EventFileView(string Path, long Bytes, string Sha256, string Saved, int Versions);

/// <param name="Document">The store in the JSON schema, children nested, books described; null where nothing is stored yet.</param>
/// <param name="Books">Every book the records reach or the store describes, in canonical order.</param>
/// <param name="PerBook">Books' files of the first version still in the folder, which <c>POST /events/merge-books</c> merges.</param>
/// <param name="Folder">Where the store is kept, relative to the corpus folder.</param>
internal sealed record EventStoreView(
    JsonNode? Document,
    IReadOnlyList<EventBookInfo> Books,
    EventCheckView Check,
    EventFileView? File,
    IReadOnlyList<EventPerBookFile> PerBook,
    string Folder);

internal sealed record EventDocumentRequest(JsonNode? Document);

/// <param name="BaseSha">The stored file's hash when the page read it, or null where nothing was stored.</param>
internal sealed record EventSaveRequest(JsonNode? Document, string? Note, string? BaseSha);

/// <param name="Document">The uploaded file as it came.</param>
/// <param name="Book">The book the owner named for a file whose records name none.</param>
/// <param name="Accept">The records whose addition, change or removal the owner took.</param>
/// <param name="Meta">Whether the file's descriptions replace the stored ones.</param>
/// <param name="Order">The parents (empty for the top level) whose new order of children he took.</param>
internal sealed record EventApplyRequest(
    JsonNode? Document,
    string? Book,
    IReadOnlyList<string>? Accept,
    bool Meta,
    IReadOnlyList<string>? Order,
    string? Note,
    string? BaseSha);

internal sealed record EventMergeRequest(string? Note);

/// <param name="Books">The books the upload speaks for: its records' books, and those an export describes.</param>
/// <param name="Detected">Whether the books were read from the records' verses rather than named.</param>
/// <param name="Stored">Whether the store exists already, so that the upload is a patch and not the first version.</param>
/// <param name="BaseSha">The stored file's hash, for the apply.</param>
/// <param name="Whole">Whether the upload is the store's own export, which describes the store as well as its books.</param>
/// <param name="Map">What a cross-reference map does entry by entry; null for an events file.</param>
internal sealed record EventPatchView(
    IReadOnlyList<EventBookInfo> Books,
    bool Detected,
    bool Stored,
    string? BaseSha,
    int Records,
    bool Whole,
    EventCheckView Check,
    EventMapView? Map = null);

internal sealed record EventRefusal(string Problem, IReadOnlyList<EventIssue> Issues);

/// <summary>
/// The owner's events, periods and genealogy notes of every book in one ESSX file, <c>events/events.essx</c> under
/// the corpus folder: out of git (the backup mirrors the folder whole), read and written only through this page.
///
/// <para>
/// He uploads a model's JSON of a book (or of several, or the store's own export) as a patch, sees what it adds,
/// changes and removes among the records of the books it holds, and keeps what he accepts; he edits every field of
/// every record. Each save writes the store whole (beside it first, then moved over), keeps the version it replaces
/// under <c>events/history/events/</c>, and appends one line to the owner's change log (<c>section: events</c>) saying
/// which records it added, changed and removed. Nothing waits on it yet: no load reads the store until the step that
/// makes it the corpus's own events is written.
/// </para>
/// <para>
/// The first version kept one file per book (<c>events/&lt;book&gt;.essx</c>). <see cref="MergeBooks"/> reads them all
/// into the store once, ids as they were, and moves each into <c>events/history/&lt;book&gt;/</c> as the version the
/// store replaced. Ids two books share and records two books probably both tell are not merged: the checks name them
/// on the page, and the store refuses uploads until no id is shared. References are the exception: a model writes the
/// stub of a record of another book once in each book that mentions it, so stubs of different books may share an id,
/// and a record is told apart by its key (<see cref="EventChecks.KeyOf"/>).
/// </para>
/// <para>
/// A cross-reference map (<see cref="EventMaps"/>) uploads on the same page and is previewed and kept like a patch: it
/// gives stubs their <c>target</c>, and is logged as <c>action: map</c>.
/// </para>
/// </summary>
internal sealed class EventBoard(DeskPaths paths, ChangeLog log, EventVerses verses)
{
    public const string Section = "events";

    public const string FolderName = "events";

    /// <summary>The earlier versions kept of the store.</summary>
    public const int KeptVersions = 50;

    /// <summary>A log line names each changed field's values while the changes stay this small, and only the fields beyond.</summary>
    private const int LoggedValues = 8000;

    /// <summary>The key under which a model's file's other top-level keys are kept in its book's description.</summary>
    public const string FileKeys = EventFiles.FileKeys;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Folder => Path.Combine(paths.Resources, ProductStore.EssenthosFolder, FolderName);

    public string StorePath => Path.Combine(Folder, $"{EventFiles.StoreName}.essx");

    private string Target => $"{FolderName}/{EventFiles.StoreName}";

    private string History(string name) => Path.Combine(Folder, "history", name);

    public static (string Slug, int Ordinal)? Book(string? book) =>
        EventFiles.ResolveBook(book) is { } ordinal ? (BookReferences.Slug(ordinal), ordinal) : null;

    public EventStoreView Read()
    {
        var stored = Stored();
        var (issues, spans) = stored is null ? ([], []) : Inspect(stored);
        return new EventStoreView(stored is null ? null : EventFiles.ToJson(stored), Books(stored ?? EventStore.Empty),
            new EventCheckView(issues, spans, null), FileView(), PerBookFiles(),
            $"{ProductStore.EssenthosFolder}/{FolderName}");
    }

    /// <summary>What a version of the store would be: its problems, where its records' verses lie, what it changes against the stored one.</summary>
    public EventCheckView Check(EventStore events)
    {
        var (issues, spans) = Inspect(events);
        return new EventCheckView(issues, spans, EventPatch.Diff(Stored() ?? EventStore.Empty, events));
    }

    private sealed record BookNumbering(string? Text, string? Unknown, IReadOnlyList<int>? Chapters);

    /// <summary>
    /// The numbering a book's references are written in, and its chapters' verse counts: what its description says
    /// (<c>versification</c>), else what the store's own says, else the original's.
    /// </summary>
    private BookNumbering Numbering(EventStore events, int ordinal)
    {
        var description = events.Books[BookReferences.Slug(ordinal)] as JsonObject;
        var meta = description?.ContainsKey(EventNumbering.Key) == true ? description : events.Meta;
        var (text, unknown) = EventNumbering.Of(meta, ordinal, verses.Has);
        return new BookNumbering(text, unknown, verses.Chapters(text, ordinal));
    }

    private (IReadOnlyList<EventIssue> Issues, IReadOnlyList<EventSpan> Spans) Inspect(EventStore events)
    {
        var numberings = new Dictionary<int, BookNumbering>();
        BookNumbering Of(int ordinal) =>
            numberings.TryGetValue(ordinal, out var known) ? known : numberings[ordinal] = Numbering(events, ordinal);

        var (issues, spans) = EventChecks.Check(events, ordinal => Of(ordinal).Chapters);
        var unknown = Reached(events)
            .Select(ordinal => (Ordinal: ordinal, Numbering: Of(ordinal)))
            .Where(b => b.Numbering.Unknown is not null)
            .Select(b => new EventIssue(null, $"books.{BookReferences.Slug(b.Ordinal)}.{EventNumbering.Key}", "versification-unknown",
                EventChecks.Warning, b.Numbering.Unknown))
            .ToList();
        return ([.. unknown, .. issues], spans);
    }

    /// <summary>The books a version's records reach (by either end of their verses) or it describes, in canonical order.</summary>
    private static IReadOnlyList<int> Reached(EventStore events)
    {
        var reached = new SortedSet<int>();
        foreach (var record in events.Records)
        {
            foreach (var reference in new[] { record.VerseStart, record.VerseEnd })
            {
                if (EventChecks.TryRead(reference, out var start, out var end))
                {
                    reached.Add(start.Book);
                    reached.Add(end.Book);
                }
            }
        }

        foreach (var (slug, _) in events.Books)
        {
            if (Book(slug) is { } book)
            {
                reached.Add(book.Ordinal);
            }
        }

        return [.. reached];
    }

    private List<EventBookInfo> Books(EventStore events, IEnumerable<int>? only = null)
    {
        var counts = EventChecks.BooksOf(events.Records).OfType<int>().GroupBy(b => b).ToDictionary(g => g.Key, g => (long)g.Count());
        return [.. (only ?? Reached(events)).Order().Select(ordinal =>
        {
            var numbering = Numbering(events, ordinal);
            return new EventBookInfo(BookReferences.Slug(ordinal), BookReferences.Name(ordinal), ordinal,
                counts.GetValueOrDefault(ordinal), numbering.Text, numbering.Chapters,
                events.Books.ContainsKey(BookReferences.Slug(ordinal)));
        })];
    }

    /// <summary>
    /// An uploaded file as the version it is: the store's own export as it is, speaking for everything it holds; a
    /// model's file of a book (or of several) speaking for the books of its records, its <c>meta</c> becoming the
    /// description of each, and any other top-level key kept beside it.
    /// </summary>
    public static (EventStore Upload, EventScope Scope, bool Detected) Upload(EventStore incoming, string? named)
    {
        var books = EventChecks.BooksIn(incoming).ToHashSet();
        var detected = books.Count > 0;
        if (incoming.Collection)
        {
            foreach (var (slug, _) in incoming.Books)
            {
                books.Add(Book(slug)!.Value.Ordinal);
            }

            return (new EventStore(new JsonObject(), incoming.Books.DeepClone().AsObject(), new JsonObject(), incoming.Records),
                new EventScope(books, Whole: false), detected);
        }

        if (!detected && !incoming.Described)
        {
            if (named is null)
            {
                throw new EventFormatException("No record's first verse names a book of the Bible, so the book this file is of is not known. Choose it.");
            }

            books.Add(Book(named)?.Ordinal ?? throw new EventFormatException($"There is no book called {named}."));
        }

        if (incoming.Described)
        {
            foreach (var (slug, _) in incoming.Books)
            {
                books.Add(Book(slug)!.Value.Ordinal);
            }

            return (incoming, new EventScope(books, Whole: true), detected);
        }

        var description = incoming.Meta.DeepClone().AsObject();
        if (incoming.Root.Count > 0)
        {
            description[FileKeys] = incoming.Root.DeepClone();
        }

        var described = new JsonObject(books.Order().Select(ordinal =>
            KeyValuePair.Create(BookReferences.Slug(ordinal), (JsonNode?)description.DeepClone())));
        return (new EventStore(new JsonObject(), described, new JsonObject(), incoming.Records), new EventScope(books, Whole: false), detected);
    }

    /// <summary>An uploaded file read as a patch on the store, among the records of the books it speaks for.</summary>
    public EventPatchView Preview(EventStore incoming, string? named)
    {
        var (upload, scope, detected) = Upload(incoming, named);
        var stored = Stored();
        var (issues, spans) = Inspect(upload);
        var said = new List<EventIssue>();
        if (stored is not null)
        {
            said.AddRange(SharedIds(stored).Select(issue => issue with { Code = "store-id-duplicate" }));
            var storedBooks = EventChecks.BooksOf(stored.Records);
            var bookOf = new Dictionary<string, int?>(StringComparer.Ordinal);
            for (var i = 0; i < stored.Records.Count; i++)
            {
                if (stored.Records[i].Type != EventChecks.Reference)
                {
                    bookOf.TryAdd(stored.Records[i].Id, storedBooks[i]);
                }
            }

            var uploadBooks = EventChecks.BooksOf(upload.Records);
            for (var i = 0; i < upload.Records.Count; i++)
            {
                if (upload.Records[i].Type != EventChecks.Reference
                    && bookOf.TryGetValue(upload.Records[i].Id, out var was) && was is { } wasBook && uploadBooks[i] is { } nowBook && wasBook != nowBook)
                {
                    said.Add(new EventIssue(upload.Records[i].Id, "id", "id-other-book", EventChecks.Warning, BookReferences.Name(wasBook)));
                }
            }
        }

        return new EventPatchView(Books(upload, scope.Books), detected, stored is not null, FileView()?.Sha256,
            upload.Records.Count, scope.Whole,
            new EventCheckView([.. said, .. issues], spans, EventPatch.Diff(stored ?? EventStore.Empty, upload, scope)));
    }

    private static IEnumerable<EventIssue> SharedIds(EventStore store) =>
        EventChecks.Check(store, _ => null).Issues.Where(i => i.Code == "id-duplicate");

    /// <summary>Saves a version of the store the owner edited.</summary>
    public Task<EventSaveResult> Save(EventStore events, string? note, string? baseSha) =>
        Store(_ => events, "edit", note, baseSha);

    /// <summary>Keeps what the owner accepted of an uploaded version.</summary>
    public Task<EventSaveResult> Apply(EventStore incoming, string? named, EventAcceptance accepted, string? note, string? baseSha)
    {
        var (upload, scope, _) = Upload(incoming, named);
        return Store(stored =>
        {
            if (stored is not null && SharedIds(stored).Any())
            {
                throw new EventMergeException([
                    "Two records of the store share an id, so an upload cannot tell which of them it changes. Rename one of each pair on the page first.",
                ]);
            }

            var offered = EventPatch.Diff(stored ?? EventStore.Empty, upload, scope);
            return EventPatch.Merge(stored ?? EventStore.Empty, upload, Offered(accepted, offered), scope);
        }, "upload", note, baseSha);
    }

    /// <summary>What the owner took, of what was offered: anything else he named is let go.</summary>
    private static EventAcceptance Offered(EventAcceptance accepted, EventDiff offered)
    {
        var keys = offered.Records.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        return accepted with { Records = accepted.Records.Where(keys.Contains).ToHashSet(StringComparer.Ordinal) };
    }

    /// <summary>
    /// A cross-reference map read as a patch on the store: the stubs it gives a target and the records it adds a cross
    /// reference to, with what each entry did, and the problems of the records it changes.
    /// </summary>
    public EventPatchView PreviewMap(JsonNode? document)
    {
        var (meta, entries) = EventMaps.Read(document);
        var stored = Stored() ?? EventStore.Empty;
        var (after, outcomes) = EventMaps.Apply(stored, entries);
        var diff = EventPatch.Diff(stored, after);
        var changed = diff.Records.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var (issues, spans) = Inspect(after);
        var touched = Touched(stored, after, diff);
        return new EventPatchView(Books(after, touched), false, File.Exists(StorePath), FileView()?.Sha256, entries.Count, false,
            new EventCheckView([.. issues.Where(i => i.Key is not null && changed.Contains(i.Key))],
                [.. spans.Where(s => changed.Contains(s.Key))], diff),
            new EventMapView(meta["name"] is JsonValue name && name.TryGetValue<string>(out var text) ? text : null, entries.Count, outcomes));
    }

    /// <summary>Keeps what the owner accepted of a cross-reference map.</summary>
    public Task<EventSaveResult> ApplyMap(JsonNode? document, EventAcceptance accepted, string? note, string? baseSha)
    {
        var (_, entries) = EventMaps.Read(document);
        return Store(stored =>
        {
            if (stored is null)
            {
                throw new EventMergeException(["Nothing is stored yet, so a map has no stubs to resolve. Upload the books first."]);
            }

            if (SharedIds(stored).Any())
            {
                throw new EventMergeException([
                    "Two records of the store share an id, so the map cannot tell which of them it changes. Rename one of each pair on the page first.",
                ]);
            }

            var (after, _) = EventMaps.Apply(stored, entries);
            return EventPatch.Merge(stored, after, Offered(accepted, EventPatch.Diff(stored, after)));
        }, "map", note, baseSha);
    }

    private async Task<EventSaveResult> Store(Func<EventStore?, EventStore> make, string action, string? note, string? baseSha)
    {
        if ((note?.Length ?? 0) > ChangeLog.LongestNote)
        {
            return EventSaveResult.Refused("The note is longer than a paragraph.", []);
        }

        await _gate.WaitAsync();
        try
        {
            var path = StorePath;
            var exists = File.Exists(path);
            var sha = exists ? Sha(path) : null;
            if (sha != baseSha)
            {
                return EventSaveResult.Conflict();
            }

            var stored = exists ? EventFiles.Read(path) : null;
            EventStore events;
            try
            {
                events = make(stored);
            }
            catch (EventMergeException merge)
            {
                return EventSaveResult.Refused(string.Join(" ", merge.Problems), []);
            }

            var errors = EventChecks.Check(events, _ => null).Issues.Where(i => i.Severity == EventChecks.Error).ToList();
            if (errors.Count > 0)
            {
                return EventSaveResult.Refused(
                    "Every record needs an id of its own, since a child names its parent by it. Correct the ids marked and save again.",
                    errors);
            }

            var diff = EventPatch.Diff(stored ?? EventStore.Empty, events);
            if (diff.IsEmpty && exists)
            {
                return EventSaveResult.Saved(Read());
            }

            if (exists)
            {
                Keep(EventFiles.StoreName, path);
            }

            EventFiles.Write(path, events);
            var touched = Touched(stored ?? EventStore.Empty, events, diff);
            await log.Append(Section, exists ? action : "create", Target,
                stored is null ? null : new JsonObject { ["records"] = stored.Records.Count },
                Summary(events, diff, touched), note, null, Label(touched));
            return EventSaveResult.Saved(Read());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Merges the books' files of the first version into the store, once: every record as it was, in canonical book
    /// order, each file's description kept as its book's; then moves each file into the book's history as the version
    /// the store replaced, and logs one line naming the ids two books share and the records two books probably both tell.
    /// </summary>
    public async Task<EventSaveResult> MergeBooks(string? note)
    {
        if ((note?.Length ?? 0) > ChangeLog.LongestNote)
        {
            return EventSaveResult.Refused("The note is longer than a paragraph.", []);
        }

        await _gate.WaitAsync();
        try
        {
            if (File.Exists(StorePath))
            {
                return EventSaveResult.Conflict();
            }

            var files = PerBookFiles();
            if (files.Count == 0)
            {
                return EventSaveResult.Refused("There are no books' files to merge.", []);
            }

            var records = new List<EventRecord>();
            var books = new JsonObject();
            var before = new JsonObject();
            foreach (var file in files)
            {
                var full = Path.Combine(paths.Resources, file.Path);
                if (EventFiles.SchemaOf(full) != EventFiles.SchemaPerBook)
                {
                    return EventSaveResult.Refused($"{file.Path} is not a book's file of the first version.", []);
                }

                var (meta, root, kept) = EventFiles.ReadPerBook(full);
                if (root.Count > 0)
                {
                    meta[FileKeys] = root;
                }

                books[file.Book] = meta;
                records.AddRange(kept);
                before[file.Book] = kept.Count;
            }

            var store = new EventStore(new JsonObject(), books, new JsonObject(), records);
            EventFiles.Write(StorePath, store);
            if (EventFiles.Read(StorePath).Records.Count != records.Count)
            {
                File.Delete(StorePath);
                return EventSaveResult.Refused("The merged store did not read back whole; nothing was changed.", []);
            }

            var stamp = Stamp();
            var moved = new JsonArray();
            foreach (var file in files)
            {
                var history = History(file.Book);
                Directory.CreateDirectory(history);
                var to = Path.Combine(history, $"{stamp}.essx");
                File.Move(Path.Combine(paths.Resources, file.Path), to);
                moved.Add(Path.GetRelativePath(paths.Resources, to).Replace('\\', '/'));
            }

            var issues = EventChecks.Check(store, _ => null).Issues;
            var shared = new JsonObject();
            foreach (var group in issues.Where(i => i.Code == "id-duplicate").GroupBy(i => i.Record!, StringComparer.Ordinal))
            {
                shared[group.Key] = new JsonArray([.. group.Select(i => (JsonNode?)JsonValue.Create(i.Detail))]);
            }

            var probablyOne = new JsonArray([.. EventChecks.ProbablyOne(store, EventChecks.BooksOf(store.Records))
                .Select(pair => (JsonNode?)new JsonArray(pair.One.Id, pair.Other.Id))]);
            var names = files.Select(f => f.Name).ToList();
            await log.Append(Section, "merge-books", Target,
                new JsonObject { ["books"] = before },
                new JsonObject
                {
                    ["records"] = records.Count,
                    ["books"] = new JsonArray([.. files.Select(f => (JsonNode?)JsonValue.Create(f.Book))]),
                    ["moved"] = moved,
                    ["sharedIds"] = shared,
                    ["probablyOne"] = probablyOne,
                },
                note, null, string.Join(", ", names));
            return EventSaveResult.Saved(Read());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The version a save replaces, kept in the history, the oldest let go past <see cref="KeptVersions"/>.</summary>
    private void Keep(string name, string path)
    {
        var history = History(name);
        Directory.CreateDirectory(history);
        File.Copy(path, Path.Combine(history, $"{Stamp()}.essx"), overwrite: true);
        foreach (var old in Directory.EnumerateFiles(history, "*.essx").OrderByDescending(p => p, StringComparer.Ordinal).Skip(KeptVersions))
        {
            File.Delete(old);
        }
    }

    private static string Stamp() =>
        DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The books a save touched: those of the records it added, changed or removed, and those whose description moved.</summary>
    private static IReadOnlyList<int> Touched(EventStore before, EventStore after, EventDiff diff)
    {
        var books = new SortedSet<int>();
        void Of(EventStore store, IReadOnlySet<string> keys)
        {
            var of = EventChecks.BooksOf(store.Records);
            for (var i = 0; i < store.Records.Count; i++)
            {
                if (of[i] is { } book && keys.Contains(EventChecks.KeyOf(store.Records[i], book)))
                {
                    books.Add(book);
                }
            }
        }

        var ids = diff.Records.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        Of(before, ids);
        Of(after, ids);
        foreach (var field in diff.Meta.Select(m => m.Field).Where(f => f.StartsWith("books.", StringComparison.Ordinal)))
        {
            if (Book(field.Split('.')[1]) is { } book)
            {
                books.Add(book.Ordinal);
            }
        }

        return [.. books];
    }

    private static string Label(IReadOnlyList<int> books) =>
        books.Count == 0 ? "Events" : string.Join(", ", books.Select(BookReferences.Name));

    /// <summary>
    /// What a save did, as the log line's <c>after</c>: the count, the books touched, and the records added, changed
    /// (with their fields) and removed, each by its key (its id; a reference's with its book, <c>ref-amalek@numbers</c>).
    /// </summary>
    private static JsonObject Summary(EventStore events, EventDiff diff, IReadOnlyList<int> touched)
    {
        JsonArray Ids(string change) => new([.. diff.Records.Where(r => r.Change == change).Select(r => (JsonNode?)JsonValue.Create(r.Key))]);

        var changed = diff.Records.Where(r => r.Change == EventPatch.Changed).ToList();
        var withValues = new JsonObject();
        foreach (var record in changed)
        {
            withValues[record.Key] = new JsonObject(record.Fields.Select(f =>
                KeyValuePair.Create(f.Field, (JsonNode?)new JsonArray(f.Before?.DeepClone(), f.After?.DeepClone()))));
        }

        var summary = new JsonObject
        {
            ["records"] = events.Records.Count,
            ["books"] = new JsonArray([.. touched.Select(b => (JsonNode?)JsonValue.Create(BookReferences.Slug(b)))]),
            ["added"] = Ids(EventPatch.Added),
            ["changed"] = withValues.ToJsonString().Length <= LoggedValues
                ? withValues
                : new JsonObject(changed.Select(r => KeyValuePair.Create(r.Key,
                    (JsonNode?)new JsonArray([.. r.Fields.Select(f => (JsonNode?)JsonValue.Create(f.Field))])))),
            ["removed"] = Ids(EventPatch.Removed),
        };
        if (diff.Order.Count > 0)
        {
            summary["reordered"] = new JsonArray([.. diff.Order.Select(o => (JsonNode?)JsonValue.Create(o.Parent))]);
        }

        if (diff.Meta.Count > 0)
        {
            summary["meta"] = new JsonArray([.. diff.Meta.Select(m => (JsonNode?)JsonValue.Create(m.Field))]);
        }

        return summary;
    }

    private EventStore? Stored() => File.Exists(StorePath) ? EventFiles.Read(StorePath) : null;

    /// <summary>The books' files of the first version in the folder, in canonical order.</summary>
    private List<EventPerBookFile> PerBookFiles()
    {
        var files = new List<EventPerBookFile>();
        if (!Directory.Exists(Folder))
        {
            return files;
        }

        foreach (var path in Directory.EnumerateFiles(Folder, "*.essx"))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (Book(name) is not { } book || book.Slug != name)
            {
                continue;
            }

            using var file = EssxReader.Open(path);
            files.Add(new EventPerBookFile(book.Slug, BookReferences.Name(book.Ordinal), book.Ordinal,
                file.Table("records").RowCount, new FileInfo(path).Length,
                $"{ProductStore.EssenthosFolder}/{FolderName}/{name}.essx"));
        }

        return [.. files.OrderBy(f => f.Ordinal)];
    }

    private EventFileView? FileView()
    {
        var path = StorePath;
        if (!File.Exists(path))
        {
            return null;
        }

        var info = new FileInfo(path);
        var history = History(EventFiles.StoreName);
        var versions = Directory.Exists(history) ? Directory.EnumerateFiles(history, "*.essx").Count() : 0;
        return new EventFileView($"{ProductStore.EssenthosFolder}/{FolderName}/{EventFiles.StoreName}.essx", info.Length, Sha(path),
            Stamp(info.LastWriteTimeUtc), versions);
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static string Stamp(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>A save's outcome: the store as now kept, or why it was refused, or that the stored file moved since it was read.</summary>
internal sealed record EventSaveResult(EventStoreView? View, EventRefusal? Refusal, bool Conflicted)
{
    public static EventSaveResult Saved(EventStoreView view) => new(view, null, false);

    public static EventSaveResult Refused(string problem, IReadOnlyList<EventIssue> issues) => new(null, new EventRefusal(problem, issues), false);

    public static EventSaveResult Conflict() => new(null, null, true);
}

internal static class EventEndpoints
{
    /// <summary>The largest file an upload takes: the five books of the Torah are about 700 KB.</summary>
    public const long LargestUpload = 20 * 1024 * 1024;

    public static void MapEvents(this RouteGroupBuilder routes)
    {
        routes.MapGet("/events", (EventBoard board) => board.Read());

        // The store as one JSON file, which uploads back as it is.
        routes.MapGet("/events/export", (EventBoard board) =>
            board.Read().Document is { } document
                ? Results.File(System.Text.Encoding.UTF8.GetBytes(document.ToJsonString(Indented)), "application/json", "events.json")
                : NotThere("Nothing is stored yet."));

        routes.MapPost("/events/check", (EventDocumentRequest request, EventBoard board) =>
        {
            var parsed = Parse(request.Document);
            return parsed.Problem ?? Results.Ok(board.Check(parsed.Store!));
        });

        routes.MapPut("/events", async (EventSaveRequest request, EventBoard board) =>
        {
            var parsed = Parse(request.Document);
            return parsed.Problem ?? Saved(await board.Save(parsed.Store!, request.Note, request.BaseSha),
                "The store was saved from somewhere else since this page read it. Reload it and make the change again.");
        });

        // The file as the request's body, as it was given: its errors are then said against its own text.
        routes.MapPost("/events/patch", async (string? book, HttpRequest request, EventBoard board, CancellationToken cancellationToken) =>
        {
            if (request.ContentLength > LargestUpload)
            {
                return Unreadable("The file is larger than 20 MB.");
            }

            JsonNode? document;
            try
            {
                document = await JsonNode.ParseAsync(request.Body, cancellationToken: cancellationToken);
            }
            catch (JsonException exception)
            {
                return Unreadable($"The file is not JSON: {exception.Message}");
            }

            try
            {
                return Results.Ok(EventMaps.Is(document)
                    ? board.PreviewMap(document)
                    : board.Preview(EventFiles.FromJson(document), string.IsNullOrWhiteSpace(book) ? null : book));
            }
            catch (EventFormatException exception)
            {
                return Unreadable(exception.Message);
            }
        });

        routes.MapPost("/events/patch/apply", async (EventApplyRequest request, EventBoard board) =>
        {
            const string Moved = "The store was saved from somewhere else since this page read it. Reload it and make the change again.";
            var accepted = new EventAcceptance(
                (request.Accept ?? []).ToHashSet(StringComparer.Ordinal),
                request.Meta,
                (request.Order ?? []).ToHashSet(StringComparer.Ordinal));
            if (EventMaps.Is(request.Document))
            {
                try
                {
                    return Saved(await board.ApplyMap(request.Document, accepted, request.Note, request.BaseSha), Moved);
                }
                catch (EventFormatException exception)
                {
                    return Unreadable(exception.Message);
                }
            }

            var parsed = Parse(request.Document);
            if (parsed.Problem is not null)
            {
                return parsed.Problem;
            }

            try
            {
                return Saved(await board.Apply(parsed.Store!, string.IsNullOrWhiteSpace(request.Book) ? null : request.Book, accepted,
                    request.Note, request.BaseSha),
                    "The store was saved from somewhere else since this page read it. Reload it and make the change again.");
            }
            catch (EventFormatException exception)
            {
                return Unreadable(exception.Message);
            }
        });

        routes.MapPost("/events/merge-books", async (EventMergeRequest? request, EventBoard board) =>
            Saved(await board.MergeBooks(request?.Note), "The books are merged already: the store exists."));
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Parsed(EventStore? Store, IResult? Problem);

    private static Parsed Parse(JsonNode? document)
    {
        try
        {
            return new Parsed(EventFiles.FromJson(document), null);
        }
        catch (EventFormatException exception)
        {
            return new Parsed(null, Unreadable(exception.Message));
        }
    }

    private static IResult Saved(EventSaveResult result, string conflict) => result switch
    {
        { View: { } view } => Results.Ok(view),
        { Conflicted: true } => Results.Conflict(new ProblemResponse(conflict)),
        { Refusal: { } refusal } => Results.UnprocessableEntity(refusal),
        _ => throw new InvalidOperationException("A save ended without a view, a refusal or a conflict."),
    };

    private static IResult Unreadable(string problem) => Results.UnprocessableEntity(new EventRefusal(problem, []));

    private static IResult NotThere(string problem) => Results.NotFound(new ProblemResponse(problem));
}
