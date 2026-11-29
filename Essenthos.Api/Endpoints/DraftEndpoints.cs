using System.Buffers.Text;
using System.Linq.Expressions;
using System.Security.Cryptography;
using Essenthos.Core.Accounts;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// A reader's drafts: their own writing in Markdown, the verses gathered for each, and the versions
/// kept of its text. Private to the author.
///
///     GET    /v1/me/drafts                                    every draft, latest change first, without the bodies
///     POST   /v1/me/drafts                                    a new draft
///     GET    /v1/me/drafts/{id}                               one, with its body and its verses
///     PATCH  /v1/me/drafts/{id}                               its title, note or body, naming the content revision it edited
///     DELETE /v1/me/drafts/{id}
///     POST   /v1/me/drafts/{id}/verses                        gathers passages, at the end or at a position
///     DELETE /v1/me/drafts/{id}/verses/{verseId}
///     PUT    /v1/me/drafts/{id}/verses/order                  puts the verses named first, in that order
///     GET    /v1/me/drafts/{id}/versions                      the versions kept, newest first, without the bodies
///     GET    /v1/me/drafts/{id}/versions/{versionId}
///     POST   /v1/me/drafts/{id}/versions/{versionId}/restore  makes that version the draft's text again
///     POST   /v1/me/drafts/{id}/share                         makes it public by an unguessable link, or keeps the link it has
///     DELETE /v1/me/drafts/{id}/share                         makes it private again: the link stops working
///     GET    /v1/shared/drafts/{slug}                         a public draft as a friend reads it, signed in or not
///
/// **Sharing.** Until there is a page of published articles, a draft is shared by link: public, it is
/// read at its slug, 128 random bits, never by its id, and only read: nothing the author can do is
/// reachable from the slug. Made private, it loses the slug; made public again, it gets a new one, so
/// a link once withdrawn never works again, whoever still holds it. The public answer carries the
/// author's display name and nothing else of the account. It draws on the reading allowance every
/// request does.
///
/// A save names the <c>contentRevision</c> it was made on, and one made on an older revision is refused
/// with 409 and the current revision, so a second window cannot quietly write over the first.
///
/// **Versions.** Every save of the title or body writes into the newest version while it is younger
/// than <see cref="Limits.DraftVersionMinutes"/> minutes, and starts a new one after that, so each
/// version is the text as it stood at the end of its stretch of writing and the newest is always the
/// text as saved. A draft keeps its <see cref="Limits.DraftVersionsKept"/> latest. Restoring one is a
/// save that always starts a new version, so the text it replaces stays in the one before.
///
/// A passage is addressed canonically, as a bookmark is, and checked against the corpus when it is
/// gathered. An account keeps <see cref="Limits.DraftsPerAccount"/> drafts, starts
/// <see cref="Limits.DraftsPerDay"/> a day, and its bodies hold
/// <see cref="Limits.DraftCharactersPerAccount"/> characters between them; a draft gathers
/// <see cref="Limits.DraftVerses"/> passages.
/// </summary>
internal static class DraftEndpoints
{
    public static void MapDrafts(this IEndpointRouteBuilder routes)
    {
        var drafts = routes.MapGroup("/me/drafts").RequireAuthorization();

        routes.MapGet("/shared/drafts/{slug}", async (string slug, HttpContext context, AccountsDbContext db) =>
        {
            context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            context.Response.Headers.CacheControl = "no-cache";
            return await Shared(db, slug, context.RequestAborted) is { } shared
                ? Results.Ok(shared)
                : Results.NotFound(new ProblemResponse("There is no public draft at this address."));
        });

        drafts.MapGet("", async (HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            var found = await db.Drafts
                .Where(d => d.AccountId == account)
                .OrderByDescending(d => d.UpdatedAt)
                .Select(Summary)
                .ToListAsync(context.RequestAborted);
            return Results.Ok(new DraftsResponse(found));
        });

        drafts.MapPost("", async (HttpContext context, AccountsDbContext db, DraftCreate create) =>
        {
            if (Written(create.Title, create.Note, create.Body) is not { } written)
            {
                return Results.BadRequest(new ProblemResponse(WrittenRule));
            }

            var account = context.User.AccountId();
            var now = DateTimeOffset.UtcNow;
            if (await Refusal(db, account, null, written.Body?.Length ?? 0, now, context.RequestAborted) is { } refused)
            {
                return Refuse(refused);
            }

            var draft = new Draft
            {
                Id = Guid.CreateVersion7(),
                AccountId = account,
                Title = written.Title ?? string.Empty,
                Note = written.Note,
                Body = written.Body ?? string.Empty,
                BodyLength = written.Body?.Length ?? 0,
                ContentRevision = 1,
                CreatedAt = now,
            };
            db.Drafts.Add(draft);

            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (draft.Title.Length > 0 || draft.Body.Length > 0)
            {
                await Keep(db, draft, now, fresh: true, context.RequestAborted);
            }

            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(Describe(draft, []));
        });

        drafts.MapGet("/{id:guid}", async (Guid id, HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            if (await db.Drafts.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.AccountId == account, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            return Results.Ok(Describe(draft, await Verses(db, id, context.RequestAborted)));
        });

        drafts.MapPatch("/{id:guid}", async (Guid id, HttpContext context, AccountsDbContext db, DraftUpdate update) =>
        {
            if (update.ContentRevision is not { } edited)
            {
                return Results.BadRequest(new ProblemResponse(RevisionRule));
            }

            if (Written(update.Title, update.Note, update.Body) is not { } written)
            {
                return Results.BadRequest(new ProblemResponse(WrittenRule));
            }

            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            if (draft.ContentRevision != edited)
            {
                return Conflict(draft);
            }

            var title = written.Title is not null && written.Title != draft.Title;
            var body = written.Body is not null && written.Body != draft.Body;
            // An empty note removes it, which Written gives as null; a note left out leaves it alone.
            var note = update.Note is not null && written.Note != draft.Note;
            if (!title && !body && !note)
            {
                return Results.Ok(await Summarise(db, draft, context.RequestAborted));
            }

            if (body && written.Body!.Length > draft.BodyLength &&
                await Refusal(db, account, draft.Id, written.Body.Length, null, context.RequestAborted) is { } refused)
            {
                return Refuse(refused);
            }

            if (title)
            {
                draft.Title = written.Title!;
            }

            if (note)
            {
                draft.Note = written.Note;
            }

            if (body)
            {
                draft.Body = written.Body!;
                draft.BodyLength = written.Body!.Length;
            }

            draft.ContentRevision++;
            if (title || body)
            {
                await Keep(db, draft, DateTimeOffset.UtcNow, fresh: false, context.RequestAborted);
            }

            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(await Summarise(db, draft, context.RequestAborted));
        });

        // The tombstone keeps nothing the author wrote: the verses and the versions go with the text.
        drafts.MapDelete("/{id:guid}", async (Guid id, HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            await db.DraftVerses.Where(v => v.DraftId == id).ExecuteDeleteAsync(context.RequestAborted);
            await db.DraftVersions.Where(v => v.DraftId == id).ExecuteDeleteAsync(context.RequestAborted);
            db.Drafts.Remove(draft);
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.NoContent();
        });

        drafts.MapPost("/{id:guid}/verses", async (Guid id, HttpContext context, AccountsDbContext db, AppDbContext corpus,
            ICanonIndex canon, DraftVersesAdd add) =>
        {
            var sent = (add.Items ?? []).ToList();
            if (sent.Count == 0 || sent.Count > Limits.DraftVerses || sent.Any(s => s is null))
            {
                return Results.BadRequest(new ProblemResponse($"Send from 1 to {Limits.DraftVerses} passages in items."));
            }

            if (add.Position is < 0)
            {
                return Results.BadRequest(new ProblemResponse("A position is 0 or more."));
            }

            // Checked against the corpus before the draft is locked, so a slow check holds up nobody.
            var anchors = new List<BookmarkEndpoints.BookmarkAnchor>();
            foreach (var passage in sent)
            {
                var (anchor, problem) = await BookmarkEndpoints.Anchor(corpus, canon, passage.Book, passage.Chapter, passage.Verse,
                    passage.EndChapter, passage.EndVerse, passage.Text, context.RequestAborted);
                if (anchor is null)
                {
                    return Results.BadRequest(new ProblemResponse(problem!));
                }

                anchors.Add(anchor);
            }

            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            var verses = await Ordered(db, id, context.RequestAborted);
            var now = DateTimeOffset.UtcNow;
            var added = new List<DraftVerse>();
            foreach (var anchor in anchors)
            {
                // Gathering a passage the draft already has changes nothing: two windows adding the same
                // verse leave it there once.
                if (verses.Concat(added).Any(v => Same(v, anchor)))
                {
                    continue;
                }

                added.Add(new DraftVerse
                {
                    Id = Guid.CreateVersion7(),
                    DraftId = id,
                    Text = anchor.Text,
                    Book = anchor.Book,
                    Chapter = anchor.Chapter,
                    Verse = anchor.Verse,
                    EndChapter = anchor.EndChapter,
                    EndVerse = anchor.EndVerse,
                    AddedAt = now,
                });
            }

            if (added.Count == 0)
            {
                return Results.Ok(new DraftVersesResponse(verses.Select(Describe).ToList()));
            }

            if (verses.Count + added.Count > Limits.DraftVerses)
            {
                return Results.Conflict(new ProblemResponse(
                    $"A draft gathers at most {Limits.DraftVerses:N0} passages. Remove some to make room."));
            }

            verses.InsertRange(Math.Min(add.Position ?? verses.Count, verses.Count), added);
            Number(verses);
            db.DraftVerses.AddRange(added);
            Touch(db, draft);
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(new DraftVersesResponse(verses.Select(Describe).ToList()));
        });

        drafts.MapDelete("/{id:guid}/verses/{verseId:guid}", async (Guid id, Guid verseId, HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            var verses = await Ordered(db, id, context.RequestAborted);
            if (verses.FirstOrDefault(v => v.Id == verseId) is not { } verse)
            {
                return Results.NotFound(new ProblemResponse("This draft has no such verse."));
            }

            verses.Remove(verse);
            db.DraftVerses.Remove(verse);
            Number(verses);
            Touch(db, draft);
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(new DraftVersesResponse(verses.Select(Describe).ToList()));
        });

        drafts.MapPut("/{id:guid}/verses/order", async (Guid id, HttpContext context, AccountsDbContext db, DraftVerseOrder order) =>
        {
            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            var verses = await Ordered(db, id, context.RequestAborted);
            var reordered = Reorder(verses, order.Items ?? []);
            if (db.ChangeTracker.HasChanges())
            {
                Touch(db, draft);
                await db.SaveChangesAsync(context.RequestAborted);
            }

            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(new DraftVersesResponse(reordered.Select(Describe).ToList()));
        });

        drafts.MapPost("/{id:guid}/share", async (Guid id, HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            if (draft.ShareSlug is null)
            {
                draft.ShareSlug = NewShareSlug();
                draft.SharedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(context.RequestAborted);
            }

            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(new DraftShareResponse(draft.ShareSlug, draft.SharedAt));
        });

        drafts.MapDelete("/{id:guid}/share", async (Guid id, HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            if (draft.ShareSlug is not null)
            {
                draft.ShareSlug = null;
                draft.SharedAt = null;
                await db.SaveChangesAsync(context.RequestAborted);
            }

            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(new DraftShareResponse(null, null));
        });

        drafts.MapGet("/{id:guid}/versions", async (Guid id, HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            if (!await db.Drafts.AnyAsync(d => d.Id == id && d.AccountId == account, context.RequestAborted))
            {
                return NoDraft();
            }

            var versions = await db.DraftVersions
                .Where(v => v.DraftId == id)
                .OrderByDescending(v => v.StartedAt).ThenByDescending(v => v.Id)
                .Select(v => new DraftVersionSummaryResponse(v.Id, v.Title, v.BodyLength, v.StartedAt, v.At))
                .ToListAsync(context.RequestAborted);
            return Results.Ok(new DraftVersionsResponse(versions));
        });

        drafts.MapGet("/{id:guid}/versions/{versionId:guid}", async (Guid id, Guid versionId, HttpContext context, AccountsDbContext db) =>
        {
            var account = context.User.AccountId();
            if (!await db.Drafts.AnyAsync(d => d.Id == id && d.AccountId == account, context.RequestAborted))
            {
                return NoDraft();
            }

            if (await db.DraftVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId && v.DraftId == id, context.RequestAborted)
                is not { } version)
            {
                return NoVersion();
            }

            return Results.Ok(new DraftVersionResponse(version.Id, version.Title, version.Body, version.BodyLength, version.StartedAt, version.At));
        });

        drafts.MapPost("/{id:guid}/versions/{versionId:guid}/restore", async (Guid id, Guid versionId, HttpContext context,
            AccountsDbContext db, DraftRestore restore) =>
        {
            if (restore.ContentRevision is not { } edited)
            {
                return Results.BadRequest(new ProblemResponse(RevisionRule));
            }

            var account = context.User.AccountId();
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            if (await Locked(db, account, id, context.RequestAborted) is not { } draft)
            {
                return NoDraft();
            }

            if (draft.ContentRevision != edited)
            {
                return Conflict(draft);
            }

            if (await db.DraftVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId && v.DraftId == id, context.RequestAborted)
                is not { } version)
            {
                return NoVersion();
            }

            if (version.BodyLength > draft.BodyLength &&
                await Refusal(db, account, draft.Id, version.BodyLength, null, context.RequestAborted) is { } refused)
            {
                return Refuse(refused);
            }

            draft.Title = version.Title;
            draft.Body = version.Body;
            draft.BodyLength = version.BodyLength;
            draft.ContentRevision++;
            await Keep(db, draft, DateTimeOffset.UtcNow, fresh: true, context.RequestAborted);
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(Describe(draft, await Verses(db, id, context.RequestAborted)));
        });
    }

    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    internal static readonly TimeSpan VersionWindow = TimeSpan.FromMinutes(Limits.DraftVersionMinutes);

    internal static readonly string WrittenRule =
        $"A title is at most {Limits.DraftTitle} characters, a note at most {Limits.DraftNote:N0} and a body at most " +
        $"{Limits.DraftBody:N0}, and none of them holds a null character.";

    /// <summary>A new slug for a draft's public link: 128 random bits, URL-safe.</summary>
    internal static string NewShareSlug() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    /// <summary>Whether a slug could be one <see cref="NewShareSlug"/> made, so a wrong one costs no query.</summary>
    internal static bool IsShareSlug(string slug) =>
        slug.Length == Limits.DraftShareSlug && slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>The public draft at a slug as a friend reads it, or null where none is public there.</summary>
    internal static async Task<SharedDraftResponse?> Shared(AccountsDbContext db, string slug, CancellationToken cancellationToken)
    {
        if (!IsShareSlug(slug))
        {
            return null;
        }

        return await db.Drafts.AsNoTracking()
            .Where(d => d.ShareSlug == slug)
            .Join(db.Accounts, d => d.AccountId, a => a.Id, (d, a) =>
                new SharedDraftResponse(d.Title, d.Body, a.DisplayName, d.SharedAt!.Value, d.UpdatedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private const string RevisionRule =
        "Name the contentRevision the change was made on: the one the draft was read or last saved with.";

    /// <summary>What the author wrote, made ready to keep; any part may be absent.</summary>
    internal sealed record WrittenParts(string? Title, string? Note, string? Body);

    /// <summary>
    /// The title with its ends trimmed, the note as a bookmark's comment is (trimmed, one kind of line
    /// ending, null when empty) and the body exactly as sent — or null when any is too long or holds a
    /// character Postgres cannot store.
    /// </summary>
    internal static WrittenParts? Written(string? title, string? note, string? body)
    {
        var trimmed = title?.Trim();
        var cleaned = note?.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (cleaned is { Length: 0 })
        {
            cleaned = null;
        }

        if (trimmed is { Length: > Limits.DraftTitle } || cleaned is { Length: > Limits.DraftNote } || body is { Length: > Limits.DraftBody })
        {
            return null;
        }

        if (new[] { trimmed, cleaned, body }.Any(part => part is not null && part.Contains('\0')))
        {
            return null;
        }

        return new WrittenParts(trimmed, cleaned, body);
    }

    /// <summary>
    /// Whether the account has room: for a new draft (<paramref name="made"/> is its time), under the
    /// count it keeps and the count it may start in a day — removed drafts counting for the day; for a
    /// body of <paramref name="body"/> characters, under the characters its drafts hold, not counting
    /// the one it replaces. A full account is a conflict; a busy day is too many requests.
    /// </summary>
    internal static async Task<BookmarkEndpoints.Refused?> Refusal(
        AccountsDbContext db,
        Guid account,
        Guid? replacing,
        int body,
        DateTimeOffset? made,
        CancellationToken cancellationToken)
    {
        var mine = db.Drafts.Where(d => d.AccountId == account);
        if (made is { } now)
        {
            if (await mine.CountAsync(cancellationToken) >= Limits.DraftsPerAccount)
            {
                return new BookmarkEndpoints.Refused(StatusCodes.Status409Conflict,
                    $"An account keeps at most {Limits.DraftsPerAccount:N0} drafts. Remove some to make room.");
            }

            if (await db.Drafts.IgnoreQueryFilters().CountAsync(d => d.AccountId == account && d.CreatedAt > now - Day, cancellationToken)
                >= Limits.DraftsPerDay)
            {
                return new BookmarkEndpoints.Refused(StatusCodes.Status429TooManyRequests,
                    $"An account starts at most {Limits.DraftsPerDay:N0} drafts a day.");
            }
        }

        if (body > 0)
        {
            var others = await mine.Where(d => d.Id != replacing).SumAsync(d => (long)d.BodyLength, cancellationToken);
            if (others + body > Limits.DraftCharactersPerAccount)
            {
                return new BookmarkEndpoints.Refused(StatusCodes.Status409Conflict,
                    $"An account's drafts hold at most {Limits.DraftCharactersPerAccount:N0} characters between them. Shorten or remove some to make room.");
            }
        }

        return null;
    }

    /// <summary>
    /// Keeps the draft's title and body as a version: written into the newest one while it is younger
    /// than <see cref="VersionWindow"/>, or as a new one — always, when <paramref name="fresh"/> — after
    /// which the oldest beyond <see cref="Limits.DraftVersionsKept"/> go. Runs inside the caller's
    /// transaction, and the new version is written with the caller's save.
    /// </summary>
    internal static async Task Keep(AccountsDbContext db, Draft draft, DateTimeOffset now, bool fresh, CancellationToken cancellationToken)
    {
        var versions = db.DraftVersions.Where(v => v.DraftId == draft.Id);
        if (!fresh)
        {
            var newest = await versions
                .OrderByDescending(v => v.StartedAt).ThenByDescending(v => v.Id)
                .Select(v => new { v.Id, v.StartedAt })
                .FirstOrDefaultAsync(cancellationToken);
            if (newest is not null && now - newest.StartedAt < VersionWindow)
            {
                await db.DraftVersions.Where(v => v.Id == newest.Id).ExecuteUpdateAsync(set => set
                    .SetProperty(v => v.Title, draft.Title)
                    .SetProperty(v => v.Body, draft.Body)
                    .SetProperty(v => v.BodyLength, draft.BodyLength)
                    .SetProperty(v => v.At, now), cancellationToken);
                return;
            }
        }

        var stale = await versions
            .OrderByDescending(v => v.StartedAt).ThenByDescending(v => v.Id)
            .Skip(Limits.DraftVersionsKept - 1)
            .Select(v => v.Id)
            .ToListAsync(cancellationToken);
        if (stale.Count > 0)
        {
            await db.DraftVersions.Where(v => stale.Contains(v.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        db.DraftVersions.Add(new DraftVersion
        {
            Id = Guid.CreateVersion7(),
            DraftId = draft.Id,
            Title = draft.Title,
            Body = draft.Body,
            BodyLength = draft.BodyLength,
            StartedAt = now,
            At = now,
        });
    }

    /// <summary>
    /// The account's live draft, locked until the caller's transaction ends, so that two changes to one
    /// draft are made one after the other and a save checks the revision it is about to replace.
    /// </summary>
    private static async Task<Draft?> Locked(AccountsDbContext db, Guid account, Guid id, CancellationToken cancellationToken) =>
        (await db.Drafts
            .FromSql($"SELECT * FROM draft WHERE id = {id} AND account_id = {account} AND deleted_at IS NULL FOR UPDATE")
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    /// <summary>Marks the draft changed, so the change feed carries it, without writing its text again.</summary>
    private static void Touch(AccountsDbContext db, Draft draft) =>
        db.Entry(draft).Property(d => d.UpdatedAt).IsModified = true;

    private static Task<List<DraftVerse>> Ordered(AccountsDbContext db, Guid draft, CancellationToken cancellationToken) =>
        db.DraftVerses
            .Where(v => v.DraftId == draft)
            .OrderBy(v => v.Position).ThenBy(v => v.AddedAt).ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);

    private static async Task<List<DraftVerseResponse>> Verses(AccountsDbContext db, Guid draft, CancellationToken cancellationToken) =>
        (await Ordered(db, draft, cancellationToken)).Select(Describe).ToList();

    private static bool Same(DraftVerse verse, BookmarkEndpoints.BookmarkAnchor anchor) =>
        verse.Book == anchor.Book && verse.Chapter == anchor.Chapter && verse.Verse == anchor.Verse &&
        verse.EndChapter == anchor.EndChapter && verse.EndVerse == anchor.EndVerse &&
        string.Equals(verse.Text, anchor.Text, StringComparison.OrdinalIgnoreCase);

    /// <summary>Numbers the verses from 0 in the order given, writing only the positions that moved.</summary>
    private static void Number(IReadOnlyList<DraftVerse> verses)
    {
        for (var i = 0; i < verses.Count; i++)
        {
            if (verses[i].Position != i)
            {
                verses[i].Position = i;
            }
        }
    }

    /// <summary>
    /// The verses named first, in the order named, then the rest in the order they were in, numbered
    /// from 0. A verse named that the draft does not have, or named twice, is passed over.
    /// </summary>
    internal static List<DraftVerse> Reorder(IReadOnlyList<DraftVerse> verses, IEnumerable<Guid> named)
    {
        var byId = verses.ToDictionary(v => v.Id);
        var ordered = new List<DraftVerse>();
        var placed = new HashSet<Guid>();
        foreach (var id in named)
        {
            if (byId.TryGetValue(id, out var verse) && placed.Add(id))
            {
                ordered.Add(verse);
            }
        }

        ordered.AddRange(verses.Where(v => !placed.Contains(v.Id)));
        Number(ordered);
        return ordered;
    }

    internal static readonly Expression<Func<Draft, DraftSummaryResponse>> Summary = d => new DraftSummaryResponse(
        d.Id, d.Title, d.Note, d.BodyLength, d.ContentRevision, d.Verses.Count, d.CreatedAt, d.UpdatedAt, d.ShareSlug, d.SharedAt);

    private static async Task<DraftSummaryResponse> Summarise(AccountsDbContext db, Draft draft, CancellationToken cancellationToken) =>
        new(draft.Id, draft.Title, draft.Note, draft.BodyLength, draft.ContentRevision,
            await db.DraftVerses.CountAsync(v => v.DraftId == draft.Id, cancellationToken), draft.CreatedAt, draft.UpdatedAt,
            draft.ShareSlug, draft.SharedAt);

    private static IResult NoDraft() => Results.NotFound(new ProblemResponse("There is no such draft."));

    private static IResult NoVersion() => Results.NotFound(new ProblemResponse("This draft has no such version."));

    private static IResult Conflict(Draft draft) => Results.Json(
        new DraftConflictResponse(
            "The draft was saved from somewhere else since this change was begun. Read it again, then save.",
            draft.ContentRevision,
            draft.UpdatedAt),
        statusCode: StatusCodes.Status409Conflict);

    private static IResult Refuse(BookmarkEndpoints.Refused refused) =>
        Results.Json(new ProblemResponse(refused.Problem), statusCode: refused.Status);

    private static DraftResponse Describe(Draft draft, IReadOnlyList<DraftVerseResponse> verses) => new(
        draft.Id,
        draft.Title,
        draft.Note,
        draft.Body,
        draft.BodyLength,
        draft.ContentRevision,
        verses,
        draft.CreatedAt,
        draft.UpdatedAt,
        draft.ShareSlug,
        draft.SharedAt);

    private static DraftVerseResponse Describe(DraftVerse verse) => new(
        verse.Id,
        BookReferences.Slug(verse.Book),
        verse.Chapter,
        verse.Verse,
        verse.EndChapter,
        verse.EndVerse,
        verse.Text,
        verse.Position,
        verse.AddedAt);
}

/// <summary>Any of them may be left out: a new draft can start empty.</summary>
internal record DraftCreate(string? Title, string? Note, string? Body);

/// <summary>
/// <c>ContentRevision</c> is required: the revision the change was made on. Whatever else is null is
/// left as it is; an empty <c>Note</c> removes the note, an empty <c>Title</c> leaves the draft unnamed.
/// </summary>
internal record DraftUpdate(long? ContentRevision, string? Title, string? Note, string? Body);

/// <summary>A passage to gather: as a bookmark is made, with the end left out for one verse.</summary>
internal record DraftVerseSent(string? Book, int Chapter, int Verse, int? EndChapter, int? EndVerse, string? Text);

/// <summary>The passages to gather, put at <c>Position</c> in the list, or at its end when that is left out.</summary>
internal record DraftVersesAdd(IReadOnlyList<DraftVerseSent>? Items, int? Position);

internal record DraftVerseOrder(IReadOnlyList<Guid>? Items);

internal record DraftRestore(long? ContentRevision);

/// <param name="ShareSlug">The slug of its public link while it is public; null while it is private.</param>
internal record DraftSummaryResponse(
    Guid Id,
    string Title,
    string? Note,
    int BodyLength,
    long ContentRevision,
    int VerseCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? ShareSlug,
    DateTimeOffset? SharedAt);

internal record DraftsResponse(IReadOnlyList<DraftSummaryResponse> Items);

internal record DraftVerseResponse(
    Guid Id,
    string Book,
    int Chapter,
    int Verse,
    int EndChapter,
    int EndVerse,
    string? Text,
    int Position,
    DateTimeOffset AddedAt);

internal record DraftVersesResponse(IReadOnlyList<DraftVerseResponse> Items);

internal record DraftResponse(
    Guid Id,
    string Title,
    string? Note,
    string Body,
    int BodyLength,
    long ContentRevision,
    IReadOnlyList<DraftVerseResponse> Verses,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? ShareSlug,
    DateTimeOffset? SharedAt);

/// <param name="ContentRevision">The draft's revision now: read the draft again and save on it.</param>
internal record DraftConflictResponse(string Message, long ContentRevision, DateTimeOffset UpdatedAt);

/// <param name="StartedAt">When the version was first kept.</param>
/// <param name="At">When it was last written: the text as it stood then.</param>
internal record DraftVersionSummaryResponse(Guid Id, string Title, int BodyLength, DateTimeOffset StartedAt, DateTimeOffset At);

internal record DraftVersionsResponse(IReadOnlyList<DraftVersionSummaryResponse> Items);

internal record DraftVersionResponse(Guid Id, string Title, string Body, int BodyLength, DateTimeOffset StartedAt, DateTimeOffset At);

/// <summary>Whether a draft is public: the slug of its link and when it was made public, both null while it is private.</summary>
internal record DraftShareResponse(string? ShareSlug, DateTimeOffset? SharedAt);

/// <summary>
/// A public draft as a friend reads it: what the author wrote and the name they go by, nothing else of
/// the draft or the account: no id, no note, no verses.
/// </summary>
internal record SharedDraftResponse(string Title, string Body, string Author, DateTimeOffset SharedAt, DateTimeOffset UpdatedAt);
