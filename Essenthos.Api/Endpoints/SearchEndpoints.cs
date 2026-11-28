using Essenthos.Core.Corpus;
﻿using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// Search over the text of one corpus.
///
/// A verse matches when **every** term matches some word in it. That is the granularity the
/// corpus is stored at — one row per word — and it is also the honest one: this is a word search
/// over a word-level corpus, not a phrase search pretending the verses are strings.
///
/// Every term is matched against the word's folded form, so a search for <c>bereshit</c> in
/// unpointed letters finds <c>בְּרֵאשִׁית</c> and <c>θεος</c> finds <c>Θεὸς</c>. Nobody types the
/// points and nobody types the accents, so neither is searched. <see cref="WordFolding"/> does the
/// folding for both the stored word and the typed term, which is the only way the two can be
/// guaranteed to agree.
///
/// A search runs over the whole corpus unless it is narrowed: <c>testament</c>, <c>fromBook</c> and
/// <c>toBook</c>, and <c>book</c> as one book or several. They narrow each other, so a gospel range
/// inside the New Testament is both. Narrowing in the caller instead would mean 27 requests whose
/// totals and paging cannot honestly be added up.
///
/// A term matches a stored word first, then the word as it is printed, then part of one. The
/// middle step is there because a row is a morpheme: Hebrew writes the preposition and the article
/// onto the noun, so בְּרֵאשִׁית is two rows and one printed word, and a reader typing what the page
/// shows is typing something no single row contains. The response says per term which of the three
/// happened — a search that silently changes what it did is a search whose results cannot be read.
/// <c>match</c> decides how far that goes: <c>whole</c> refuses the widening and <c>substring</c>
/// asks for it outright.
/// </summary>
internal static class SearchEndpoints
{
    /// <summary>A page bigger than this is a download, and there is an endpoint for reading text.</summary>
    private const int MostPerPage = 100;

    /// <summary>
    /// Languages printed without spaces between words. A row of such a text is only where a tagger
    /// divided the line — the Chinese Union Version's are FHL's Strong-number spans, 天 and 地 apart in
    /// Genesis 1:1 and 於是女人 as one — so a reader's word may be two rows or part of one. A term is
    /// matched there against the characters of the line as printed between two marks of punctuation.
    /// </summary>
    private static readonly HashSet<string> Unspaced = new(["zho"], StringComparer.Ordinal);

    /// <summary>Whether the language is printed without spaces between words (<see cref="Unspaced"/>).</summary>
    internal static bool IsUnspaced(string language) => Unspaced.Contains(language);

    /// <summary>The verses of a text printed without spaces whose line holds every term, within the scope.</summary>
    internal static IQueryable<int> UnspacedVerses(
        AppDbContext db, int textId, string language, IReadOnlyList<string> terms, SearchScope scope)
    {
        IQueryable<int>? verses = null;
        foreach (var term in terms)
        {
            var words = Within(db.Words.Where(w => w.TextId == textId && w.NormalisedText != null), scope);
            var these = VersesPrinting(words, WordFolding.Fold(term, language));
            verses = verses is null ? these : verses.Intersect(these);
        }

        return verses ?? db.Verses.Where(_ => false).Select(v => v.Id);
    }

    /// <summary>What stands in the line for a mark of punctuation, which no typed term holds.</summary>
    private const char PunctuationBreak = '\n';

    /// <summary>
    /// The books the scope allows, as bounds on the canonical ordinal where it is a range and a
    /// list only where books were named: a testament is 27 or 39 ordinals, and two comparisons
    /// read the index where a list of that size does not.
    /// </summary>
    private static IQueryable<Word> Within(IQueryable<Word> words, SearchScope scope)
    {
        if (scope.From is { } first)
        {
            words = words.Where(w => w.Verse!.Book!.CanonicalOrdinal >= first);
        }

        if (scope.To is { } last)
        {
            words = words.Where(w => w.Verse!.Book!.CanonicalOrdinal <= last);
        }

        if (scope.Books is not { Count: > 0 } named)
        {
            return words;
        }

        var ordinals = named.ToArray();
        return ordinals.Length == 1
            ? words.Where(w => w.Verse!.Book!.CanonicalOrdinal == ordinals[0])
            : words.Where(w => ordinals.Contains(w.Verse!.Book!.CanonicalOrdinal));
    }

