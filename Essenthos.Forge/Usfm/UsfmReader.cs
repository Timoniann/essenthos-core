using System.Text.RegularExpressions;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Strong;

namespace Essenthos.Core.Usfm;

/// <param name="Book">The three-letter code from <c>\id</c> — <c>GEN</c>, <c>TOB</c>, <c>DAG</c>.</param>
/// <param name="Name">
/// What the edition calls this book in its own language, from <c>\toc1</c> where there is one and
/// <c>\h</c> otherwise. Empty where it names it nowhere.
///
/// It is a title and not a verse, so it is not text — but it is the only place the edition says
/// anything in its own words about the book as a whole, and a Ukrainian pane headed "Genesis" is a
/// Ukrainian pane a Ukrainian reader has to translate back.
/// </param>
internal sealed record UsfmBook(string Book, IReadOnlyList<UsfmChapter> Chapters, string Name = "")
{
    /// <summary>
    /// The notes the edition printed on the book's title (<c>\mt</c>), in the order it printed them.
    /// They are about the book and stand before any verse, so no verse carries them.
    /// </summary>
    public IReadOnlyList<UsfmNote> TitleNotes { get; init; } = [];
}

internal sealed record UsfmChapter(int Number, IReadOnlyList<UsfmVerse> Verses)
{
    /// <summary>
    /// The notes the edition printed on the chapter's own headings — its label (<c>\cl</c>) and an
    /// acrostic letter over a stanza (<c>\qa</c>) — in the order it printed them. Biblica's Ukrainian
    /// addresses them as verse 0 of the psalm: they are about the chapter, so no verse carries them.
    /// </summary>
    public IReadOnlyList<UsfmHeadingNote> Notes { get; init; } = [];
}

/// <param name="Heading">The heading the note was printed on, as the edition prints it, without the note.</param>
internal sealed record UsfmHeadingNote(string Heading, UsfmNote Note);

/// <param name="Words">
/// Split on whitespace, with trailing punctuation moved into the word's trailer so that a word is
/// the word and not the word plus a comma. This is what the other Greek texts do, and a corpus
/// where one witness carries its punctuation and another does not is a corpus that cannot compare
/// them.
/// </param>
internal sealed record UsfmVerse(int Number, IReadOnlyList<UsfmWord> Words, string Label = "")
{
    /// <summary>
    /// The edition's note beside this verse, kept apart from scripture. A footnote is the edition
    /// explaining a word or reading; a cross-reference is the edition pointing elsewhere. Neither
    /// is a word the verse contains.
    /// </summary>
    public IReadOnlyList<UsfmNote> Notes { get; init; } = [];

    /// <summary>
    /// The addresses the edition prints for this verse in its own numbering, in the order it
    /// prints them, and empty for a text that numbers its verses the way it is stored.
    ///
    /// eBible renumbers a translation to the English scheme and then says so in the text: Luther
    /// writes <c>[30:1]</c> and the Elberfelder <c>(030:2)</c>, which is each edition recording the
    /// numbering its own readers hold. Taking it out of the words without keeping it would leave
    /// the German unable to say a chapter is numbered differently — and leaving it in would put
    /// "30" and "1" into the corpus as scripture.
    /// </summary>
    public IReadOnlyList<UsfmAddress> Stated { get; init; } = [];

    /// <summary>
    /// The verse holds words standing before the address it states for what follows them, so by the
    /// edition's own numbering it opens in an earlier verse than the one it states.
    /// </summary>
    public bool OpensBeforeItsStatedAddress { get; init; }

    /// <summary>
    /// The verse opens with a superscription the edition marks as one — a <c>\d</c> line before the
    /// chapter's first verse — which the reader holds and gives to this verse.
    /// </summary>
    public bool MarksASuperscription { get; init; }
}

/// <param name="Chapter">The chapter of the edition's own numbering, which need not be the row's.</param>
/// <param name="Number">The verse of it.</param>
internal readonly record struct UsfmAddress(int Chapter, int Number);

internal enum UsfmNoteKind
{
    Footnote,
    CrossReference,
}

/// <param name="AnchorWordPosition">
/// The one-based position of the last Scripture word before the source placed the marker, or
/// null when the marker comes before any word. This describes typography, not an interpretation
/// that the note explains only that word.
/// </param>
internal sealed record UsfmNote(UsfmNoteKind Kind, string Content, int? AnchorWordPosition = null);

internal sealed record UsfmWord(string Surface, string Trailer)
{
    /// <summary>
    /// The Strong number the edition tags this word with, canonical, where it tags exactly one.
    ///
    /// Null is silence twice over: an edition that tags nothing, and a tag naming several numbers
    /// at once. The Spanish writes <c>doce</c> as <c>H8147,H6240</c> — two and ten — and one
    /// number picked out of that pair would be this reader's choice printed as the edition's.
    /// </summary>
    public string? StrongNumber { get; init; }

    /// <summary>
    /// Which <c>\w</c> element of its book the word stands in, counting from one, and null outside one
    /// or across two: <c>\w EN el principio|strong="H7225"\w*</c> is three words and one tag, and
    /// the three render the number together rather than each on its own.
    /// </summary>
    public int? TagUnit { get; init; }

    /// <summary>
    /// Which of its verse's <c>\add</c> spans this word stands in, counting from one, and null
    /// where the edition marks nothing. The same field the Synodal's square brackets fill.
    /// </summary>
    public int? SuppliedSpan { get; init; }

