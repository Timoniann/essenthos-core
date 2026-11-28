using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Strong;
using Essenthos.Core.Utils;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// Strong's concordance, and the words of the corpus that carry each number.
///
/// The occurrences endpoint is the one worth having. A dictionary entry is a page anyone can find
/// elsewhere; "every place this lexeme stands, in every witness that tags it, and how each
/// translation rendered it there" is the thing this corpus is shaped to answer and almost nowhere
/// else can.
/// </summary>
internal static class StrongEndpoints
{
    /// <summary>
    /// A search that returns everything is a search nobody paged, and it is the whole table over
    /// the wire.
    /// </summary>
    private const int MostPerPage = 200;

    /// <summary>
    /// One entry as <c>/v1/strong/{number}</c> answers it, for a number already in its canonical
    /// spelling; null where the concordance has none. The server's copy of the entry's page is
    /// written from the same answer.
    /// </summary>
    internal static async Task<StrongEntryResponse?> Detail(
        AppDbContext db, string canonical, string? language, CancellationToken cancellationToken)
    {
        // Every read that names no language is made once for all the languages a page is composed in, where the build shares
        // its reads (SharedReads); a request reads each as it always did.
        var entry = await SharedReads.Once($"strong:{canonical}", () => db.StrongEntries
            .Where(e => e.StrongNumber == canonical)
            .FirstOrDefaultAsync(cancellationToken));

        if (entry is not null)
        {
            var (relations, kin) = await Relations(db, canonical, cancellationToken, language);
            return Response(entry, await SharedReads.Once($"strong-gentilic:{canonical}", () => Gentilic(db, canonical, cancellationToken))) with
            {
                Relations = relations,
                Kin = kin,
                Profile = await SharedReads.Once($"strong-profile:{canonical}", () => Profile(db, canonical, cancellationToken)),
                Translation = await Translation(db, canonical, language, cancellationToken),
                Counterparts = await Counterparts(db, canonical, language, cancellationToken),
            };
        }

        // A prefix morpheme is not a missing entry. ETCBC numbers the conjunction, the article
        // and the inseparable prepositions in the H9000 range, and Strong never catalogued them
        // because a concordance has nothing to say about a letter. The prefixes BHSA carries have
        // entries of the project's own; a number of the range without one is still answered.
        return StrongMorphemeCodes.GetDescription(canonical) is { } morpheme
            ? new StrongEntryResponse(canonical, null, null, null, morpheme, null, null,
                null, null, null, null, null, true, null)
            : null;
    }