    public static void MapSearch(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/search", async (
            [FromQuery] string? q,
            [FromQuery] string? corpus,
            [FromQuery] string? book,
            [FromQuery] string? fromBook,
            [FromQuery] string? toBook,
            [FromQuery] string? testament,
            [FromQuery] string? match,
            [FromQuery] int? skip,
            [FromQuery] int? take,
            AppDbContext db,
            ICanonIndex index,
            WordForms forms,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(q))
            {
                return Results.BadRequest(new ProblemResponse(SearchTerms.FormatHint()));
            }

            var terms = SearchTerms.Parse(q);

            var text = corpus is { Length: > 0 }
                ? await index.Text(corpus, cancellationToken)
                : (await index.Texts(cancellationToken)).FirstOrDefault();

            if (text is null)
            {
                return ApiResults.NotFound(
                    $"There is no text \"{corpus}\". Ask /v1/corpora for the ones this corpus holds.");
            }

            var (scope, hint) = SearchScope.Resolve(book, fromBook, toBook, testament);
            if (scope is null)
            {
                return ApiResults.NotFound(hint!);
            }

            var (widening, widenHint) = SearchScope.ResolveWidening(match);
            if (widenHint is not null)
            {
                return Results.BadRequest(new ProblemResponse(widenHint));
            }

            // Punctuation alone, a dash or a quotation mark, is no word: no verse holds it, as none holds
            // a word the text does not print.
            if (terms.Length == 0)
            {
                return Results.Ok(SearchResultsResponse.Nothing(Math.Max(0, skip ?? 0)));
            }

            var language = await db.Texts.Where(t => t.Id == text.Id).Select(t => t.Language)
                .FirstAsync(cancellationToken);

            // A character of Chinese is a word's worth of meaning, so a single one is a search there.
            if (widening == SearchWidening.PartOfAWord && !Unspaced.Contains(language) &&
                terms.FirstOrDefault(term => term.Length < SearchTerms.ShortestPart) is { } tooShort)
            {
                return Results.BadRequest(new ProblemResponse(SearchTerms.ShortPartHint(tooShort)));
            }

            if (!Unspaced.Contains(language))
            {
                var spellings = await forms.Of(text.Id, cancellationToken);
                return Results.Ok(await VerseSearch.Search(
                    db, text.Id, text.Slug, language, TypedQuery.Parse(q), scope, widening,
                    Math.Max(0, skip ?? 0), Math.Clamp(take ?? 20, 1, MostPerPage), cancellationToken,
                    language is "rus" or "ukr" ? spellings : null, spellings.Letters));
            }

            // Every term narrows the set of verses. Each is resolved on its own so that the
            // response can say how each one was matched, and so that one term falling back to a
            // substring does not quietly change how the others were read.
            var matched = new List<SearchTerm>(terms.Length);
            IQueryable<int>? verses = null;
            var unspaced = Unspaced.Contains(language);

