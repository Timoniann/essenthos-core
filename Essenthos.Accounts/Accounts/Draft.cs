namespace Essenthos.Core.Accounts;

/// <summary>
/// A reader's own writing in progress — a study, a sermon — in Markdown, with the verses it is built
/// on kept beside it. Private: only its author reads it. Publishing one is a later thing and not this.
///
/// Two numbers move on a draft and they answer different questions. <see cref="Revision"/> is the
/// change feed's, from the one sequence every synchronised row shares, and moves on any change — the
/// verses included — so a second device learns the draft changed. <see cref="ContentRevision"/> moves
/// only when the title, note or body is saved, and is what a save names as the draft it was editing:
/// a save made over a newer one is refused rather than written over it, while a verse added from
/// another window does not stand in the way of the text being saved.
/// </summary>
public class Draft : ISoftDeleted
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    /// <summary>What the author calls it; empty until they name it.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>A line or two about it, for the list of drafts; null when there is none.</summary>
    public string? Note { get; set; }

    /// <summary>The writing itself, in Markdown, as the editor sent it.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>
    /// The length of <see cref="Body"/> in characters, kept beside it so that what an account holds
    /// between its drafts is summed without reading every body.
    /// </summary>
    public int BodyLength { get; set; }

    /// <summary>1 when made, and one more on every save of the title, note or body.</summary>
    public long ContentRevision { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When anything in it last changed — its text or its verses.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    public long Revision { get; set; }

    /// <summary>When the author removed it; null while it is one of theirs.</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// The unguessable part of the address a friend reads the draft at while the author has made it
    /// public; null while it is private. Made private again it loses the slug, and made public once
    /// more it is given a new one, so whoever held the old link cannot read it again.
    /// </summary>
    public string? ShareSlug { get; set; }

    /// <summary>When the author last made it public; null while it is private.</summary>
    public DateTimeOffset? SharedAt { get; set; }

    /// <summary>The verses gathered for it, in no particular order: <see cref="DraftVerse.Position"/> orders them.</summary>
    public List<DraftVerse> Verses { get; set; } = [];

    Guid IRevised.Owner => AccountId;

    public void Forget(DateTimeOffset at)
    {
        DeletedAt = at;
        Title = string.Empty;
        Note = null;
        Body = string.Empty;
        BodyLength = 0;
        ShareSlug = null;
        SharedAt = null;
    }

    public override string ToString() => $"Draft({Id}, \"{Title}\", {BodyLength} characters)";
}

/// <summary>
/// One passage gathered for a draft: a verse or a run of verses, addressed canonically as a
/// <see cref="Bookmark"/> is — book, chapter and verse in the shared frame, never a corpus row id, so
/// no corpus release can move it — and inside one book.
/// </summary>
public class DraftVerse
{
    public Guid Id { get; set; }

    public Guid DraftId { get; set; }

    /// <summary>The text it was gathered from, by its slug, when it is about one wording; null for the passage itself.</summary>
    public string? Text { get; set; }

    /// <summary>The canonical book ordinal: Genesis is 1, Matthew 40.</summary>
    public int Book { get; set; }

    public int Chapter { get; set; }

    public int Verse { get; set; }

    public int EndChapter { get; set; }

    public int EndVerse { get; set; }

    /// <summary>Where it stands in the draft's list, from 0.</summary>
    public int Position { get; set; }

    public DateTimeOffset AddedAt { get; set; }

    public override string ToString() => $"DraftVerse({Id}, {Book} {Chapter}:{Verse}-{EndChapter}:{EndVerse}, at {Position})";
}

/// <summary>
/// The draft's title and body as they stood at the end of one stretch of writing, to look back at or go
/// back to. A save writes into the newest version until it is <see cref="Limits.DraftVersionMinutes"/>
/// minutes old and starts a new one after that, so the newest is always the text as saved; a draft keeps
/// its <see cref="Limits.DraftVersionsKept"/> latest.
/// </summary>
public class DraftVersion
{
    public Guid Id { get; set; }

    public Guid DraftId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public int BodyLength { get; set; }

    /// <summary>When it was first kept; saves within <see cref="Limits.DraftVersionMinutes"/> minutes of it write into it.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When it was last written: the text as it stood then.</summary>
    public DateTimeOffset At { get; set; }

    public override string ToString() => $"DraftVersion({Id}, {At:u}, {BodyLength} characters)";
}