    public static void MapStrong(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/strong/{number}", async (
            string number,
            [FromQuery] string? language,
            AppDbContext db,
            CancellationToken cancellationToken) =>
        {
            if (StrongNumbers.Normalize(number) is not { } canonical)
            {
                return Results.BadRequest(new ProblemResponse(
                    $"\"{number}\" is not a Strong number. Write a language letter and digits, as H430 or G26."));
            }

            return await Detail(db, canonical, language, cancellationToken) is { } entry
                ? Results.Ok(entry)
                : Results.NotFound(new ProblemResponse($"Strong's concordance has no entry {canonical}."));
        });

        routes.MapGet("/strong", async (
            [FromQuery] string? query,
            [FromQuery] string? language,
            [FromQuery] string? prose,
            [FromQuery] string? corpus,
            [FromQuery] int? skip,
            [FromQuery] int? take,
            AppDbContext db,
            ICanonIndex canon,
            CancellationToken cancellationToken) =>
        {
            var rendering = corpus is { Length: > 0 } ? corpus : StrongRenderingCounts.CardTranslation;
            if (await canon.Text(rendering, cancellationToken) is not { } text)
            {
                return Results.NotFound(new ProblemResponse(
                    $"There is no text \"{rendering}\". Ask /v1/corpora for the ones this corpus holds."));
            }

            var entries = Matching(db, query, language);

            var total = await entries.CountAsync(cancellationToken);
            var page = await entries
                .Skip(Math.Max(0, skip ?? 0))
                .Take(Math.Clamp(take ?? 50, 1, MostPerPage))
                .Select(e => Response(e, null))
                .ToListAsync(cancellationToken);

            var numbers = page.Select(e => e.StrongNumber).ToList();
            var translations = await Translations(db, numbers, prose, cancellationToken);
            var occurrences = await Occurrences(db, numbers, cancellationToken);
            var renderings = await Renderings(db, numbers, text.Id, StrongRenderingCounts.CardRenderings, cancellationToken);

            return Results.Ok(new StrongListResponse(
                total,
                [
                    .. page.Select(e => e with
                    {
                        Occurrences = occurrences.GetValueOrDefault(e.StrongNumber),
                        Renderings = renderings.GetValueOrDefault(e.StrongNumber, []),
                        Translation = translations.GetValueOrDefault(e.StrongNumber),
                    }),
                ])
            {
                Corpus = text.Slug,
            });
        }).RequireRateLimiting(RateLimitPolicies.Expensive);

        routes.MapGet("/strong/{number}/occurrences", async (
            string number,
            [FromQuery] string? corpus,
            [FromQuery] int? book,
            [FromQuery] int? skip,
            [FromQuery] int? take,
            [FromQuery] string? after,
            [FromQuery] string? before,
            [FromQuery] string? rendering,
            [FromQuery] string? renderedIn,
            [FromQuery] bool? unrendered,
            AppDbContext db,
            ICanonIndex canon,
            CancellationToken cancellationToken) =>
        {
            if (StrongNumbers.Normalize(number) is not { } canonical)
            {
                return Results.BadRequest(new ProblemResponse(
                    $"\"{number}\" is not a Strong number. Write a language letter and digits, as H430 or G26."));
            }

            if (!OccurrenceCursor.TryParse(after, out var from) || !OccurrenceCursor.TryParse(before, out var until) || (from is not null && until is not null))
            {
                return Results.BadRequest(new ProblemResponse(
                    "Page with after or before, not both, each a place as the list's next or previous gives it, as KJV:19.119.1.3.4503599627370495."));
            }

            var paging = new OccurrencePaging(Math.Max(0, skip ?? 0), Math.Clamp(take ?? 50, 1, MostPerPage), from, until);

            var places = db.StrongOccurrences.Where(o => o.StrongNumber == canonical);
            if (rendering is { Length: > 0 } && renderedIn is not { Length: > 0 })
            {
                return Results.BadRequest(new ProblemResponse(
                    "Name the text the rendering is written in, as ?renderedIn=KJV."));
            }

            // Asked of a translation, the list is the words of the edition that text is counted over,
            // each with the phrase it is rendered by there: all of them, the ones it renders with one
            // phrase, or the ones it renders with nothing.
            int? renderedBy = null;
            if (renderedIn is { Length: > 0 })
            {
                if (await canon.Text(renderedIn, cancellationToken) is not { } translation)
                {
                    return Results.NotFound(new ProblemResponse($"There is no text \"{renderedIn}\"."));
                }

                if (rendering is { Length: > 0 })
                {
                    int? only = null;
                    if (corpus is { Length: > 0 })
                    {
                        if (await canon.Text(corpus, cancellationToken) is not { } edition)
                        {
                            return Results.NotFound(new ProblemResponse(
                                $"There is no text \"{corpus}\". Ask /v1/corpora for the ones this corpus holds."));
                        }

                        only = edition.Id;
                    }

                    return Results.Ok(await RenderedPlaces(
                        db, canonical, translation.Id, rendering, only, book, paging, cancellationToken));
                }

                renderedBy = translation.Id;
                var witness = LinkedOriginals.WitnessFor(
                    LinkedOriginals.Primary(await LinkedOriginals.Of(db, translation.Id, cancellationToken)), canonical);
                if (unrendered == true)
                {
                    var missed = witness is null
                        ? []
                        : await StrongRenderingCounts.NotRendered(
                            db, canonical, translation.Id, witness.Id, cancellationToken);
                    places = places.Where(o => missed.Contains(o.WordId));
                }
                else
                {
                    // A text joined to no edition holding the number has no places to answer with.
                    var edition = witness?.Slug ?? "";
                    places = places.Where(o => o.Corpus == edition);
                }
            }

            if (corpus is { Length: > 0 })
            {
                // Resolved rather than compared to the column, so that a spelling the corpus does
                // not know is a 404 and not an empty page: matching the slug directly answered
                // "this number stands nowhere" to a question that was never asked of a real text.
                if (await canon.Text(corpus, cancellationToken) is not { } named)
                {
                    return Results.NotFound(new ProblemResponse(
                        $"There is no text \"{corpus}\". Ask /v1/corpora for the ones this corpus holds."));
                }

                places = places.Where(o => o.Corpus == named.Slug);
            }

            // By the frame's book, the book every place is answered in.
            if (book is { } ordinal)
            {
                places = places.Where(o => o.Book == ordinal);
            }

            var page = await OccurrencePage(db, canonical, places, paging, cancellationToken);
            if (renderedBy is not { } translationId)
            {
                return Results.Ok(page);
            }

            var phrases = await StrongRenderingCounts.PhrasesOf(
                db, translationId, [.. page.Items.Select(item => item.WordId)], cancellationToken);
            return Results.Ok(page with
            {
                Items = [.. page.Items.Select(item => item with { Rendered = phrases.GetValueOrDefault(item.WordId) })],
            });
        });

        MapRenderings(routes);
    }

    /// <summary>
    /// The entries a lexicon search answers. A number is looked up as a number — G26 is G26, not
    /// every entry whose definition says "compare G2646" — and bare digits take the letter of the
    /// language asked for, or both. Anything else is a word: the lemma and the transliteration are
    /// compared without accents, because nobody types <em>philéō</em>, and the glosses as written.
    /// A Hebrew transliteration is also compared as everyday spellings fold
    /// (<see cref="DiacriticFolding.Transliteration"/>), because nobody types <em>shâlôwm</em>
    /// either, and a spelling no folding reaches may name its entries in <see cref="StrongSpellings"/>.
    /// A word answers the entry spelled exactly so (or named so by the list) first, then the one it
    /// spells as everyday spellings fold, then those it opens, then the rest: <em>phileo</em> is
    /// philéō before kataphiléō, <em>shalom</em> is shâlôwm before ʼĂbîyshâlôwm. Within each, an
    /// entry placed there without the loose folding comes before one placed by it, and the Hebrew
    /// word the Bible uses more often comes first: <em>ruach</em> is the spirit, H7307, before the
    /// verb spelled the same. A word that spells a Greek entry exactly is Greek, and the Hebrew
    /// words only the loose folding finds for it come last: <em>charis</em> is cháris and
    /// chárisma before chârîyts.
    /// </summary>
    internal static IQueryable<StrongEntry> Matching(AppDbContext db, string? query, string? language)
    {
        var letter = language is { Length: > 0 }
            ? char.ToUpperInvariant(language[0]) == StrongNumbers.Greek ? StrongNumbers.Greek : StrongNumbers.Hebrew
            : (char?)null;
        var term = query?.Trim();

        if (StrongNumbers.Normalize(term) is { } number)
        {
            return Ordered(db.StrongEntries.Where(e => e.StrongNumber == number));
        }

        if (term is { Length: > 0 } && term.All(char.IsAsciiDigit))
        {
            var numbers = letter is { } only
                ? new[] { StrongNumbers.Normalize($"{only}{term}") }
                : [StrongNumbers.Normalize($"{StrongNumbers.Hebrew}{term}"), StrongNumbers.Normalize($"{StrongNumbers.Greek}{term}")];
            return Ordered(db.StrongEntries.Where(e => numbers.Contains(e.StrongNumber)));
        }

        var entries = db.StrongEntries.AsQueryable();
        if (letter is { } chosen)
        {
            var prefix = chosen.ToString();
            entries = entries.Where(e => e.StrongNumber.StartsWith(prefix));
        }

        if (term is not { Length: > 0 })
        {
            return Ordered(entries);
        }

        var ranks = db.Database.SqlQueryRaw<WordRank>(
            WordSearch,
            LikePatterns.Containing(term),
            LikePatterns.Exactly(term),
            LikePatterns.StartingWith(term),
            StrongSpellings.Named(term),
            term.Length >= ShortestLooseSpelling ? term : "");
        return
            from e in entries
            join r in ranks on e.StrongNumber equals r.StrongNumber
            orderby r.Rank, r.Loosely, e.StrongNumber.StartsWith("H") ? 0 : 1, r.Occurrences descending, e.StrongNumber.Length, e.StrongNumber
            select e;
    }

    /// <summary>
    /// Hebrew before Greek, as the Old Testament comes before the New — not G before H because
    /// that is where the letters fall.
    /// </summary>
    private static IQueryable<StrongEntry> Ordered(IQueryable<StrongEntry> entries)
    {
        return entries
            .OrderBy(e => e.StrongNumber.StartsWith("H") ? 0 : 1)
            .ThenBy(e => e.StrongNumber.Length)
            .ThenBy(e => e.StrongNumber);
    }

    /// <summary>
    /// A shorter word has no trigram to look up in the loose index, so the loose folding would be
    /// worked out for every entry on the first keystrokes; the accent folding still answers them.
    /// </summary>
    private const int ShortestLooseSpelling = 3;

    private sealed record WordRank(string StrongNumber, int Rank, int Loosely, int Occurrences);

    /// <summary>The term as the loose folding folds it.</summary>
    private static string LooseTerm => DiacriticFolding.Transliteration("{4}");

    /// <summary>
    /// Folded in Postgres on both sides, with the expression the corpus's other folded columns
    /// use: the API runs without ICU, so folding the term in C# would leave its accents on. The
    /// parameters are the term as a pattern containing it, equal to it and opening with it, the
    /// numbers <see cref="StrongSpellings"/> names for it, and the term itself for the loose
    /// folding, empty when it is too short. The loose patterns are made after the folding, which
    /// would otherwise undo their escapes. Each entry is ranked as the accent folding and the
    /// glosses find it (0 exactly, 2 opening, 3 containing) and as the loose folding does (1, 2, 3);
    /// an entry only the loose folding finds is 4 where the term spells a Greek entry exactly. The
    /// occurrences are the compiler's count of a Hebrew word (a Greek one has none), read only to
    /// order the words.
    /// </summary>
    internal static readonly string WordSearch =
        "SELECT strong_number, " +
        "CASE WHEN fine IS NULL AND bool_or(fine = 0 AND strong_number LIKE 'G%') OVER () THEN 4 " +
        "ELSE least(fine, loose) END AS rank, " +
        "CASE WHEN fine IS NULL OR loose < fine THEN 1 ELSE 0 END AS loosely, occurrences FROM (" +
        "SELECT e.strong_number, CASE " +
        $"WHEN e.strong_number = ANY({{3}}) OR {Folded("{1}")} THEN 0 " +
        $"WHEN {Folded("{2}")} THEN 2 " +
        $"WHEN {Folded("{0}")} OR e.definition ILIKE {{0}} OR e.kjv_definition ILIKE {{0}} THEN 3 END AS fine, CASE " +
        $"WHEN {Loosely($"= {LooseTerm}")} THEN 1 " +
        $"WHEN {Loosely($"LIKE {Escaped(LooseTerm)} || '%'")} THEN 2 " +
        $"WHEN {Loosely($"LIKE '%' || {Escaped(LooseTerm)} || '%'")} THEN 3 END AS loose, " +
        "coalesce(p.occurrences, 0) AS occurrences " +
        "FROM strong_entry e LEFT JOIN strong_profile p ON p.strong_number = e.strong_number WHERE " +
        $"{Folded("{0}")} OR e.definition ILIKE {{0}} OR e.kjv_definition ILIKE {{0}} OR " +
        $"e.strong_number = ANY({{3}}) OR {Loosely($"LIKE '%' || {Escaped(LooseTerm)} || '%'")}) AS matched";

    private static string Folded(string pattern)
    {
        return $"{DiacriticFolding.Expression("e.lemma")} LIKE {DiacriticFolding.Expression(pattern)} OR " +
               $"{DiacriticFolding.Expression("e.transliteration")} LIKE {DiacriticFolding.Expression(pattern)}";
    }

    /// <summary>A Hebrew entry whose transliteration, folded loosely, compares so with the term.</summary>
    private static string Loosely(string comparison)
    {
        return $"(e.strong_number LIKE 'H%' AND {LooseTerm} <> '' AND " +
               $"{DiacriticFolding.Transliteration("e.transliteration")} {comparison})";
    }

    /// <summary>A folded term's own wildcards and escape character made characters, as <see cref="LikePatterns"/> does.</summary>
    private static string Escaped(string folded)
    {
        return $"replace(replace(replace({folded}, '\\', '\\\\'), '%', '\\%'), '_', '\\_')";
    }

    /// <summary>
    /// The places behind one row of a text's renderings of a number: the words of the edition it is counted over that it
    /// renders with exactly that phrase, as the build listed them beside its counts (<see cref="StrongRenderingPlace"/>), so
    /// the list holds what the count counts. One row per edition is read, and only the page's words.
    /// </summary>
    internal static Task<StrongOccurrenceListResponse> RenderedPlaces(
        AppDbContext db,
        string canonical,
        int textId,
        string rendering,
        int? only,
        int? book,
        int? skip,
        int? take,
        CancellationToken cancellationToken) =>
        RenderedPlaces(db, canonical, textId, rendering, only, book,
            new OccurrencePaging(Math.Max(0, skip ?? 0), Math.Clamp(take ?? 50, 1, MostPerPage)), cancellationToken);

    /// <inheritdoc cref="RenderedPlaces(AppDbContext, string, int, string, int?, int?, int?, int?, CancellationToken)"/>
    internal static async Task<StrongOccurrenceListResponse> RenderedPlaces(
        AppDbContext db,
        string canonical,
        int textId,
        string rendering,
        int? only,
        int? book,
        OccurrencePaging paging,
        CancellationToken cancellationToken)
    {
        var phrase = rendering.Trim().ToLowerInvariant();
        var editions = await db.StrongRenderingPlaces
            .AsNoTracking()
            .Where(p => p.TextId == textId && p.StrongNumber == canonical && (only == null || p.WitnessId == only))
            .Select(p => new { Corpus = p.Witness!.Slug, p.Phrases, p.Words, p.PhraseOf, p.BookOf })
            .ToListAsync(cancellationToken);

        var byText = new List<StrongTextCountResponse>();
        var listed = new List<long>();
        foreach (var edition in editions.OrderBy(e => e.Corpus, StringComparer.Ordinal))
        {
            var wanted = Array.IndexOf(edition.Phrases, phrase);
            if (wanted < 0)
            {
                continue;
            }

            var before = listed.Count;
            for (var i = 0; i < edition.Words.Length; i++)
            {
                if (edition.PhraseOf[i] == wanted && (book is not { } ordinal || edition.BookOf[i] == ordinal))
                {
                    listed.Add(edition.Words[i]);
                }
            }

            if (listed.Count > before)
            {
                byText.Add(new StrongTextCountResponse(edition.Corpus, listed.Count - before));
            }
        }

        // The list is in the order of the places, as the build wrote it: a cursor is found by its word, or where its word is
        // no longer listed, by its place among the listed words' places.
        var start = paging.Skip;
        var end = start + paging.Take;
        if ((paging.After ?? paging.Before) is { } cursor)
        {
            var at = listed.IndexOf(cursor.Id);
            if (at < 0)
            {
                var keys = await Keys(db, db.Words.Where(w => listed.Contains(w.Id))).ToListAsync(cancellationToken);
                at = keys.Count(k => Compare(k, cursor) < 0) - (paging.After is null ? 0 : 1);
            }

            (start, end) = paging.After is not null ? (at + 1, at + 1 + paging.Take) : (Math.Max(0, at - paging.Take), at);
        }

        start = Math.Clamp(start, 0, listed.Count);
        end = Math.Clamp(end, start, listed.Count);
        var page = listed[start..end];
        var placed = await Placed(db, canonical, byText, Keys(db, db.Words.Where(w => page.Contains(w.Id))), new OccurrencePaging(0, Math.Max(1, page.Count)), cancellationToken);
        return placed with
        {
            Items = [.. placed.Items.Select(item => item with { Rendered = phrase })],
            Next = end < listed.Count && placed.Items.Count > 0 ? OccurrenceCursor.Of(placed.Items[^1]).ToString() : null,
            Previous = start > 0 && placed.Items.Count > 0 ? OccurrenceCursor.Of(placed.Items[0]).ToString() : null,
        };
    }

    /// <summary>
    /// How many words carry the number in each text, most first: every edition of the original and every translation that
    /// tags its own words with it. Read off the number's range of <c>strong_occurrence</c>.
    /// </summary>
    internal static Task<List<StrongTextCountResponse>> TextCounts(
        AppDbContext db, string canonical, CancellationToken cancellationToken) =>
        SharedReads.Once($"strong-text-counts:{canonical}", async () => (List<StrongTextCountResponse>)
        [
            .. (await db.StrongOccurrences
                    .Where(o => o.StrongNumber == canonical)
                    .GroupBy(o => o.Corpus)
                    .Select(g => new StrongTextCountResponse(g.Key, g.Count()))
                    .ToListAsync(cancellationToken))
                .OrderByDescending(text => text.Count)
                .ThenBy(text => text.Corpus, StringComparer.Ordinal),
        ]);

    /// <summary>One page of the words carrying a number, with how many stand in each text.</summary>
    internal static Task<StrongOccurrenceListResponse> OccurrencePage(
        AppDbContext db,
        string canonical,
        IQueryable<Word> words,
        int? skip,
        int? take,
        CancellationToken cancellationToken) =>
        OccurrencePage(db, canonical, words, new OccurrencePaging(Math.Max(0, skip ?? 0), Math.Clamp(take ?? 50, 1, MostPerPage)), cancellationToken);

    /// <inheritdoc cref="OccurrencePage(AppDbContext, string, IQueryable{Word}, int?, int?, CancellationToken)"/>
    internal static async Task<StrongOccurrenceListResponse> OccurrencePage(
        AppDbContext db,
        string canonical,
        IQueryable<Word> words,
        OccurrencePaging paging,
        CancellationToken cancellationToken)
    {
        // Per text as well as in all, because the total counts every edition of the original
        // and every translation that tags its own words with the number, and a reader citing
        // it has to be able to say which of those it is.
        var byText = await words
            .GroupBy(w => w.Text!.Slug)
            .Select(g => new StrongTextCountResponse(g.Key, g.Count()))
            .ToListAsync(cancellationToken);
        return await Placed(db, canonical, byText, Keys(db, words), paging, cancellationToken);
    }

    /// <summary>
    /// One page of a number's places as the build stored them in list order (<see cref="StrongOccurrence"/>), with how many
    /// stand in each text: the page is a range of one index, whatever the number's size.
    /// </summary>
    internal static async Task<StrongOccurrenceListResponse> OccurrencePage(
        AppDbContext db,
        string canonical,
        IQueryable<StrongOccurrence> places,
        OccurrencePaging paging,
        CancellationToken cancellationToken)
    {
        var byText = await places
            .GroupBy(o => o.Corpus)
            .Select(g => new StrongTextCountResponse(g.Key, g.Count()))
            .ToListAsync(cancellationToken);
        var keys = places.Select(o => new OccurrenceKey
        {
            Corpus = o.Corpus,
            Book = o.Book,
            Chapter = o.Chapter,
            Verse = o.Verse,
            Position = o.Position,
            Id = o.WordId,
        });
        return await Placed(db, canonical, byText, keys, paging, cancellationToken);
    }

    /// <summary>
    /// A page of words at their places (<paramref name="keys"/>), under the counts per text they were counted with. The page is
    /// chosen on the words' places alone (text, frame address, position, id), after or before a cursor or from an offset, and
    /// only the page's words are read whole.
    /// </summary>
    private static async Task<StrongOccurrenceListResponse> Placed(
        AppDbContext db,
        string canonical,
        List<StrongTextCountResponse> byText,
        IQueryable<OccurrenceKey> keys,
        OccurrencePaging paging,
        CancellationToken cancellationToken)
    {
        var total = byText.Sum(text => text.Count);
        var counted = byText.OrderByDescending(text => text.Count).ThenBy(text => text.Corpus, StringComparer.Ordinal).ToList();
        List<OccurrenceKey> page;
        bool earlier, later;
        if (paging.Before is { } until)
        {
            page = await keys
                .Where(k => EF.Functions.LessThan(
                    ValueTuple.Create(k.Corpus, k.Book, k.Chapter, k.Verse, k.Position, k.Id),
                    ValueTuple.Create(until.Corpus, until.Book, until.Chapter, until.Verse, until.Position, until.Id)))
                .OrderByDescending(k => k.Corpus).ThenByDescending(k => k.Book).ThenByDescending(k => k.Chapter)
                .ThenByDescending(k => k.Verse).ThenByDescending(k => k.Position).ThenByDescending(k => k.Id)
                .Take(paging.Take + 1)
                .ToListAsync(cancellationToken);
            earlier = page.Count > paging.Take;
            later = true;
            page = [.. page.Take(paging.Take).Reverse()];
        }
        else
        {
            var after = paging.After;
            var ordered = (after is null
                    ? keys
                    : keys.Where(k => EF.Functions.GreaterThan(
                        ValueTuple.Create(k.Corpus, k.Book, k.Chapter, k.Verse, k.Position, k.Id),
                        ValueTuple.Create(after.Corpus, after.Book, after.Chapter, after.Verse, after.Position, after.Id))))
                .OrderBy(k => k.Corpus).ThenBy(k => k.Book).ThenBy(k => k.Chapter).ThenBy(k => k.Verse).ThenBy(k => k.Position).ThenBy(k => k.Id);
            page = await (after is null && paging.Skip > 0 ? ordered.Skip(paging.Skip) : ordered)
                .Take(paging.Take + 1)
                .ToListAsync(cancellationToken);
            earlier = after is not null || paging.Skip > 0;
            later = page.Count > paging.Take;
            page = [.. page.Take(paging.Take)];
        }

        if (page.Count == 0)
        {
            return new StrongOccurrenceListResponse(canonical, total, counted, []);
        }

        var ids = page.Select(k => k.Id).ToList();
        var details = await db.Words
            .Where(w => ids.Contains(w.Id))
            .Select(w => new
            {
                w.Id,
                w.VerseId,
                OwnBook = w.Verse!.Book!.CanonicalOrdinal,
                OwnChapter = w.Verse.ChapterNumber,
                OwnVerse = w.Verse.Number,
                w.Verse.Label,
                w.Surface,
                w.Gloss,
            })
            .ToDictionaryAsync(w => w.Id, cancellationToken);
        var stated = await VerseEndpoints.StatedNumbers(
            db, [.. details.Values.Select(w => w.VerseId).Distinct()], cancellationToken);

        // Each occurrence is answered at the place its verse stands in the shared frame, which
        // is what a link opens and what a quote in another text is looked up by. BHSA numbers
        // 2,036 verses otherwise, the Septuagint more: its Malachi 3:19 is the frame's 4:1.
        List<StrongOccurrenceResponse> items =
        [
            .. page.Select(k =>
            {
                var w = details[k.Id];
                return new StrongOccurrenceResponse(
                    k.Corpus,
                    k.Book,
                    BookReferences.Name(k.Book),
                    BookReferences.Slug(k.Book),
                    k.Chapter,
                    k.Verse,
                    k.Id,
                    k.Position,
                    w.Surface,
                    w.Gloss)
                {
                    Printed = VerseEndpoints.Printed(
                        stated.GetValueOrDefault(w.VerseId),
                        w.OwnBook, w.OwnChapter, w.OwnVerse, w.Label,
                        k.Book, k.Chapter, k.Verse),
                };
            }),
        ];

        return new StrongOccurrenceListResponse(canonical, total, counted, items)
        {
            Next = later ? OccurrenceCursor.Of(items[^1]).ToString() : null,
            Previous = earlier ? OccurrenceCursor.Of(items[0]).ToString() : null,
        };
    }

    /// <summary>Each word at its place in the order a list of places is in: its text, its verse's frame address, its position, its id.</summary>
    private static IQueryable<OccurrenceKey> Keys(AppDbContext db, IQueryable<Word> words) =>
        from w in words
        join placed in db.VerseReferences on w.VerseId equals placed.VerseId
        where placed.IsPrimary
        select new OccurrenceKey
        {
            Corpus = w.Text!.Slug,
            Book = placed.CanonicalBook,
            Chapter = placed.CanonicalChapter,
            Verse = placed.CanonicalVerse,
            Position = w.Position,
            Id = w.Id,
        };

    /// <summary>Two places in list order; a text's slug is Latin capitals and digits, which every collation orders alike.</summary>
    private static int Compare(OccurrenceKey key, OccurrenceCursor cursor)
    {
        var order = string.CompareOrdinal(key.Corpus, cursor.Corpus);
        order = order != 0 ? order : key.Book.CompareTo(cursor.Book);
        order = order != 0 ? order : key.Chapter.CompareTo(cursor.Chapter);
        order = order != 0 ? order : key.Verse.CompareTo(cursor.Verse);
        order = order != 0 ? order : key.Position.CompareTo(cursor.Position);
        return order != 0 ? order : key.Id.CompareTo(cursor.Id);
    }

    private sealed record OccurrenceKey
    {
        public required string Corpus { get; init; }

        public int Book { get; init; }

        public int Chapter { get; init; }

        public int Verse { get; init; }

        public int Position { get; init; }

        public long Id { get; init; }
    }

    /// <summary>
    /// How a translation actually renders this lexeme, counted over every place it stands.
    ///
    /// This is the question the corpus is shaped for and the reason the link table exists. A
    /// dictionary says H430 means "God"; this says the King James writes it <em>god</em> 2,284
    /// times, <em>gods</em> 210, and — because a Hebrew word carries its pronoun with it and the
    /// English has to spend a separate word on it — <em>thy</em> 342 times and <em>our</em> 184.
    /// Nothing about that is in a lexicon, and no free site answers it.
    ///
    /// It is counted from links, so it inherits their honesty and their limits both: a rendering
    /// listed here is one some link asserts, and a word this text reaches by no link is counted
    /// separately as unrendered rather than quietly dropped.
    /// </summary>
    private static void MapRenderings(IEndpointRouteBuilder routes) =>
        routes.MapGet("/strong/{number}/renderings", async (
            string number,
            [FromQuery] string? corpus,
            [FromQuery] int? take,
            AppDbContext db,
            ICanonIndex canon,
            CancellationToken cancellationToken) =>
        {
            if (StrongNumbers.Normalize(number) is not { } canonical)
            {
                return Results.BadRequest(new ProblemResponse(
                    $"\"{number}\" is not a Strong number. Write a language letter and digits, as H430 or G26."));
            }

            if (corpus is not { Length: > 0 })
            {
                return Results.BadRequest(new ProblemResponse(
                    "Name the text whose renderings you want, as ?corpus=KJV. GET /v1/corpora lists them."));
            }

            if (await canon.Text(corpus, cancellationToken) is not { } text)
            {
                return Results.NotFound(new ProblemResponse($"There is no text \"{corpus}\"."));
            }

            return Results.Ok(await RenderingsOf(
                db, canonical, text.Id, text.Slug, Math.Clamp(take ?? 40, 1, MostPerPage), cancellationToken));
        }).RequireRateLimiting(RateLimitPolicies.Expensive);

    /// <summary>
    /// The renderings page for one number in one text. Counted over one edition of the original, the
    /// one the text is most fully joined to: G26 stands 116 times in each of the Greek editions the King
    /// James is linked to, and counting across them reported every rendering three times over; counting
    /// the translation's own tagged words as well reported more places reached than exist.
    ///
    /// <para>
    /// A number the load counted in the same edition is read from what it counted. Anything else is
    /// counted as it is asked, which is cheap where the load kept nothing because there was nothing to
    /// keep — a number the edition does not carry reaches no link at all.
    /// </para>
    /// </summary>
    internal static async Task<StrongRenderingsResponse> RenderingsOf(
        AppDbContext db,
        string canonical,
        int textId,
        string slug,
        int take,
        CancellationToken cancellationToken)
    {
        var witness = LinkedOriginals.WitnessFor(
            LinkedOriginals.Primary(await LinkedOriginals.Of(db, textId, cancellationToken)), canonical);
        var witnessId = witness?.Id ?? 0;

        var kept = await db.StrongReaches
            .AsNoTracking()
            .Include(r => r.Methods)
            .FirstOrDefaultAsync(
                r => r.TextId == textId && r.StrongNumber == canonical && r.WitnessId == witnessId,
                cancellationToken);
        var (occurrences, reached, methods) = kept is not null
            ? (kept.Occurrences, kept.Reached, [.. kept.Methods.Select(m => (m.Method, m.Links))])
            : await ReachOf(db, canonical, textId, witnessId, cancellationToken);

        // A number the edition carries and the load did not count there was counted over other
        // editions, or before the links changed, so its phrases are counted again with its reach.
        var counted = kept is null && occurrences > 0
            ? ByNumber(await StrongRenderingCounts.Count(db, textId, [canonical], take, cancellationToken))
            : await Renderings(db, [canonical], textId, take, cancellationToken);

        return new StrongRenderingsResponse(
            canonical,
            slug,
            occurrences,
            reached,
            occurrences - reached,
            counted.GetValueOrDefault(canonical, []))
        {
            Witness = witness?.Slug,
            Methods =
            [
                .. StrongRenderingCounts.Ordered(methods)
                    .Select(row => new TextLinkMethodResponse(EnumSpelling.Of(row.Method), row.Links)),
            ],
        };
    }

    /// <summary>How often the number stands in the edition, and how many of those words the text's links reach, by which methods.</summary>
    private static async Task<(int Occurrences, int Reached, List<(LinkMethod Method, int Links)> Methods)> ReachOf(
        AppDbContext db,
        string canonical,
        int textId,
        int witnessId,
        CancellationToken cancellationToken)
    {
        var occurrences = await db.Words.CountAsync(
            w => w.StrongNumber == canonical && w.TextId == witnessId, cancellationToken);

        var sides = db.LinkWords
            .Where(side => side.Word!.StrongNumber == canonical
                           && side.Word.TextId == witnessId
                           && (side.Link!.FromTextId == textId || side.Link.ToTextId == textId)
                           && (side.Link!.Relation == LinkRelation.Renders
                               || side.Link.Relation == LinkRelation.Equals));

        var reached = await sides
            .Select(side => side.WordId)
            .Distinct()
            .CountAsync(cancellationToken);

        // What the count rests on: a publisher's tagging and a statistical aligner are different
        // witnesses to the same number, and a reader citing it has to be able to say which.
        var methods = await sides
            .Select(side => new { side.LinkId, side.Link!.Method })
            .Distinct()
            .GroupBy(link => link.Method)
            .Select(g => new { Method = g.Key, Links = g.Count() })
            .ToListAsync(cancellationToken);

        return (occurrences, reached, [.. methods.Select(row => (row.Method, row.Links))]);
    }

    /// <summary>
    /// How many words of the corpus carry each of these numbers, in every witness that tags it —
    /// the count the entry page's own list of occurrences totals to. A number no word carries is
    /// absent, and reads as zero.
    /// </summary>
    internal static Task<Dictionary<string, int>> Occurrences(
        AppDbContext db,
        IReadOnlyCollection<string> numbers,
        CancellationToken cancellationToken) =>
        db.StrongOccurrences
            .Where(o => numbers.Contains(o.StrongNumber))
            .GroupBy(o => o.StrongNumber)
            .Select(g => new { Number = g.Key, Count = g.Count() })
            .ToDictionaryAsync(row => row.Number, row => row.Count, cancellationToken);

    /// <summary>
    /// The commonest <paramref name="take"/> phrases for each number (<see cref="StrongRenderingCounts"/>).
    /// A text the load has counted ahead is read from what it counted, which is forty rows off one
    /// index where counting them reads every link of every occurrence; any other text, or a deeper
    /// list than the load keeps, is counted as it is asked.
    /// </summary>
    internal static async Task<Dictionary<string, IList<StrongRenderingResponse>>> Renderings(
        AppDbContext db,
        IReadOnlyCollection<string> numbers,
        int textId,
        int take,
        CancellationToken cancellationToken)
    {
        if (numbers.Count == 0)
        {
            return [];
        }

        var counted = take <= StrongRenderingCounts.Kept
                      && await SharedReads.Kept($"strong-renderings-kept:{textId}",
                          () => db.StrongRenderings.AnyAsync(r => r.TextId == textId, cancellationToken))
            ? await db.StrongRenderings
                .Where(r => r.TextId == textId && numbers.Contains(r.StrongNumber) && r.Rank <= take)
                .OrderBy(r => r.StrongNumber).ThenBy(r => r.Rank)
                .Select(r => new StrongRenderingCount(r.StrongNumber, r.Rank, r.Phrase, r.Uses))
                .ToListAsync(cancellationToken)
            : await StrongRenderingCounts.Count(db, textId, numbers, take, cancellationToken);

        return ByNumber(counted);
    }

    private static Dictionary<string, IList<StrongRenderingResponse>> ByNumber(IEnumerable<StrongRenderingCount> counted) =>
        counted
            .GroupBy(row => row.Number)
            .ToDictionary(
                group => group.Key,
                IList<StrongRenderingResponse> (group) =>
                    [.. group.OrderBy(row => row.Rank).Select(row => new StrongRenderingResponse(row.Phrase, row.Uses))]);

    /// <summary>
    /// Whom this people is named after, where the dictionary says so.
    ///
    /// It hangs on the entry rather than on a route of its own because it is a property of the
    /// lexeme and because this is the request a reader hovering a word already makes: the word
    /// carries H4125, this answers that a Moabite descends from Moab, and where the origin is one
    /// person or one place it hands over the page as well.
    ///
    /// The origin's own gloss is carried too, so the claim reads as a sentence for the 109 origins
    /// that reach no page — <em>patronymic from H2246, Chobab</em> is worth more to a reader than a
    /// number on its own.
    /// </summary>
    internal static async Task<StrongGentilicResponse?> Gentilic(
        AppDbContext db,
        string canonical,
        CancellationToken cancellationToken)
    {
        var stated = await db.StrongGentilics
            .Where(g => g.StrongNumber == canonical)
            .Select(g => new
            {
                g.OriginNumber,
                g.Kind,
                g.Statement,
                g.Source,
                Origin = g.Origin == null ? null : new { g.Origin.Kind, g.Origin.Slug, g.Origin.Name },
                People = g.People == null ? null : new { g.People.Slug, g.People.Name },
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (stated is null)
        {
            return null;
        }

        var origin = await db.StrongEntries
            .Where(e => e.StrongNumber == stated.OriginNumber)
            .Select(e => new { e.Lemma, e.Definition })
            .FirstOrDefaultAsync(cancellationToken);

        return new StrongGentilicResponse(
            stated.OriginNumber,
            stated.Kind,
            origin?.Lemma,
            origin?.Definition,
            stated.Statement,
            stated.Source,
            stated.Origin is null ? null : EnumSpelling.Of(stated.Origin.Kind),
            stated.Origin?.Slug,
            stated.Origin?.Name,
            stated.People?.Slug,
            stated.People?.Name);
    }

    /// <summary>
    /// What the entry's etymology says about other entries, in the order its source wrote them, and
    /// the entries whose etymologies name this one — the words a reader following a root reaches.
    /// Each carries the other entry's headword and gloss, so it reads as a sentence where the other
    /// number has no page of its own in this reader's hands.
    /// </summary>
    internal static async Task<(IList<StrongRelationResponse> Relations, IList<StrongRelationResponse> Kin)> Relations(
        AppDbContext db,
        string canonical,
        CancellationToken cancellationToken,
        string? language = null)
    {
        var (stated, others, entries) = await SharedReads.Once($"strong-relations:{canonical}", async () =>
        {
            var read = await db.StrongRelations
                .AsNoTracking()
                .Where(r => r.FromNumber == canonical || r.ToNumber == canonical)
                .OrderBy(r => r.Source).ThenBy(r => r.FromNumber).ThenBy(r => r.Position)
                .ToListAsync(cancellationToken);

            var named = read
                .Select(r => r.FromNumber == canonical ? r.ToNumber : r.FromNumber)
                .OfType<string>()
                .Distinct()
                .ToList();
            return (read, named, await db.StrongEntries
                .Where(e => named.Contains(e.StrongNumber))
                .Select(e => new { e.StrongNumber, e.Lemma, e.Definition })
                .ToDictionaryAsync(e => e.StrongNumber, cancellationToken));
        });
        var glosses = await Glosses(db, others, language, cancellationToken);

        StrongRelationResponse Of(Database.Entities.StrongRelation relation, string? other) => new(
            relation.Kind,
            other,
            other is null ? null : entries.GetValueOrDefault(other)?.Lemma,
            other is null ? null : entries.GetValueOrDefault(other)?.Definition,
            relation.Hedged,
            relation.Statement,
            relation.Source)
        {
            Translation = other is null ? null : glosses.GetValueOrDefault(other),
        };

        return (
            [.. stated.Where(r => r.FromNumber == canonical).Select(r => Of(r, r.ToNumber))],
            [
                .. stated.Where(r => r.ToNumber == canonical && r.FromNumber != canonical)
                    .GroupBy(r => r.FromNumber)
                    .Select(g => g.First())
                    .Select(r => Of(r, r.FromNumber)),
            ]);
    }

    /// <summary>
    /// The entries of the other language that stand for this one: the Greek words the Septuagint renders a Hebrew word by, or
    /// the Hebrew words a Greek word renders there, commonest first, and those Strong's Greek dictionary derives from the
    /// Hebrew. Each carries the other entry's headword and gloss and how many times the Septuagint pairs the two, counted
    /// from this entry's side.
    /// </summary>
    internal static async Task<IList<StrongCounterpartResponse>> Counterparts(
        AppDbContext db,
        string canonical,
        string? language,
        CancellationToken cancellationToken)
    {
        var greek = canonical.StartsWith(StrongNumbers.Greek);
        var rows = await SharedReads.Once($"strong-counterparts:{canonical}", () =>
        {
            var all = db.StrongCounterparts.AsNoTracking();
            var paired = greek
                ? all.Where(c => c.Greek == canonical).Select(c => new { Other = c.Hebrew, Count = c.GreekWords, c.Dictionary, c.Statement })
                : all.Where(c => c.Hebrew == canonical).Select(c => new { Other = c.Greek, Count = c.Septuagint, c.Dictionary, c.Statement });
            return (
                from c in paired
                join e in db.StrongEntries on c.Other equals e.StrongNumber into found
                from e in found.DefaultIfEmpty()
                orderby c.Count descending, c.Other
                select new StrongCounterpartResponse(c.Other, e.Lemma, e.Transliteration, e.Definition, c.Count, c.Dictionary, c.Statement))
                .ToListAsync(cancellationToken);
        });
        if (rows.Count == 0)
        {
            return [];
        }

        var glosses = await Glosses(db, [.. rows.Select(c => c.Number)], language, cancellationToken);
        return [.. rows.Select(c => c with { Translation = glosses.GetValueOrDefault(c.Number) })];
    }

    /// <summary>
    /// A compiler's part of speech, gender and first verse for a Hebrew entry, credited to him, or a
    /// lexicon's part of speech and gender for a Greek one, credited to it. The verse is named as
    /// BHSA names its book, which is the edition the Hebrew is read in. His count is not served:
    /// verify compares it with BHSA's own, and a reader shown one would not know the other disagrees.
    /// </summary>
    internal static async Task<StrongProfileResponse?> Profile(
        AppDbContext db,
        string canonical,
        CancellationToken cancellationToken)
    {
        var profile = await db.StrongProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.StrongNumber == canonical, cancellationToken);
        if (profile is null)
        {
            return null;
        }

        var book = profile.FirstBook is { } ordinal
            ? await db.Books
                .Where(b => b.Text!.Slug == BhsaSlug && b.CanonicalOrdinal == ordinal)
                .Select(b => new { b.Name, b.Slug })
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        return new StrongProfileResponse(
            profile.Language,
            profile.PartOfSpeech,
            profile.Gender,
            profile.Source)
        {
            Credit = Datasets.Credited(profile.Source)?.Name,
            First = book is null || profile.FirstChapter is null || profile.FirstVerse is null
                ? null
                : new StrongFirstVerseResponse(profile.FirstBook!.Value, book.Name, book.Slug,
                    profile.FirstChapter.Value, profile.FirstVerse.Value),
        };
    }

    /// <summary>The edition the Hebrew is read in, whose book names a compiler's first verse.</summary>
    private const string BhsaSlug = "BHSA";

    internal static async Task<StrongTranslationResponse?> Translation(
        AppDbContext db, string number, string? language, CancellationToken cancellationToken) =>
        (await Translations(db, [number], language, cancellationToken)).GetValueOrDefault(number);

    internal static async Task<Dictionary<string, StrongTranslationResponse>> Translations(
        AppDbContext db, IReadOnlyCollection<string> numbers, string? language, CancellationToken cancellationToken)
    {
        var code = LanguageCodes.Normalise(language);
        if (numbers.Count == 0 || string.IsNullOrWhiteSpace(code) || code == "eng")
        {
            return [];
        }

        return await db.StrongEntryTranslations
            .Where(t => numbers.Contains(t.StrongNumber) && t.Language == code)
            .ToDictionaryAsync(t => t.StrongNumber, t => new StrongTranslationResponse(
                    t.Language, t.Definition, t.Derivation, t.KjvDefinition, t.DetailedDefinition,
                    t.Method, t.Confidence, t.Source, t.Note), cancellationToken);
    }

    /// <summary>
    /// The definition alone of each entry in the language asked for, for a list that shows an entry's
    /// gloss beside its number. Empty for English, which is the entries' own.
    /// </summary>
    internal static async Task<Dictionary<string, StrongGlossTranslationResponse>> Glosses(
        AppDbContext db, IReadOnlyCollection<string> numbers, string? language, CancellationToken cancellationToken)
    {
        var code = LanguageCodes.Normalise(language);
        if (numbers.Count == 0 || string.IsNullOrWhiteSpace(code) || code == "eng")
        {
            return [];
        }

        return await db.StrongEntryTranslations
            .Where(t => numbers.Contains(t.StrongNumber) && t.Language == code && t.Definition != null)
            .ToDictionaryAsync(
                t => t.StrongNumber,
                t => new StrongGlossTranslationResponse(t.Language, t.Definition!),
                cancellationToken);
    }

    private static StrongEntryResponse Response(
        Database.Entities.StrongEntry entry,
        StrongGentilicResponse? gentilic) => new(
        entry.StrongNumber,
        entry.Lemma,
        entry.Transliteration,
        entry.Pronunciation,
        entry.Definition,
        entry.Derivation,
        entry.KjvDefinition,
        entry.Morphology,
        entry.DetailedDefinition,
        entry.SeeAlso,
        entry.SourceLanguage,
        entry.TwotReference,
        false,
        gentilic);
}