            foreach (var term in terms)
            {
                var folded = WordFolding.Fold(term, language);
                var words = Within(db.Words.Where(w => w.TextId == text.Id && w.NormalisedText != null), scope);

                if (unspaced)
                {
                    matched.Add(new SearchTerm(term, TermMatching.Printed, folded));
                    var inThisTerm = VersesPrinting(words, folded);
                    verses = verses is null ? inThisTerm : verses.Intersect(inThisTerm);
                    continue;
                }

                var whole = words.Where(w => w.NormalisedText == folded);
                var matching = TermMatching.Folded;

                if (widening == SearchWidening.PartOfAWord)
                {
                    // Asked for outright, so the two narrower readings are not tried at all: a
                    // reader who wants part of a word does not want to be told a whole one answered.
                    whole = words.Where(w => EF.Functions.Like(w.NormalisedText!, LikePatterns.Containing(folded)));
                    matching = TermMatching.Substring;
                }

                if (matching == TermMatching.Folded && !await whole.AnyAsync(cancellationToken))
                {
                    // No row is that word. It may still be a word of the text: a row is a morpheme,
                    // and Hebrew prints several of them together, so בראשית is two rows and one
                    // printed word. Ask that before falling back to a substring, or the commonest
                    // noun phrase in the Hebrew Bible is findable only as a fragment of a longer
                    // word somewhere else.
                    whole = words.Where(w => w.GraphicalText == folded);
                    matching = TermMatching.Printed;
                }

                if (matching == TermMatching.Printed
                    && widening == SearchWidening.AsFarAsNeeded
                    && folded.Length >= SearchTerms.ShortestPart
                    && !await whole.AnyAsync(cancellationToken))
                {
                    // Nothing in the corpus is that word, printed or stored. Try it as part of one
                    // before giving up: a reader typing "beginn" means "beginning", and answering
                    // nothing is worse than answering something and saying what was done. A caller
                    // who asked for whole words only is answered nothing, which is what they asked.
                    var pattern = LikePatterns.Containing(folded);
                    whole = words.Where(w => EF.Functions.Like(w.NormalisedText!, pattern));
                    matching = TermMatching.Substring;
                }

                matched.Add(new SearchTerm(term, matching, folded));
                var forThisTerm = whole.Select(w => w.VerseId).Distinct();
                verses = verses is null ? forThisTerm : verses.Intersect(forThisTerm);
            }

            var total = await verses!.CountAsync(cancellationToken);
            var page = await db.Verses
                .Where(v => verses!.Contains(v.Id))
                .OrderBy(v => v.Book!.CanonicalOrdinal).ThenBy(v => v.ChapterNumber)
                .ThenBy(v => v.Sequence).ThenBy(v => v.Number).ThenBy(v => v.Label)
                .Skip(Math.Max(0, skip ?? 0))
                .Take(Math.Clamp(take ?? 20, 1, MostPerPage))
                .Select(v => new
                {
                    v.Id,
                    Ordinal = v.Book!.CanonicalOrdinal,
                    v.ChapterNumber,
                    v.Number,
                    v.Label,
                    Frame = v.References
                        .Where(r => r.IsPrimary && r.CanonicalBook == v.Book!.CanonicalOrdinal)
                        .Select(r => new { r.CanonicalChapter, r.CanonicalVerse })
                        .FirstOrDefault(),
                    Words = v.Words.OrderBy(w => w.Position)
                        .Select(w => new { w.Surface, w.Trailer, w.NormalisedText, w.GraphicalText })
                        .ToList(),
                })
                .ToListAsync(cancellationToken);

            var wanted = matched.ToList();
            var marked = unspaced
                ? page.ToDictionary(verse => verse.Id, verse => CharactersMatched(
                    [.. verse.Words.Select(word => (word.NormalisedText, word.Trailer))], [.. wanted.Select(term => term.Match)]))
                : null;

