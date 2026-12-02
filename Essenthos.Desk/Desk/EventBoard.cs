using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Essenthos.Core.Corpus;
using Essenthos.Core.Products;
using Essenthos.Core.Products.Essx;

namespace Essenthos.Core.Desk;

internal sealed record EventBookSummary(string Book, string Name, int Ordinal, long Records, long Bytes, string Saved);

/// <param name="Folder">Where the books are kept, relative to the corpus folder.</param>
internal sealed record EventBooksResponse(string Folder, IReadOnlyList<EventBookSummary> Books);

/// <param name="Diff">What the version checked changes against the stored one; null where nothing was compared.</param>
internal sealed record EventCheckView(IReadOnlyList<EventIssue> Issues, IReadOnlyList<EventSpan> Spans, EventDiff? Diff);

/// <param name="Path">Relative to the corpus folder.</param>
/// <param name="Sha256">The stored file's hash, which a save names so that it never overwrites a version it did not see.</param>
internal sealed record EventFileView(string Path, long Bytes, string Sha256, string Saved, int Versions);

/// <param name="Document">The book in the JSON schema, children nested; null where nothing is stored yet.</param>
/// <param name="Numbering">The text whose numbering the references are written in (<see cref="EventNumbering"/>).</param>
/// <param name="Chapters">The last verse of each chapter in that numbering; null where the build store has no verse list.</param>
internal sealed record EventBookView(
    string Book,
    string Name,
    int Ordinal,
    JsonNode? Document,
    string? Numbering,
    IReadOnlyList<int>? Chapters,
    EventCheckView Check,
    EventFileView? File);

internal sealed record EventDocumentRequest(JsonNode? Document);

/// <param name="BaseSha">The stored file's hash when the page read it, or null where nothing was stored.</param>
internal sealed record EventSaveRequest(JsonNode? Document, string? Note, string? BaseSha);

/// <param name="Document">The uploaded file as it came.</param>
/// <param name="Accept">The records whose addition, change or removal the owner took.</param>
/// <param name="Meta">Whether the file's new description replaces the stored one.</param>
/// <param name="Order">The parents (empty for the top level) whose new order of children he took.</param>
internal sealed record EventApplyRequest(
    JsonNode? Document,
    IReadOnlyList<string>? Accept,
    bool Meta,
    IReadOnlyList<string>? Order,
    string? Note,
    string? BaseSha);

/// <param name="Detected">Whether the book was read from the records' verses rather than named.</param>
/// <param name="Stored">Whether the book is stored already, so that the upload is a patch and not the first version.</param>
/// <param name="BaseSha">The stored file's hash, for the apply.</param>
/// <param name="Numbering">The text whose numbering the file's references are written in.</param>
internal sealed record EventPatchView(
    string Book,
    string Name,
    int Ordinal,
    bool Detected,
    bool Stored,
    string? BaseSha,
    int Records,
    string? Numbering,
    IReadOnlyList<int>? Chapters,
    EventCheckView Check);

internal sealed record EventRefusal(string Problem, IReadOnlyList<EventIssue> Issues);

/// <summary>
/// The owner's events, periods and genealogy notes, one ESSX file per book under <c>Essenthos/events/</c> of the
/// corpus folder: out of git (the backup mirrors the folder whole), read and written only through this page.
///
/// <para>
/// He uploads a model's JSON of a book as a patch, sees what it adds, changes and removes, and keeps what he accepts;
/// he edits every field of every record. Each save writes the book whole (beside it first, then moved over), keeps
/// the version it replaces under <c>events/history/&lt;book&gt;/</c>, and appends one line to the owner's change log
/// (<c>section: events</c>) saying which records it added, changed and removed. Nothing waits on it yet: no load reads
/// these files until the step that makes them the corpus's own events is written.
/// </para>
/// </summary>
internal sealed class EventBoard(DeskPaths paths, ChangeLog log, EventVerses verses)
{
    public const string Section = "events";

    public const string FolderName = "events";

    /// <summary>The earlier versions kept of each book.</summary>
    public const int KeptVersions = 50;

    /// <summary>A log line names each changed field's values while the changes stay this small, and only the fields beyond.</summary>
    private const int LoggedValues = 8000;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Folder => Path.Combine(paths.Resources, ProductStore.EssenthosFolder, FolderName);