/// <param name="Kind">
/// <c>patronymic</c> where the people is named after a man, <c>patrial</c> where it is named after
/// a place, and <c>patronymic or patrial</c> where the dictionary writes both and settles neither.
/// </param>
/// <param name="Statement">
/// The dictionary's own clause. Shown rather than paraphrased: this is a nineteenth-century
/// lexicographer's claim about a people's ancestry, and a reader is entitled to weigh it in his
/// words.
/// </param>
/// <param name="EntityKind">
/// The page the origin reaches, where it reaches exactly one. Null is the common answer — 23 men
/// are called Zechariah and the derivation does not say which — and it means the claim stands
/// without a page behind it, never that the claim is weaker.
/// </param>
/// <param name="PeopleSlug">
/// The people this lexeme names, as a page. This is the near end the table was written without,
/// because until a people was a kind there was nothing for <em>the Moabites</em> to be — and it is
/// the end a reader hovering <em>моавітяни</em> actually wants.
/// </param>
internal record StrongGentilicResponse(
    string Origin,
    string Kind,
    string? OriginLemma,
    string? OriginDefinition,
    string Statement,
    string Source,
    string? EntityKind,
    string? EntitySlug,
    string? EntityName,
    string? PeopleSlug,
    string? PeopleName);

/// <param name="Morpheme">
/// True where the number is not a concordance entry at all but a prefix morpheme ETCBC numbers in
/// the H9000 range. The definition then says which morpheme, and everything else is null — because
/// there is no entry, not because one is missing.
/// </param>
/// <param name="Gentilic">
/// Whom this people is named after, where the entry is a gentilic and the dictionary states an
/// origin plainly enough to be read. Null for everything else, which is 14,005 of the 14,197
/// entries.
/// </param>
internal record StrongEntryResponse(
    string StrongNumber,
    string? Lemma,
    string? Transliteration,
    string? Pronunciation,
    string? Definition,
    string? Derivation,
    string? KjvDefinition,
    string? Morphology,
    string? DetailedDefinition,
    string? SeeAlso,
    string? SourceLanguage,
    string? TwotReference,
    bool Morpheme,
    StrongGentilicResponse? Gentilic)
{
    public StrongTranslationResponse? Translation { get; init; }

    /// <summary>
    /// How many words of the corpus carry this number, in every witness that tags it — what the
    /// entry page's list of occurrences totals to. Stated on the lexicon's list, for its cards;
    /// null on a single entry, whose page counts its occurrences itself.
    /// </summary>
    public int? Occurrences { get; init; }

    /// <summary>
    /// What this entry's etymology says about other entries, in the order its source wrote them —
    /// Strong's own reading first, then a compiler's root list where one is loaded. Null on the
    /// lexicon's list.
    /// </summary>
    public IList<StrongRelationResponse>? Relations { get; init; }

    /// <summary>
    /// The entries whose etymologies name this one, one line each with the first thing its source
    /// says of it: the words derived from this one, its variants, the Greek borrowed from it. Null
    /// on the lexicon's list.
    /// </summary>
    public IList<StrongRelationResponse>? Kin { get; init; }

    /// <summary>A compiler's part of speech, gender and first verse, for a Hebrew entry he profiles. Null otherwise.</summary>
    public StrongProfileResponse? Profile { get; init; }

    /// <summary>
    /// The entries of the other language that stand for this one, from the Septuagint's links and Strong's derivations,
    /// commonest first. Empty where there are none; null on the lexicon's list.
    /// </summary>
    public IList<StrongCounterpartResponse>? Counterparts { get; init; }

    /// <summary>
    /// The commonest few phrases <see cref="StrongListResponse.Corpus"/> puts where this number
    /// stands, commonest first, counted as the entry page's renderings are. Empty where that text
    /// renders it nowhere; null on a single entry.
    /// </summary>
    public IList<StrongRenderingResponse>? Renderings { get; init; }
}