    /// <summary>
    /// The edition starts a paragraph or a line before this word, and null where it marks nothing
    /// here. A paragraph mark stands on its own line before the text it opens, so it is carried to
    /// the first word that follows it, whichever verse that is in.
    /// </summary>
    public TextBreak? Break { get; init; }

    /// <summary>
    /// The word stands under a section heading (<c>\s</c>, <c>\ms</c>), which a reader told the
    /// headings are the editor's leaves out of the verse.
    /// </summary>
    public bool Heading { get; init; }

    /// <summary>The word stands in a psalm's superscription, the <c>\d</c> line before its first verse or at its very start.</summary>
    public bool Superscription { get; init; }
}

/// <summary>
/// Just enough USFM for the texts eBible publishes in it: Brenton's Septuagint, the Kulish
/// Ukrainian Bible, the German and Spanish translations, and the six English ones.
///
/// The file is markers at the start of a line and running text after them, and these use almost
/// none of the standard: <c>\id</c>, <c>\c</c>, <c>\v</c>, and a handful of paragraph marks that
/// carry no text of their own. Everything else — <c>\h</c>, <c>\toc</c>, <c>\mt</c> — is a title,
/// and titles are not verses.
///
/// This is deliberately not a USFM implementation. It reads the files that are here, and says so
/// loudly when it meets a marker it has not been told about, rather than dropping the text after
/// it and leaving a verse quietly short. That promise now covers markers standing inside a line as
/// well as at the start of one: the Ukrainian carries 204 footnotes and 2,079 spans marked as
/// spoken by Jesus, and a reader that only knew about line-initial markers would have put both
/// kinds of marker into the corpus as words, along with the footnotes' Ukrainian glosses.
///
/// Two inline markers carry a claim rather than only text, and both are kept. <c>\w …|strong="…"\w*</c>
/// is the edition naming the original-language word a word of its translation renders — 365,353 of
/// them in Luther 1912 and 390,758 in the Reina-Valera — and it is the only thing either text says
/// about the originals, so dropping it would leave the aligner as the sole route from German or
/// Spanish to Hebrew. <c>\add</c> is the translator marking a word the base text does not have,
/// which is the same claim the Synodal makes with square brackets and reaches the same column.
/// </summary>
internal static partial class UsfmReader
{
    /// <summary>
    /// Markers that introduce or interrupt a paragraph and carry no verse of their own. Text on
    /// their line belongs to the passage — a Psalm's superscription is <c>\d</c> and is part of the
    /// psalm — so their content is kept and attached to whatever verse is open.
    /// </summary>
    private static readonly HashSet<string> Passage =
    [
        "p", "m", "nb", "b", "q", "q1", "q2", "q3", "q4", "qc", "pi", "pi1", "pi2", "mi", "d", "s", "s1", "s2", "s3",
        "sp", "li", "li1", "li2", "li3",

        // An embedded letter or speech set as its own paragraph — its opening, body and closing —
        // which the unfoldingWord Literal Text uses in Deuteronomy; a centred paragraph, a deeper
        // item of a list and the lines of an embedded poem, which Biblica's Ukrainian uses.
        "pm", "pmo", "pmc", "pc", "li4", "qm", "qm1", "qm2",

        // The line over or under a list that belongs to it (Nova Bíblia Viva's "Jacó teve doze filhos." over
        // Jacob's sons), the closing of a letter (Slovo na cestu's "Váš Pavel"), a line of poetry set to the right
        // (Neno's refrain in Psalm 136) and an embedded paragraph set to the right (the people's "Amen!" after
        // each curse of Deuteronomy 27).
        "lh", "lf", "cls", "qr", "pmr",

        // The opening paragraph of a letter (the Tagalog's greeting at the head of each epistle) and a paragraph
        // set to the right (its people's "Amen!" after each curse of Deuteronomy 27).
        "po", "pr",
    ];

    /// <summary>
    /// A table's rows and cells. Inside a chapter a table is verses set out in columns — Neno lists the kings
    /// Joshua struck down as a table, the king in one cell and "mmoja" in the next — so its cells are words of
    /// the verse open; before the first chapter it belongs to a book's introduction, as the Segond's do, and is
    /// matter.
    /// </summary>
    private static readonly HashSet<string> TableCells = ["tr", "th1", "th2", "tc1", "tc2", "tc3", "tcr1", "tcr2"];

    /// <summary>
    /// The speakers' names an editor sets over the Song of Songs (<c>\sp</c>), which Biblica's editions note
    /// are a guess and no part of the text; dropped where the edition's headings are its editors'.
    /// </summary>
    private const string Speaker = "sp";

    /// <summary>
    /// Markers that are titles, notes or metadata: read and discarded. The two that name the book —
    /// <c>\h</c> and <c>\toc1</c> — are handled rather than discarded and so are not here, and
    /// neither are the book's printed titles, whose notes are kept.
    /// </summary>
    private static readonly HashSet<string> Matter =
    [
        "toc2", "toc3", "is", "is1", "ip", "imt", "rem", "ide", "usfm",

        // A book's introduction, its outline and the tables in it, which some editions print before
        // the first chapter: the Segond has a page of it before every book.
        "imt1", "imt2", "imt3", "ipi", "im", "ib", "ie", "iot", "io1", "io2",

        // References to other passages printed under a heading or over a section, and a heading over a
        // group of chapters: the Psalter's five books, which the World English Bible and the American
        // Standard print as "BOOK 1" over Psalms 1, 42, 73, 90 and 107. None is a word of the verse it
        // stands beside; read as passage, the American Standard's ended Psalms 41, 72, 89 and 106.
        "r", "mr", "ms", "ms1", "ms2",

        // The number a chapter is printed under where it is not the one it is filed under: the World
        // English Bible's Psalm 151 is one chapter printed as 151.
        "cp",

        // translationStudio's mark where one chunk of a translation ends and the next begins, which
        // the Indian Revised Version's releases keep on a line of its own as \s5 and the Arabic
        // Simplified Text as a bare \ts; and an outline entry with no level.
        "s5", "ts", "io",

        // The passages a section heading covers, printed under it, which the Arabic Simplified Text
        // does over every section; a footnote's paragraph mark stranded on a line of its own outside
        // any footnote, as the Malayalam IRV has once; and a speaker's name the Tamil IRV sets on a
        // line of its own over the Song of Songs — the bride, the bridegroom — which is the editor
        // saying who speaks and not a word of the song.
        "sr", "fp", "k",
    ];