            return Results.Ok(new SearchResultsResponse(
                total,
                Math.Max(0, skip ?? 0),
                page.Count,
                [
                    .. page.Select(verse => new SearchHitResponse(
                        text.Slug,
                        new BookRefResponse(
                            verse.Ordinal, BookReferences.Name(verse.Ordinal), BookReferences.Slug(verse.Ordinal)),
                        verse.ChapterNumber,
                        verse.Number,
                        Snippets.Build(verse.Words.Select((word, at) => (
                            word.Surface,
                            word.Trailer,
                            Matched: marked is not null
                                ? marked[verse.Id].Contains(at)
                                : word.NormalisedText is { } folded && wanted.Any(term =>
                                term.Matching switch
                                {
                                    // Every row of the run carries the run's form, so marking on it
                                    // marks the whole printed word rather than the morpheme that
                                    // happens to spell the term.
                                    TermMatching.Printed => word.GraphicalText == term.Match,
                                    TermMatching.Folded => folded == term.Match,
                                    _ => folded.Contains(term.Match, StringComparison.Ordinal),
                                })))),
                        verse.Label)
                    {
                        CanonicalChapter = verse.Frame?.CanonicalChapter,
                        CanonicalVerse = verse.Frame?.CanonicalVerse,
                    }),
                ],
                SearchTerms.Matching(matched),
                [.. matched.Select(term => new SearchTermResponse(term.Text, SearchTerms.Name(term.Matching)))]));
        }).RequireRateLimiting(RateLimits.Expensive);

        // The texts other than corpus that find the query, for a page that found nothing in corpus. Its
        // own request, so that a search answering nothing is answered at once, and so that Go To, which
        // searches on every pause in typing, never pays for it.
        routes.MapGet("/search/elsewhere", async (
            [FromQuery] string? q,
            [FromQuery] string? corpus,
            [FromQuery] string? book,
            [FromQuery] string? fromBook,
            [FromQuery] string? toBook,
            [FromQuery] string? testament,
            [FromQuery] string? match,
            [FromQuery] string? language,
            AppDbContext db,
            ICanonIndex index,
            WordForms forms,
            IServiceScopeFactory scopes,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(q))
            {
                return Results.BadRequest(new ProblemResponse(SearchTerms.FormatHint()));
            }

            var (scope, hint) = SearchScope.Resolve(book, fromBook, toBook, testament);
            if (scope is null)
            {
                return ApiResults.NotFound(hint!);
            }

            var (widening, widenHint) = SearchScope.ResolveWidening(match);
            if (widenHint is not null)
            {
                return Results.BadRequest(new ProblemResponse(widenHint));
            }

            var except = corpus is { Length: > 0 } ? await index.Text(corpus, cancellationToken) : null;
            var entries = (await index.Texts(cancellationToken)).Where(entry => entry.Id != except?.Id)
                .Where(entry => scope.Books is not { Count: > 0 } named || named.Any(entry.Covers))
                .Select(entry => entry.Id)
                .ToHashSet();
            var texts = (await db.Texts.Select(t => new { t.Id, t.Slug, t.Language }).ToListAsync(cancellationToken))
                .Where(t => entries.Contains(t.Id))
                .Select(t => (t.Id, t.Slug, t.Language))
                .ToList();

            var typed = TypedQuery.Parse(q);
            // Part of a word is refused under three letters, as the search refuses it.
            if (widening == SearchWidening.PartOfAWord && typed.Any(term => term.Text.Length < SearchTerms.ShortestPart))
            {
                return Results.Ok(new SearchElsewhereResponse([]));
            }

            return Results.Ok(new SearchElsewhereResponse(await SearchElsewhere.Find(
                db, scopes, forms, texts, typed, scope, widening, language, cancellationToken)));
        }).RequireRateLimiting(RateLimits.Expensive);
    }

    /// <summary>
    /// The verses whose line, as printed between two marks of punctuation, holds these characters. The
    /// printed run a row stands in is that stretch of the line; a row standing alone between two marks
    /// has none, and is its own run.
    /// </summary>
    internal static IQueryable<int> VersesPrinting(IQueryable<Word> words, string characters)
    {
        var pattern = LikePatterns.Containing(characters);
        return words.Where(w => EF.Functions.Like(w.GraphicalText ?? w.NormalisedText!, pattern))
            .Select(w => w.VerseId)
            .Distinct();
    }

    /// <summary>
    /// The words of a verse printed without spaces that a term's characters fall in: each term is
    /// found in the line as printed, never across a mark of punctuation, and every word it touches
    /// is marked — both of 天 and 地 for 天地, and the whole of 於是女人 for 女人.
    /// </summary>
    internal static HashSet<int> CharactersMatched(
        IReadOnlyList<(string? Folded, string Trailer)> words,
        IReadOnlyList<string> terms)
    {
        var line = new System.Text.StringBuilder();
        var owner = new List<int>();
        for (var at = 0; at < words.Count; at++)
        {
            foreach (var character in words[at].Folded ?? string.Empty)
            {
                line.Append(character);
                owner.Add(at);
            }

            if (words[at].Trailer.Length > 0)
            {
                line.Append(PunctuationBreak);
                owner.Add(-1);
            }
        }

        var printed = line.ToString();
        var marked = new HashSet<int>();
        foreach (var term in terms.Where(term => term.Length > 0))
        {
            for (var from = printed.IndexOf(term, StringComparison.Ordinal); from >= 0;
                 from = printed.IndexOf(term, from + 1, StringComparison.Ordinal))
            {
                marked.UnionWith(owner.Skip(from).Take(term.Length).Where(at => at >= 0));
            }
        }

        return marked;
    }
}