internal record StrongTranslationResponse(
    string Language,
    string? Definition,
    string? Derivation,
    string? KjvDefinition,
    string? DetailedDefinition,
    LinkMethod Method,
    double? Confidence,
    string Source,
    string? Note);

/// <summary>An entry's definition in one language other than Strong's English.</summary>
internal record StrongGlossTranslationResponse(string Language, string Definition);

/// <param name="Kind">
/// <c>same-as</c>, <c>from</c>, <c>same-root-as</c>, <c>form-of</c>, <c>variant</c>,
/// <c>contracted-from</c>, <c>corresponds-to</c>, <c>loan-from</c>, <c>patronymic</c>, <c>patrial</c>,
/// <c>patronymic-or-patrial</c>, <c>compare</c>, <c>primitive</c>, <c>root</c> or <c>unclassified</c>.
/// </param>
/// <param name="Number">The other entry; null where the entry is a primitive and names none.</param>
/// <param name="Hedged">The source qualified the statement itself — <em>probably</em>, <em>perhaps</em>.</param>
/// <param name="Statement">The clause the relation was read from, in the source's own words.</param>
internal record StrongRelationResponse(
    string Kind,
    string? Number,
    string? Lemma,
    string? Definition,
    bool Hedged,
    string Statement,
    string Source)
{
    /// <summary>The other entry's definition in the language asked for, where it has been translated.</summary>
    public StrongGlossTranslationResponse? Translation { get; init; }
}