    /// <summary>
    /// The headings an editor wrote over the text, where an edition prints them. In the older files
    /// here a <c>\s1</c> line is the text's own — the subscription the King James and the Kulish
    /// Bible print under an epistle — so it is kept; an edition that puts its publisher's section
    /// titles there says so, and they are dropped.
    /// </summary>
    private static readonly HashSet<string> Headings = ["s", "s1", "s2", "s3", "ms", "ms1"];

    /// <summary>
    /// The passage markers that start the text afresh, and how. A blank line between stanzas is a
    /// paragraph break as a reader sees one; a line of poetry and an item of a list start a new line
    /// inside it. <c>\nb</c> says the paragraph does not break and is absent for that reason, and a
    /// heading or a superscription opens nothing of its own.
    /// </summary>
    private static readonly Dictionary<string, TextBreak> Breaks = new(StringComparer.Ordinal)
    {
        ["p"] = TextBreak.Paragraph,
        ["m"] = TextBreak.Paragraph,
        ["pi"] = TextBreak.Paragraph,
        ["pi1"] = TextBreak.Paragraph,
        ["pi2"] = TextBreak.Paragraph,
        ["mi"] = TextBreak.Paragraph,
        ["pm"] = TextBreak.Paragraph,
        ["pmo"] = TextBreak.Paragraph,
        ["pmc"] = TextBreak.Paragraph,
        ["pc"] = TextBreak.Paragraph,
        ["li4"] = TextBreak.Line,
        ["qm1"] = TextBreak.Line,
        ["qm"] = TextBreak.Line,
        ["qm2"] = TextBreak.Line,
        ["b"] = TextBreak.Paragraph,
        ["q"] = TextBreak.Line,
        ["q1"] = TextBreak.Line,
        ["q2"] = TextBreak.Line,
        ["q3"] = TextBreak.Line,
        ["q4"] = TextBreak.Line,
        ["qc"] = TextBreak.Line,
        ["li"] = TextBreak.Line,
        ["li1"] = TextBreak.Line,
        ["li2"] = TextBreak.Line,
        ["li3"] = TextBreak.Line,
        ["lh"] = TextBreak.Paragraph,
        ["lf"] = TextBreak.Paragraph,
        ["cls"] = TextBreak.Paragraph,
        ["qr"] = TextBreak.Line,
        ["pmr"] = TextBreak.Paragraph,
        ["po"] = TextBreak.Paragraph,
        ["pr"] = TextBreak.Paragraph,
        ["tr"] = TextBreak.Line,
    };

    /// <summary>The marker of a psalm's superscription.</summary>
    private const string Superscription = "d";

    /// <summary>The book code of the Psalms.</summary>
    private const string Psalms = "PSA";

    /// <summary>
    /// The book's title as the edition prints it over the first chapter, at its levels. The title's
    /// words are not read — <c>\h</c> and <c>\toc1</c> name the book — but a note printed on it is.
    /// </summary>
    private static readonly HashSet<string> Titles = ["mt", "mt1", "mt2", "mt3"];

    /// <summary>
    /// A chapter's own headings: its label (<c>\cl</c>, "Псалом 9 (9–10)") and the letter of the
    /// alphabet over a stanza of Psalm 119 (<c>\qa</c>). Neither is a word of a verse; a note printed on
    /// one is the chapter's. A label before the first chapter names every chapter, so its note is the book's.
    /// </summary>
    private static readonly HashSet<string> ChapterHeadings = ["cl", "qa"];

    public static UsfmBook Read(string content) => Read(content, editorialHeadings: false);