    private string History(string book) => Path.Combine(Folder, "history", book);

    private string FileOf(string book) => Path.Combine(Folder, $"{book}.essx");

    public static (string Slug, int Ordinal)? Book(string? book) =>
        BookReferences.ResolveOrdinal(book) is { } ordinal ? (BookReferences.Slug(ordinal), ordinal) : null;

    public EventBooksResponse List()
    {
        var books = new List<EventBookSummary>();
        if (Directory.Exists(Folder))
        {
            foreach (var path in Directory.EnumerateFiles(Folder, "*.essx"))
            {
                if (Book(Path.GetFileNameWithoutExtension(path)) is not { } book)
                {
                    continue;
                }

                using var file = EssxReader.Open(path);
                var info = new FileInfo(path);
                books.Add(new EventBookSummary(book.Slug, BookReferences.Name(book.Ordinal), book.Ordinal,
                    file.Table("records").RowCount, info.Length, Stamp(info.LastWriteTimeUtc)));
            }
        }

        return new EventBooksResponse($"{ProductStore.EssenthosFolder}/{FolderName}", [.. books.OrderBy(b => b.Ordinal)]);
    }

    public EventBookView Read(string slug, int ordinal)
    {
        var stored = Stored(slug);
        var numbering = Numbering(stored ?? Empty, ordinal);
        var (issues, spans) = stored is null ? ([], []) : Check(stored, ordinal, numbering);
        return new EventBookView(slug, BookReferences.Name(ordinal), ordinal,
            stored is null ? null : EventFiles.ToJson(stored), numbering.Text, numbering.Chapters,
            new EventCheckView(issues, spans, null), FileView(slug));
    }

    /// <summary>What a version of the book would be: its problems, where its records' verses lie, what it changes against the stored one.</summary>
    public EventCheckView Check(string slug, int ordinal, EventBook events)
    {
        var (issues, spans) = Check(events, ordinal, Numbering(events, ordinal));
        return new EventCheckView(issues, spans, EventPatch.Diff(Stored(slug) ?? Empty, events));
    }

    private sealed record BookNumbering(string? Text, string? Unknown, IReadOnlyList<int>? Chapters);

    /// <summary>The numbering a version of the book is written in, and its chapters' verse counts.</summary>
    private BookNumbering Numbering(EventBook events, int ordinal)
    {
        var (text, unknown) = EventNumbering.Of(events.Meta, ordinal, verses.Has);
        return new BookNumbering(text, unknown, verses.Chapters(text, ordinal));
    }

    private static (IReadOnlyList<EventIssue> Issues, IReadOnlyList<EventSpan> Spans) Check(
        EventBook events, int ordinal, BookNumbering numbering)
    {
        var (issues, spans) = EventChecks.Check(events, ordinal, numbering.Chapters);
        return numbering.Unknown is null
            ? (issues, spans)
            : ([new EventIssue(null, $"meta.{EventNumbering.Key}", "versification-unknown", EventChecks.Warning, numbering.Unknown), .. issues], spans);
    }

    /// <summary>An uploaded file read as a patch on the book it is of, named or read from its records' verses.</summary>
    public EventPatchView Preview(EventBook incoming, string? named)
    {
        var detected = named is null;
        var ordinal = (detected ? EventChecks.BookOf(incoming) : Book(named)?.Ordinal)
                      ?? throw new EventFormatException(detected
                          ? "No record's first verse names a book of the Bible, so the book this file is of is not known. Choose it."
                          : $"There is no book called {named}.");
        var slug = BookReferences.Slug(ordinal);
        var stored = Stored(slug);
        var numbering = Numbering(incoming, ordinal);
        var (issues, spans) = Check(incoming, ordinal, numbering);
        return new EventPatchView(slug, BookReferences.Name(ordinal), ordinal, detected, stored is not null,
            FileView(slug)?.Sha256, incoming.Records.Count, numbering.Text, numbering.Chapters,
            new EventCheckView(issues, spans, EventPatch.Diff(stored ?? Empty, incoming)));
    }

