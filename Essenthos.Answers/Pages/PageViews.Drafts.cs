using System.Text.RegularExpressions;

namespace Essenthos.Core.Pages;

/// <summary>A public draft as its link preview shows it: its title, its words, and who wrote it.</summary>
internal sealed record SharedDraftPreview(string Title, string Body, string Author);

/// <summary>
/// Finds the public draft at a slug. The drafts live in the accounts database, which the page server
/// does not read itself: the API that owns it answers.
/// </summary>
internal interface ISharedDrafts
{
    Task<SharedDraftPreview?> Find(string slug, CancellationToken cancellationToken);
}

internal static partial class PageViews
{
    /// <summary>
    /// A draft its author made public, as a link preview and a reader without the script see it: the
    /// title, the author and the opening words. Never indexed: the link is shared by hand, and the
    /// author can withdraw it.
    /// </summary>
    public static PageContent SharedDraft(SiteLanguage language, PageWording t, PageAddress address, SharedDraftPreview draft)
    {
        var title = draft.Title.Trim() is { Length: > 0 } named ? named : t.Text("page.sharedDraft.untitled");
        var opening = MarkdownPlain(draft.Body);
        var description = opening.Length > 0 ? opening : t.Text("page.sharedDraft.description", ("author", draft.Author));
        var body = Open(language)
            .Element("h1", title)
            .Element("p", t.Text("page.sharedDraft.by", ("author", draft.Author)))
            .Element("p", Shortened(opening, SharedDraftOpening))
            .Close("article");
        return Page(StatusCodes.Status200OK, t.Titled(title), title, description, body) with
        {
            Indexed = false,
            Type = "article",
            PageType = "Article",
        };
    }

    /// <summary>How much of a shared draft's opening the server's copy carries: a preview, never the draft.</summary>
    private const int SharedDraftOpening = 600;

    /// <summary>
    /// Markdown as the words a reader sees, on one line: marks, link addresses, quote and list markers,
    /// table rules and inline tags taken out, so that a preview starts with the author's first sentence.
    /// </summary>
    public static string MarkdownPlain(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n')
            .Select(line => BlockMark().Replace(line, ""))
            .Where(line => !TableRule().IsMatch(line))
            .Select(line => line.Replace('|', ' '));
        var text = string.Join(' ', lines);
        text = Image().Replace(text, "");
        text = LinkText().Replace(text, "$1");
        text = Tag().Replace(text, "");
        text = Emphasis().Replace(text, "");
        text = Escaped().Replace(text, "$1");
        return PageHtml.Plain(text);
    }

    [GeneratedRegex(@"^\s*(?:(?:>\s?)+|#{1,6}\s+|[-+*]\s+(?:\[[ xX]\]\s+)?|\d+[.)]\s+|\[!\w+\]\s*)+")]
    private static partial Regex BlockMark();

    [GeneratedRegex(@"^\s*\|?\s*:?-{3,}:?\s*(?:\|\s*:?-{3,}:?\s*)*\|?\s*$|^\s*(?:-{3,}|\*{3,}|_{3,})\s*$")]
    private static partial Regex TableRule();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"\[((?:\\.|[^\]\\])*)\]\([^)]*\)")]
    private static partial Regex LinkText();

    [GeneratedRegex(@"</?[a-zA-Z][^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"(?<![\\\w])(?:\*{1,3}|_{1,3}|~~|`)|(?<!\\)(?:\*{1,3}|_{1,3}|~~|`)(?![\w])")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"\\([\\`*_{}\[\]()#+\-.!>|~])")]
    private static partial Regex Escaped();
}