    /// <param name="editorialHeadings">
    /// Whether the edition's section headings are its editor's, as the modern printings of the
    /// Segond, the Van Dyck and the Indian Revised Version are, rather than words of the text.
    /// </param>
    public static UsfmBook Read(string content, bool editorialHeadings)
    {
        string? book = null;
        var chapters = new List<UsfmChapter>();
        var verses = new List<UsfmVerse>();
        var words = new List<UsfmWord>();
        var notes = new List<UsfmNote>();
        var titleNotes = new List<UsfmNote>();
        var headingNotes = new List<UsfmHeadingNote>();
        var chapter = 0;
        var verse = 0;
        var label = string.Empty;
        var title = string.Empty;
        var running = new Running();
        var superscribed = false;
        var heading = false;
        var inTitle = false;
        TextBreak? pending = null;

        // A break waits for the first word after it, and two marks before one word are one break:
        // a blank line then a line of poetry opens a stanza, which is a paragraph.
        void Append(string text)
        {
            var before = words.Count;
            Words(text, words, notes, running);
            if (pending is { } opening && words.Count > before)
            {
                words[before] = words[before] with { Break = opening };
                pending = null;
            }

            for (var at = before; heading && at < words.Count; at++)
            {
                words[at] = words[at] with { Heading = true };
            }

            for (var at = before; inTitle && at < words.Count; at++)
            {
                words[at] = words[at] with { Superscription = true };
            }
        }

        void CloseVerse()
        {
            // Words collected before any verse opened are not dropped: they are a heading that
            // introduces the passage, and in the Psalms they are the superscription — 150 of them,
            // which the Greek numbers as part of the psalm. They stay in hand and become the head
            // of the verse that opens next. Silently losing them would be the worse answer, and
            // inventing a verse number for them would be worse still.
            if (verse == 0)
            {
                return;
            }

            if (words.Count > 0 || notes.Count > 0)
            {
                // In a psalm's first verse the words before the last address the edition prints are its superscription:
                // JPS 1917 prints Psalm 9:1's title and then (9-2) over the line after it.
                if (book == Psalms && verse == 1 && label.Length == 0 && running.OpensBefore
                    && running.WordsBeforeLast is var title and > 0 && title < words.Count)
                {
                    for (var at = 0; at < title; at++)
                    {
                        words[at] = words[at] with { Superscription = true };
                    }
                }

                verses.Add(new UsfmVerse(verse, [.. words], label)
                {
                    Notes = [.. notes],
                    Stated = running.OpensUnmarked && book == Psalms && verse == 1 && label.Length == 0
                             && running.Stated[0] != new UsfmAddress(chapter, verse)
                        ? [new UsfmAddress(chapter, verse), .. running.Stated]
                        : [.. running.Stated],
                    OpensBeforeItsStatedAddress = running.OpensBefore,
                    MarksASuperscription = superscribed,
                });
            }

            superscribed = false;

            words.Clear();
            notes.Clear();
            verse = 0;
            label = string.Empty;
            running.Close();
        }

        void CloseChapter()
        {
            CloseVerse();
            if (chapter > 0 && verses.Count > 0)
            {
                chapters.Add(new UsfmChapter(chapter, [.. verses]) { Notes = [.. headingNotes] });
            }

            // A heading with no verse after it in the whole chapter has nowhere to belong.
            words.Clear();
            notes.Clear();
            verses.Clear();
            headingNotes.Clear();
        }

        foreach (var line in Lines(content))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed[0] != '\\')
            {
                // A continuation line: the verse it belongs to is still open.
                Append(trimmed);
                continue;
            }

            var match = Marker().Match(trimmed);
            if (!match.Success)
            {
                throw new InvalidOperationException($"This is not a USFM marker: \"{trimmed}\"");
            }

            var name = match.Groups["marker"].Value;
            var rest = match.Groups["rest"].Value.Trim();
            heading = Headings.Contains(name);
            inTitle = false;