/// <param name="Matching">
/// How the query as a whole was matched: <c>fulltext</c>, <c>substring</c>, or <c>mixed</c> when
/// the terms were not all read the same way. <paramref name="Terms"/> has it per term.
/// </param>
internal record SearchResultsResponse(
    int Total,
    int Skip,
    int Take,
    IList<SearchHitResponse> Items,
    string Matching,
    IList<SearchTermResponse> Terms)
{
    /// <summary>
    /// No verse holds every word asked for, and these are the verses holding most of them. Each hit
    /// says so too.
    /// </summary>
    public bool Partial { get; init; }

    /// <summary>
    /// The query again with a near spelling in place of a word the text does not print, or prints
    /// rarely beside one it prints often: <em>воскресення</em> for <em>воскресіння</em>. Offered, never
    /// searched for silently; null where there is nothing to offer.
    /// </summary>
    public string? Suggestion { get; init; }

    /// <summary>The answer to a query holding no word to look for: no verse, and no term.</summary>
    public static SearchResultsResponse Nothing(int skip) => new(0, skip, 0, [], SearchTerms.Matching([]), []);
}

/// <param name="Snippet">
/// The verse, rebuilt from its words with the matched ones wrapped in <c>&lt;em&gt;</c> and
/// everything else escaped. Which words matched is decided by the query that selected the verse,
/// not by the spelling of the word — deciding it from the spelling marks "the" for a search for
/// "therefore".
/// </param>
internal record SearchHitResponse(
    string Corpus,
    BookRefResponse Book,
    int Chapter,
    int Verse,
    string Snippet,
    string Label)
{
    /// <summary>
    /// <c>phrase</c> where the verse holds the words side by side as typed, <c>all</c> where it holds
    /// every word asked for, <c>most</c> where it holds only most of them; null where the search does
    /// not rank.
    /// </summary>
    public string? Match { get; init; }

    /// <summary>
    /// The chapter of the shared frame the verse stands at, which the reader's addresses are written in;
    /// <see cref="Chapter"/> and <see cref="Verse"/> are the text's own numbers, which differ in the
    /// Psalms of the Hebrew, the Septuagint's numbering and the Greek Esther. Null where the verse stands
    /// at no address of its book.
    /// </summary>
    public int? CanonicalChapter { get; init; }

    /// <summary>The verse of the shared frame the verse stands at, with <see cref="CanonicalChapter"/>.</summary>
    public int? CanonicalVerse { get; init; }
}

/// <param name="Matching">How the term was matched: <c>stemmed</c>, <c>folded</c>, <c>printed-word</c> or <c>substring</c>.</param>
internal record SearchTermResponse(string Text, string Matching)
{
    /// <summary>A joint of the language — <em>і</em>, <em>й</em>, <em>у</em>, <em>в</em>, <em>та</em> — which a verse need not hold.</summary>
    public bool Optional { get; init; }

    /// <summary>A near spelling the text prints, offered for this term; null where there is none.</summary>
    public string? Instead { get; init; }
}