/// <param name="Number">The entry of the other language.</param>
/// <param name="Septuagint">
/// How many times the Septuagint's settled links pair the two, counted from the entry asked about: its Hebrew words rendered
/// by the other, or its Greek words rendering the other. Zero where only Strong's dictionary joins them.
/// </param>
/// <param name="Dictionary">Strong's relation between the two (<c>loan-from</c>, <c>corresponds-to</c>), null where he states none.</param>
/// <param name="Statement">Strong's own clause for <paramref name="Dictionary"/>.</param>
internal record StrongCounterpartResponse(
    string Number,
    string? Lemma,
    string? Transliteration,
    string? Definition,
    int Septuagint,
    string? Dictionary,
    string? Statement)
{
    /// <summary>The other entry's definition in the language asked for, where it has been translated.</summary>
    public StrongGlossTranslationResponse? Translation { get; init; }
}

/// <param name="Language"><c>hbo</c>, <c>arc</c> or <c>grc</c>.</param>
/// <param name="Source">Whose analysis it is: a compiler's or a lexicon's, never Strong's.</param>
internal record StrongProfileResponse(string Language, string? PartOfSpeech, string? Gender, string Source)
{
    /// <summary>The dataset's short name, as the sources page lists it: <em>BibleData</em>.</summary>
    public string? Credit { get; init; }