            switch (name)
            {
                case "id":
                    book = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    break;

                case "c":
                    CloseChapter();
                    chapter = int.Parse(rest.Split(' ')[0]);
                    break;

                case "v":
                    CloseVerse();
                    var space = rest.IndexOf(' ');
                    (verse, label) = Number(space < 0 ? rest : rest[..space]);
                    if (space >= 0)
                    {
                        Append(rest[(space + 1)..]);
                    }

                    break;

                // The running header comes first in the file and the table-of-contents name after
                // it, and the second is the better of the two: \h is set in capitals for the top
                // of a printed page, \toc1 is the book's name as it would be written.
                case "h":
                    title = title.Length == 0 ? rest : title;
                    break;

                case "toc1":
                    title = rest;
                    break;

                default:
                    if (editorialHeadings && (Headings.Contains(name) || name == Speaker))
                    {
                        break;
                    }

                    if (TableCells.Contains(name))
                    {
                        if (chapter > 0)
                        {
                            if (Breaks.TryGetValue(name, out var row))
                            {
                                pending = pending == TextBreak.Paragraph ? pending : row;
                            }

                            Append(rest);
                        }
                    }
                    else if (Titles.Contains(name))
                    {
                        titleNotes.AddRange(Note().Matches(rest).Select(note => ReadNote(note, null)));
                    }
                    else if (ChapterHeadings.Contains(name))
                    {
                        var printed = Note().Matches(rest).Select(note => ReadNote(note, null)).ToList();
                        if (chapter == 0)
                        {
                            titleNotes.AddRange(printed);
                        }
                        else
                        {
                            var printedOn = string.Join(' ', NoteMarker().Replace(Note().Replace(rest, " "), " ")
                                .Split(' ', StringSplitOptions.RemoveEmptyEntries));
                            headingNotes.AddRange(printed.Select(note => new UsfmHeadingNote(printedOn, note)));
                        }
                    }
                    else if (Passage.Contains(name))
                    {
                        // Before the first verse, or at its very start: the unfoldingWord Literal Text
                        // opens verse 1 and then its title in fifty psalms.
                        inTitle = name == Superscription && rest.Length > 0
                                  && (verse == 0 || (verse == 1 && words.All(word => word.Superscription)));
                        superscribed |= inTitle;
                        if (Breaks.TryGetValue(name, out var opening))
                        {
                            pending = pending == TextBreak.Paragraph ? pending : opening;
                        }

                        Append(rest);
                    }
                    else if (!Matter.Contains(name))
                    {
                        throw new InvalidOperationException(
                            $"Unknown USFM marker \\{name}. Decide whether it carries text before reading a " +
                            "file that uses it — a marker treated as matter drops whatever follows it.");
                    }

                    break;
            }
        }

        CloseChapter();

        return book is null
            ? throw new InvalidOperationException("The file has no \\id, so nothing says which book it is.")
            : new UsfmBook(book, chapters, title) { TitleNotes = titleNotes };
    }

    /// <summary>
    /// The file's lines, with a footnote that runs on to the next line read as one. The Indian Revised
    /// Version breaks one footnote of 2,956 across a paragraph, at Nehemiah 7:4, and its second line
    /// opens with the footnote's own <c>\fp</c>.
    /// </summary>
    private static IEnumerable<string> Lines(string content)
    {
        const string opening = "\\f ";
        const string closing = "\\f*";
        string? open = null;

        foreach (var line in content.Split('\n'))
        {
            var joined = open is null ? line : open + " " + line.Trim();
            if (Count(joined, opening) > Count(joined, closing))
            {
                open = joined.TrimEnd();
                continue;
            }

            open = null;
            foreach (var part in AtEachVerse(joined))
            {
                yield return part;
            }
        }

        if (open is not null)
        {
            foreach (var part in AtEachVerse(open))
            {
                yield return part;
            }
        }

        static int Count(string text, string marker)
        {
            var count = 0;
            for (var at = text.IndexOf(marker, StringComparison.Ordinal);
                 at >= 0;
                 at = text.IndexOf(marker, at + marker.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }
    }

    /// <summary>
    /// A line cut before each verse it opens after its start. eBible writes every verse on a line of its own;
    /// Paratext's own files, as Biblica publishes its Tagalog, run a paragraph's verses on one line after its
    /// marker (<c>\p \v 1 … \v 2 …</c>), which read as one line would leave the second verse marker among the
    /// words of the first. A verse marker inside a note is the note's and is not cut at.
    /// </summary>
    private static IEnumerable<string> AtEachVerse(string line)
    {
        if (line.Length <= VerseMarker.Length || !line.Contains(VerseMarker, StringComparison.Ordinal))
        {
            yield return line;
            yield break;
        }

        var notes = Note().Matches(line);
        var from = 0;
        for (var at = line.IndexOf(VerseMarker, 1, StringComparison.Ordinal);
             at > 0;
             at = line.IndexOf(VerseMarker, at + VerseMarker.Length, StringComparison.Ordinal))
        {
            if (notes.Any(note => at > note.Index && at < note.Index + note.Length))
            {
                continue;
            }

            yield return line[from..at];
            from = at;
        }

        yield return line[from..];
    }

    private const string VerseMarker = "\\v ";

    /// <summary>
    /// The superscription each chapter opens with, by chapter number, for the chapters that have
    /// one. A psalm's title is <c>\d</c> and stands before the first verse, which is where a printed
    /// Bible puts it and where no verse number can reach it.
    ///
    /// <see cref="Read"/> keeps those words and hands them to the verse that opens next, because a
    /// text loaded from a USFM file has to hold them somewhere and the alternative is inventing a
    /// verse number for them. This answers the other question — which words they are — for a caller
    /// that already has the text and wants the title apart from the body.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<UsfmWord>> Superscriptions(string content)
    {
        var titles = new Dictionary<int, IReadOnlyList<UsfmWord>>();
        var words = new List<UsfmWord>();
        var notes = new List<UsfmNote>();
        var running = new Running();
        var chapter = 0;
        var opened = false;
        var reading = false;

        void Close()
        {
            if (chapter > 0 && words.Count > 0)
            {
                titles[chapter] = [.. words];
            }

            words.Clear();
            notes.Clear();
            running.Close();
            reading = false;
        }

        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed[0] != '\\')
            {
                // A title written over more than one line: the marker opened it and this continues it.
                if (reading)
                {
                    Words(trimmed, words, notes, running);
                }

                continue;
            }

            var match = Marker().Match(trimmed);
            if (!match.Success)
            {
                throw new InvalidOperationException($"This is not a USFM marker: \"{trimmed}\"");
            }

            var rest = match.Groups["rest"].Value.Trim();
            var marker = match.Groups["marker"].Value;
            reading = false;

            switch (marker)
            {
                case "c":
                    Close();
                    chapter = int.Parse(rest.Split(' ')[0]);
                    opened = false;
                    break;

                case "v":
                    opened = true;
                    break;

                // A title after the chapter's first verse is a heading inside the psalm rather than
                // its superscription: Psalm 119 has twenty-two of them, one per letter of the
                // Hebrew alphabet, and no edition means them as the psalm's title.
                case "d":
                    if (!opened)
                    {
                        reading = true;
                        Words(rest, words, notes, running);
                    }

                    break;
            }
        }

        Close();
        return titles;
    }

    /// <summary>
    /// A verse number, and the letter after it where there is one.
    ///
    /// The Septuagint carries 317 of these — <c>50a</c>, <c>1b</c>, <c>1e</c> — mostly in Greek
    /// Esther, 1 Kings and Proverbs. They are how the Greek numbers material the Hebrew does not
    /// have: Genesis 31 runs 49, 50, 50a, 52, extending a verse rather than inventing one. Dropping
    /// the letter would collide two verses onto one number; dropping the verse would lose the text.
    /// </summary>
    private static (int Number, string Label) Number(string token)
    {
        var digits = 0;
        while (digits < token.Length && char.IsAsciiDigit(token[digits]))
        {
            digits++;
        }

        return digits == 0
            ? throw new InvalidOperationException($"\"{token}\" is not a verse number.")
            : (int.Parse(token[..digits]), token[digits..]);
    }

    /// <summary>
    /// What an annotated edition leaves open across the lines of one verse: the spans it has marked
    /// as supplied, which of them the run being read stands inside, and the addresses it has
    /// printed in its own numbering. A verse is written over as many lines as its paragraphs need,
    /// so none of these can be a local of the method that reads a line.
    /// </summary>
    private sealed class Running
    {
        private readonly List<UsfmAddress> stated = [];

        private int spans;

        private int tags;

        public int? Current { get; private set; }

        public int NextTag() => ++tags;

        public bool OpensBefore { get; private set; }

        /// <summary>
        /// Words stand before the first address the verse prints. In a psalm's first verse they are its superscription,
        /// which an edition that numbers it numbers 1, and eBible leaves that address unwritten where the file's number
        /// is the same: JPS 1917 prints Psalm 81:1 as its superscription and then <c>(81-2)</c>, so the verse holds its
        /// 81:1 and 81:2. Elsewhere eBible does not always set the address where the edition's verse begins (the
        /// Elberfelder's Numbers 30:1 prints <c>(030:2)</c> halfway through its own 30:2), so only the first verse of a
        /// psalm is read so.
        /// </summary>
        public bool OpensUnmarked { get; private set; }

        public IReadOnlyList<UsfmAddress> Stated => stated;

        public void Open() => Current = ++spans;

        public void CloseSpan() => Current = null;

        /// <summary>How many of the verse's words stand before the last address it prints after words, or 0.</summary>
        public int WordsBeforeLast { get; private set; }

        public void State(UsfmAddress address, bool afterWords, int words = 0)
        {
            OpensUnmarked |= stated.Count == 0 && afterWords;
            stated.Add(address);
            OpensBefore |= afterWords;
            WordsBeforeLast = afterWords ? words : WordsBeforeLast;
        }

        public void Close()
        {
            spans = 0;
            Current = null;
            OpensBefore = false;
            OpensUnmarked = false;
            WordsBeforeLast = 0;
            stated.Clear();
        }
    }

    /// <summary>
    /// The words of a run of text. Punctuation that trails a word goes into its trailer: Greek
    /// commas, the ano teleia, the full stop and the closing quote are marks on the sentence, not
    /// letters of the word, and a word that carries one cannot be matched against the same word
    /// in another witness that does not.
    ///
    /// The markers come out before anything is split, and what they claimed is remembered against
    /// the characters they stood over. Splitting each run between two markers on its own would put
    /// a word boundary wherever a marker closed, and the Reina-Valera closes one immediately before
    /// its full stops: <c>\w Erde|strong="H0776"\w*.</c> would be read as the word and then a lone
    /// full stop, which is the shape this reader gives an em-dash standing on its own.
    ///
    /// A tag over a phrase gives every word of the phrase its number — the Spanish tags
    /// <c>EN el principio</c> as one thing — which is the only way a per-word column can carry a
    /// claim made about a span, and is a reading of the edition rather than its own words.
    /// </summary>
    private static void Words(string text, List<UsfmWord> into, List<UsfmNote> notes, Running running)
    {
        foreach (Match note in Note().Matches(text))
        {
            var position = into.Count + WordsBefore(text[..note.Index]);
            notes.Add(ReadNote(note, position == 0 ? null : position));
        }

        AppendWords(Scripture(text), into, running);
    }

    /// <summary>
    /// The text of a run without its notes and the markers that only style it. USFM's <c>//</c> is a place a
    /// line may break when the line is set (the Tagalog marks 896 lines of poetry so, Neno a few table cells)
    /// and is no mark of the text: read as one it would stand in the verse as punctuation nobody printed.
    /// </summary>
    private static string Scripture(string text) =>
        Marked().Replace(Note().Replace(text, string.Empty), string.Empty).Replace(OptionalBreak, " ", StringComparison.Ordinal);

    private const string OptionalBreak = "//";

    /// <summary>
    /// Counts the printed words before a note with the same reader that writes words to the corpus.
    /// A whitespace split would count marker attributes and would drift from the position actually
    /// stored for tagged editions.
    /// </summary>
    private static int WordsBefore(string text)
    {
        var words = new List<UsfmWord>();
        AppendWords(Scripture(text), words, new Running());
        return words.Count;
    }

    private static void AppendWords(string scripture, List<UsfmWord> into, Running running)
    {
        var plain = new System.Text.StringBuilder(scripture.Length);
        var numbers = new List<string?>(scripture.Length);
        var spans = new List<int?>(scripture.Length);
        var units = new List<int?>(scripture.Length);
        var read = 0;

        void Keep(ReadOnlySpan<char> run, string? number, int? unit = null)
        {
            foreach (var character in run)
            {
                plain.Append(character);
                numbers.Add(number);
                spans.Add(running.Current);
                units.Add(unit);
            }
        }

        foreach (Match element in Element().Matches(scripture))
        {
            Keep(scripture.AsSpan(read, element.Index - read), null);
            read = element.Index + element.Length;

            if (element.Groups["surface"].Success)
            {
                Keep(element.Groups["surface"].ValueSpan, StrongNumbers.Normalize(element.Groups["strong"].Value), running.NextTag());
            }
            else if (element.Groups["chapter"].Success)
            {
                var before = new List<UsfmWord>();
                Split(plain.ToString(), numbers, spans, units, before);
                running.State(
                    new UsfmAddress(int.Parse(element.Groups["chapter"].Value), int.Parse(element.Groups["verse"].Value)),
                    into.Count > 0 || plain.ToString().Trim().Length > 0,
                    into.Count + before.Count);
            }
            else if (element.Groups["close"].Success)
            {
                running.CloseSpan();
            }
            else
            {
                running.Open();
            }
        }

        Keep(scripture.AsSpan(read), null);
        Split(plain.ToString(), numbers, spans, units, into);
    }

    /// <summary>
    /// Turns the structural notation inside a USFM note into its readable text without interpreting
    /// it. Markers such as <c>\\fr</c>, <c>\\ft</c> and <c>\\xt</c> say whether a run is a reference,
    /// note text or a quoted word; preserving their punctuation while presenting their labels would
    /// expose file format rather than the edition's note.
    /// </summary>
    private static UsfmNote ReadNote(Match note, int? anchorWordPosition)
    {
        var marker = note.Groups["note"].Value;
        var content = note.Value;
        var opening = content.IndexOfAny([' ', '\t']);
        var closing = content.LastIndexOf($"\\{marker}*", StringComparison.Ordinal);
        content = opening < 0 || closing <= opening ? string.Empty : content[(opening + 1)..closing];
        content = NoteMarker().Replace(NoteApparatus().Replace(content, string.Empty), " ");
        // A leading plus is USFM's caller, not the first character of the note. Kulish uses the
        // anonymous caller, which is exactly one plus and a space before every \ft run.
        content = content.TrimStart();
        if (content.StartsWith('+'))
        {
            content = content[1..].TrimStart();
        }
        content = string.Join(' ', content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (marker == Parenthesised && content.StartsWith('(') && content.EndsWith(')'))
        {
            content = content[1..^1].Trim();
        }

        if (content.Length == 0)
        {
            throw new InvalidOperationException($"The USFM {marker} note has no readable content: \"{note.Value}\".");
        }

        return new UsfmNote(
            marker == "f" ? UsfmNoteKind.Footnote : UsfmNoteKind.CrossReference,
            content,
            anchorWordPosition);
    }

    private static void Split(string text, List<string?> numbers, List<int?> spans, List<int?> units, List<UsfmWord> into)
    {
        if (text.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"A USFM marker stands inside this line, and it is neither a note nor a span of the text: " +
                $"\"{text.Trim()}\". Decide which of the two it is and add it to Note(), Marked() or " +
                "Element() before reading a file that uses it — a marker nobody has decided about is split "
                + "on whitespace and put in the corpus as words.");
        }

        var at = 0;
        while (at < text.Length)
        {
            while (at < text.Length && char.IsWhiteSpace(text[at]))
            {
                at++;
            }

            var start = at;
            while (at < text.Length && !char.IsWhiteSpace(text[at]))
            {
                at++;
            }

            if (at == start)
            {
                break;
            }

            var token = text[start..at];
            var end = token.Length;
            while (end > 0 && !OfTheWord(token[end - 1]))
            {
                end--;
            }

            if (end == 0)
            {
                // Punctuation standing alone belongs to the word before it.
                if (into.Count > 0)
                {
                    into[^1] = into[^1] with { Trailer = into[^1].Trailer + token + " " };
                }

                continue;
            }

            into.Add(new UsfmWord(token[..end], token[end..] + " ")
            {
                StrongNumber = Only(numbers, start, start + end),
                SuppliedSpan = Only(spans, start, start + end),
                TagUnit = Only(units, start, start + end),
            });
        }
    }

    /// <summary>
    /// Whether a character belongs to the word it ends rather than to the punctuation after it: a
    /// letter or a digit, the modifier apostrophe, and a mark written over or under the letter before
    /// it. Devanagari writes most of its vowels as marks — का is क with ा — and Arabic its vowels and
    /// case endings, so a word that ends in one is a word and not a word and a stray mark.
    /// </summary>
    private static bool OfTheWord(char character) =>
        char.IsLetterOrDigit(character)
        || character == 'ʼ'
        || char.GetUnicodeCategory(character) is System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.SpacingCombiningMark
            or System.Globalization.UnicodeCategory.EnclosingMark;

    /// <summary>
    /// The one thing an edition marked the letters of this word with, and null where it marked
    /// nothing or more than one thing.
    ///
    /// A word is not the same span as a tag. The opening quotation mark of <c>„\w Wort|…\w*</c>
    /// stands outside the tag and belongs to the token, so reading the first letter alone would
    /// lose the number on 2,043 German words and 10,121 Spanish ones — and where a token really
    /// does straddle two tags, the edition made two claims about it and neither of them is that
    /// this word renders that one.
    /// </summary>
    private static T Only<T>(List<T> marks, int from, int to)
    {
        var same = EqualityComparer<T>.Default;
        var found = default(T)!;
        var any = false;

        for (var at = from; at < to; at++)
        {
            if (same.Equals(marks[at], default!))
            {
                continue;
            }

            if (any && !same.Equals(found, marks[at]))
            {
                return default!;
            }

            found = marks[at];
            any = true;
        }

        return found;
    }

    [GeneratedRegex(@"^\\(?<marker>[a-z][a-z0-9]*)\*?(?<rest>.*)$")]
    private static partial Regex Marker();

    /// <summary>
    /// An inline marker that carries a claim about the words it encloses, rather than only the
    /// words: the Strong number the edition tags a span with, and the opening and closing of a span
    /// the translator marks as supplied.
    ///
    /// The attributes are matched as a whole and only <c>strong</c> is read out of them, because
    /// USFM allows a list — <c>\w word|lemma="x" strong="H1"\w*</c> — and a reader that assumed the
    /// number stood alone would silently take a lemma for one the first time it met a file that
    /// carried both.
    ///
    /// The leading <c>+</c> is USFM's mark for a character marker standing inside another one, and
    /// the Reina-Valera uses it three times, for a tagged word inside a supplied span. Three
    /// occurrences in 390,758 are exactly the kind of thing a reader meets after it has been
    /// trusted, so they are read rather than left to the refusal.
    ///
    /// The third alternative is not a marker at all: it is a chapter and verse in brackets, written
    /// into the running text, which is how eBible records the numbering an edition follows where it
    /// has renumbered the file to the English one. Luther writes 357 of them as <c>[30:1]</c> and
    /// the Elberfelder 261 as <c>(030:2)</c>. Only the two-part form counts — a bare number in
    /// brackets is a footnote mark or a variant, and neither is an address. Brenton and the Kulish
    /// Bible write neither form anywhere, so nothing they hold changes by this being read.
    /// </summary>
    [GeneratedRegex(
        @"\\\+?w (?<surface>[^|\\]*)\|(?:[^\\]*?strong=""(?<strong>[^""]*)"")?[^\\]*\\\+?w\*"
        + @"|\\\+?add(?<close>\*)?"
        + @"|[\[(](?<chapter>\d{1,3})[:-](?<verse>\d{1,3})[\])]")]
    private static partial Regex Element();

    /// <summary>
    /// A footnote or a cross reference, from its opening marker to its closing one.
    ///
    /// The whole span leaves the text rather than becoming scripture: it is the editor writing
    /// about the verse, in a language and a register that are not the verse's — Kulish glosses
    /// Едом as *Червоний* and Егова-Нїссі as *Господь-прапор* — and a corpus that tokenised it
    /// would have those standing in Genesis as words nobody wrote there. Nothing here models a
    /// note, and inventing a place for one on the way past would be worse than dropping it: it
    /// would be a claim about the text made by a regex. Its readable text is retained by
    /// <see cref="ReadNote"/> as a source-attributed note on its verse, or on the book where the
    /// edition printed it on the title.
    ///
    /// <para>
    /// The Indian Revised Version prints its cross references in the running text instead, in
    /// brackets set bold italic — <c>\bdit (इब्रा. 1:10, इब्रा. 11:3) \bdit*</c> after Genesis 1:1 —
    /// and uses the marker for nothing else: all 2,519 of them are a bracketed list of passages. They
    /// are read as the cross references they are, without the brackets.
    /// </para>
    /// </summary>
    [GeneratedRegex(@"\\(?<note>f|x|bdit)\s.*?\\\k<note>\*")]
    private static partial Regex Note();

    /// <summary>The marker the Indian Revised Version sets its bracketed cross references in.</summary>
    private const string Parenthesised = "bdit";

    [GeneratedRegex(@"\\\+?[a-z][a-z0-9]*\*?")]
    private static partial Regex NoteMarker();

    /// <summary>
    /// What a note carries for the program that typeset it and not for its reader: the category an editor
    /// filed it under (<c>\cat dup\cat*</c>, a note the Tagalog prints twice) and the address a reference in it
    /// links to (<c>talata 14|1CH 15:14</c>, "verse 14" linked to 1 Chronicles 15:14). The words before the
    /// bar are the note's.
    /// </summary>
    [GeneratedRegex(@"\\cat\s[^\\]*\\cat\*|\|[1-4A-Z][A-Z0-9]{2} \d+(?::\d+)?(?:[-–‑]\d+(?::\d+)?)?")]
    private static partial Regex NoteApparatus();

    /// <summary>
    /// A character marker wrapping words of the text rather than words about it. Only the marker
    /// leaves and the words stay.
    ///
    /// <c>\wj</c> is the edition saying that what it encloses is spoken by Jesus, and the Ukrainian
    /// marks 2,079 spans that way; treating it like a note would take most of the Gospels out of
    /// the corpus. Nothing here records who speaks, so what is lost is the claim and not the text,
    /// which is the right way round to lose something.
    ///
    /// <c>\qs</c> is Selah, which the American Standard Version and the World English Bible each
    /// mark 74 times. It is a word of the psalm and not a note about it — BHSA holds it as a word of
    /// the Hebrew — so the marker goes and the word stays. <c>\bk</c> is the title of a book quoted
    /// inside a verse, which the World English Bible uses twice, for the Book of the Wars of the
    /// LORD; the title is part of the sentence that names it.
    ///
    /// <c>\nd</c> is the divine name set in small capitals, which is how a printed King James tells
    /// the tetragrammaton apart from <em>Lord</em>. The letters are the word and the capitals are
    /// the typography, so the marker goes and the word stays, spelled as the edition spells it.
    ///
    /// <c>\it</c>, <c>\k</c> and <c>\tl</c> are italics, a keyword and a transliteration, which the
    /// Indian Revised Version sets over words of its own verses, and <c>\ord</c> the raised letters
    /// of an ordinal: typography again, over letters that are the text's. <c>\sc</c> is small
    /// capitals, which Biblica's Ukrainian sets the inscription over the cross in, and <c>\bd</c> bold,
    /// which the Telugu IRV sets over a word of its own. <c>\litl</c> is the total an item of a list carries,
    /// set apart to the right — the Tagalog's thirty gold dishes of Ezra 1 — and is a word of the verse. <c>\em</c> is
    /// emphasis, which the Elberfelder of bibelkommentare.de sets over a word the original stresses ("an <em>einen</em>
    /// Ort", Genesis 1:9): typography over a word of the verse.
    /// </summary>
    [GeneratedRegex(@"\\\+?(?:wj|qs|bk|nd|it|bd|k|tl|ord|sc|litl|em)\*?")]
    private static partial Regex Marked();
}