    /// <summary>Saves a version of the book the owner edited.</summary>
    public Task<EventSaveResult> Save(string slug, int ordinal, EventBook events, string? note, string? baseSha) =>
        Store(slug, ordinal, _ => events, "edit", note, baseSha);

    /// <summary>Keeps what the owner accepted of an uploaded version.</summary>
    public Task<EventSaveResult> Apply(string slug, int ordinal, EventBook incoming, EventAcceptance accepted, string? note, string? baseSha) =>
        Store(slug, ordinal, stored => EventPatch.Merge(stored ?? Empty, incoming, accepted), "upload", note, baseSha);

    private async Task<EventSaveResult> Store(
        string slug, int ordinal, Func<EventBook?, EventBook> make, string action, string? note, string? baseSha)
    {
        if ((note?.Length ?? 0) > ChangeLog.LongestNote)
        {
            return EventSaveResult.Refused("The note is longer than a paragraph.", []);
        }

        await _gate.WaitAsync();
        try
        {
            var path = FileOf(slug);
            var exists = File.Exists(path);
            var sha = exists ? Sha(path) : null;
            if (sha != baseSha)
            {
                return EventSaveResult.Conflict();
            }

            var stored = exists ? EventFiles.Read(path) : null;
            EventBook events;
            try
            {
                events = make(stored);
            }
            catch (EventMergeException merge)
            {
                return EventSaveResult.Refused(string.Join(" ", merge.Problems), []);
            }

            var (issues, _) = Check(events, ordinal, Numbering(events, ordinal));
            if (issues.Any(i => i.Severity == EventChecks.Error))
            {
                return EventSaveResult.Refused(
                    "Every record needs an id of its own, since a child names its parent by it. Correct the ids marked and save again.",
                    [.. issues.Where(i => i.Severity == EventChecks.Error)]);
            }

            var diff = EventPatch.Diff(stored ?? Empty, events);
            if (diff.IsEmpty && exists)
            {
                return EventSaveResult.Saved(Read(slug, ordinal));
            }

            if (exists)
            {
                Keep(slug, path);
            }

            EventFiles.Write(path, slug, events);
            await log.Append(Section, exists ? action : "create", $"{FolderName}/{slug}",
                stored is null ? null : new JsonObject { ["records"] = stored.Records.Count },
                Summary(events, diff), note, null, BookReferences.Name(ordinal));
            return EventSaveResult.Saved(Read(slug, ordinal));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The version a save replaces, kept beside the book's history, the oldest let go past <see cref="KeptVersions"/>.</summary>
    private void Keep(string slug, string path)
    {
        var history = History(slug);
        Directory.CreateDirectory(history);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", System.Globalization.CultureInfo.InvariantCulture);
        File.Copy(path, Path.Combine(history, $"{stamp}.essx"), overwrite: true);
        foreach (var old in Directory.EnumerateFiles(history, "*.essx").OrderByDescending(p => p, StringComparer.Ordinal).Skip(KeptVersions))
        {
            File.Delete(old);
        }
    }

    /// <summary>What a save did, as the log line's <c>after</c>: the count, and the records added, changed (with their fields) and removed.</summary>
    private static JsonObject Summary(EventBook events, EventDiff diff)
    {
        JsonArray Ids(string change) => new([.. diff.Records.Where(r => r.Change == change).Select(r => (JsonNode?)JsonValue.Create(r.Id))]);

        var changed = diff.Records.Where(r => r.Change == EventPatch.Changed).ToList();
        var withValues = new JsonObject();
        foreach (var record in changed)
        {
            withValues[record.Id] = new JsonObject(record.Fields.Select(f =>
                KeyValuePair.Create(f.Field, (JsonNode?)new JsonArray(f.Before?.DeepClone(), f.After?.DeepClone()))));
        }

        var summary = new JsonObject
        {
            ["records"] = events.Records.Count,
            ["added"] = Ids(EventPatch.Added),
            ["changed"] = withValues.ToJsonString().Length <= LoggedValues
                ? withValues
                : new JsonObject(changed.Select(r => KeyValuePair.Create(r.Id,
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

    private EventBook? Stored(string slug) => File.Exists(FileOf(slug)) ? EventFiles.Read(FileOf(slug)) : null;

    private EventFileView? FileView(string slug)
    {
        var path = FileOf(slug);
        if (!File.Exists(path))
        {
            return null;
        }

        var info = new FileInfo(path);
        var versions = Directory.Exists(History(slug)) ? Directory.EnumerateFiles(History(slug), "*.essx").Count() : 0;
        return new EventFileView($"{ProductStore.EssenthosFolder}/{FolderName}/{slug}.essx", info.Length, Sha(path),
            Stamp(info.LastWriteTimeUtc), versions);
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static string Stamp(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static readonly EventBook Empty = new(new JsonObject(), new JsonObject(), []);
}

/// <summary>A save's outcome: the book as now stored, or why it was refused, or that the stored file moved since it was read.</summary>
internal sealed record EventSaveResult(EventBookView? View, EventRefusal? Refusal, bool Conflicted)
{
    public static EventSaveResult Saved(EventBookView view) => new(view, null, false);

    public static EventSaveResult Refused(string problem, IReadOnlyList<EventIssue> issues) => new(null, new EventRefusal(problem, issues), false);

    public static EventSaveResult Conflict() => new(null, null, true);
}

internal static class EventEndpoints
{
    /// <summary>The largest file an upload takes: Genesis is 220 KB.</summary>
    public const long LargestUpload = 20 * 1024 * 1024;

    private const string NoBook = "There is no such book. Name it as the reading API does: genesis, exodus, 1-samuel.";

    public static void MapEvents(this RouteGroupBuilder routes)
    {
        routes.MapGet("/events", (EventBoard board) => board.List());

        routes.MapGet("/events/{book}", (string book, EventBoard board) =>
            EventBoard.Book(book) is { } found ? Results.Ok(board.Read(found.Slug, found.Ordinal)) : NotThere(NoBook));

        routes.MapPost("/events/{book}/check", (string book, EventDocumentRequest request, EventBoard board) =>
        {
            if (EventBoard.Book(book) is not { } found)
            {
                return NotThere(NoBook);
            }

            var parsed = Parse(request.Document);
            return parsed.Problem ?? Results.Ok(board.Check(found.Slug, found.Ordinal, parsed.Book!));
        });

        routes.MapPut("/events/{book}", async (string book, EventSaveRequest request, EventBoard board) =>
        {
            if (EventBoard.Book(book) is not { } found)
            {
                return NotThere(NoBook);
            }

            var parsed = Parse(request.Document);
            return parsed.Problem ?? Saved(await board.Save(found.Slug, found.Ordinal, parsed.Book!, request.Note, request.BaseSha));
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
                return Results.Ok(board.Preview(EventFiles.FromJson(document), string.IsNullOrWhiteSpace(book) ? null : book));
            }
            catch (EventFormatException exception)
            {
                return Unreadable(exception.Message);
            }
        });

        routes.MapPost("/events/{book}/patch", async (string book, EventApplyRequest request, EventBoard board) =>
        {
            if (EventBoard.Book(book) is not { } found)
            {
                return NotThere(NoBook);
            }

            var parsed = Parse(request.Document);
            if (parsed.Problem is not null)
            {
                return parsed.Problem;
            }

            var accepted = new EventAcceptance(
                (request.Accept ?? []).ToHashSet(StringComparer.Ordinal),
                request.Meta,
                (request.Order ?? []).ToHashSet(StringComparer.Ordinal));
            return Saved(await board.Apply(found.Slug, found.Ordinal, parsed.Book!, accepted, request.Note, request.BaseSha));
        });
    }

    private sealed record Parsed(EventBook? Book, IResult? Problem);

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

    private static IResult Saved(EventSaveResult result) => result switch
    {
        { View: { } view } => Results.Ok(view),
        { Conflicted: true } => Results.Conflict(new ProblemResponse(
            "The book was saved from somewhere else since this page read it. Reload it and make the change again.")),
        { Refusal: { } refusal } => Results.UnprocessableEntity(refusal),
        _ => throw new InvalidOperationException("A save ended without a view, a refusal or a conflict."),
    };

    private static IResult Unreadable(string problem) => Results.UnprocessableEntity(new EventRefusal(problem, []));

    private static IResult NotThere(string problem) => Results.NotFound(new ProblemResponse(problem));
}