    /// <summary>The first verse the compiler finds the word in, on the shared frame.</summary>
    public StrongFirstVerseResponse? First { get; init; }
}

internal record StrongFirstVerseResponse(int BookOrdinal, string Book, string BookSlug, int Chapter, int Verse);

internal record StrongListResponse(int Total, IList<StrongEntryResponse> Items)
{
    /// <summary>The text whose renderings the cards quote, as its canonical slug.</summary>
    public string? Corpus { get; init; }
}

/// <param name="Chapter">The chapter of the shared frame the word's verse stands in.</param>
/// <param name="Verse">The verse of the shared frame, which is where a link opens and a quote is read.</param>
internal record StrongOccurrenceResponse(
    string Corpus,
    int BookOrdinal,
    string Book,
    string BookSlug,
    int Chapter,
    int Verse,
    long WordId,
    int Position,
    string Text,
    string? Gloss)
{
    /// <summary>
    /// The address the word's own text gives its verse, where that is not the frame's: BHSA's
    /// <c>3:19</c> for Malachi 4:1, <c>3:1</c> for a psalm's title. Null where the two agree.
    /// </summary>
    public IList<string>? Printed { get; init; }

    /// <summary>
    /// The phrase the text named by <c>renderedIn</c> renders this word with, as its renderings count
    /// it. Null where that text was not asked about, or no link of its reaches the word.
    /// </summary>
    public string? Rendered { get; init; }
}

/// <param name="ByText">How many of <paramref name="Total"/> stand in each text, most first.</param>
internal record StrongOccurrenceListResponse(
    string StrongNumber,
    int Total,
    IList<StrongTextCountResponse> ByText,
    IList<StrongOccurrenceResponse> Items)
{
    /// <summary>The place to ask the next page <c>after</c>, or null where this page ends the list.</summary>
    public string? Next { get; init; }

    /// <summary>The place to ask the previous page <c>before</c>, or null where this page starts the list.</summary>
    public string? Previous { get; init; }
}

internal record StrongTextCountResponse(string Corpus, int Count);

/// <param name="Occurrences">Every word carrying this number in the edition the counts are made over.</param>
/// <param name="Reached">
/// How many of those the named text renders by some link. The gap between this and
/// <paramref name="Occurrences"/> is the honest one: places the lexeme stands and nothing in this
/// text has been linked to it.
/// </param>
/// <param name="Renderings">
/// Each distinct phrase this text puts where the lexeme stands, and how often. A phrase, not a
/// word: one Hebrew word is often two or three English ones and the link says which.
/// </param>
internal record StrongRenderingsResponse(
    string StrongNumber,
    string Corpus,
    int Occurrences,
    int Reached,
    int Unrendered,
    IList<StrongRenderingResponse> Renderings)
{
    /// <summary>
    /// The edition of the original the counts are made over, as its slug. Null where the text is
    /// linked to no edition that can carry the number.
    /// </summary>
    public string? Witness { get; init; }

    /// <summary>What made the links the renderings are counted from, and how many each made.</summary>
    public IList<TextLinkMethodResponse> Methods { get; init; } = [];
}

internal record StrongRenderingResponse(string Text, int Count);
