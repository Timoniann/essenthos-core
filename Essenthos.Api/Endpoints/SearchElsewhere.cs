using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// The other texts a query finds verses in, and how many in each: «півень тричі» is not in the Synodal,
/// and is in seven verses of the Ohienko.
///
/// <para>
/// Every text is asked at once which of its spellings hold each word typed, through the trigram index
/// over <c>text_form</c>, folded as each language folds it. A text printing nothing like one of the
/// required words cannot answer the query and is not searched. The rest, at most
/// <see cref="MostCounted"/> of them, are searched as the search page would search them, so a count
/// said here is the count the reader gets on choosing that text: those printing the words as typed
/// first, then those of the reader's language, then those printing the most words like them.
/// </para>
///
/// <para>
/// The look-up asks for each word without its last two letters, as a form of it may end otherwise:
/// <em>півнем</em> is asked as <em>півн</em>, which <em>півня</em> holds. A form sharing fewer letters
/// than that with what was typed is not looked for, so a text printing only such a form is missed.
/// </para>
/// </summary>
internal static class SearchElsewhere
{
    /// <summary>The most texts searched for one query, the most likely first.</summary>
    internal const int MostCounted = 8;

    /// <summary>How many texts are searched side by side, each on a connection of its own.</summary>
    private const int Together = 4;

    /// <summary>The most letters a form of a word is taken to differ in at its end.</summary>
    private const int EndingLetters = 2;

    /// <summary>A text the search may answer, and how often it prints words like the ones typed.</summary>
    /// <param name="Nearest">How near its spellings come to the typed word they come least near to, a <see cref="FormTier"/>.</param>
    internal sealed record Candidate(int Id, string Slug, string Language, int Nearest, long Weight);

    public static async Task<List<SearchElsewhereText>> Find(
        AppDbContext db,
        IServiceScopeFactory scopes,
        WordForms forms,
        IReadOnlyList<(int Id, string Slug, string Language)> texts,
        IReadOnlyList<TypedTerm> typed,
        SearchScope scope,
        SearchWidening widening,
        string? preferred,
        CancellationToken cancellationToken)
    {
        var candidates = await Candidates(db, texts, typed, cancellationToken);
        var chosen = candidates
            .OrderBy(c => c.Nearest)
            .ThenByDescending(c => c.Language == preferred)
            .ThenByDescending(c => c.Weight)
            .ThenBy(c => c.Slug, StringComparer.Ordinal)
            .Take(MostCounted)
            .ToList();

        var found = new List<SearchElsewhereText>();
        await Parallel.ForEachAsync(
            chosen,
            new ParallelOptions { MaxDegreeOfParallelism = Together, CancellationToken = cancellationToken },
            async (candidate, token) =>
            {
                await using var each = scopes.CreateAsyncScope();
                var context = each.ServiceProvider.GetRequiredService<AppDbContext>();
                var total = await Count(context, forms, candidate, typed, scope, widening, token);
                if (total > 0)
                {
                    lock (found)
                    {
                        found.Add(new SearchElsewhereText(candidate.Slug, candidate.Language, total)
                        {
                            Exact = candidate.Nearest == FormTier.Typed,
                        });
                    }
                }
            });

        return [.. found.OrderByDescending(text => text.Total).ThenBy(text => text.Corpus, StringComparer.Ordinal)];
    }

    private static async Task<int> Count(
        AppDbContext db,
        WordForms forms,
        Candidate text,
        IReadOnlyList<TypedTerm> typed,
        SearchScope scope,
        SearchWidening widening,
        CancellationToken cancellationToken)
    {
        if (SearchEndpoints.IsUnspaced(text.Language))
        {
            return await SearchEndpoints.UnspacedVerses(
                db, text.Id, text.Language, [.. typed.Select(term => term.Text)], scope).CountAsync(cancellationToken);
        }

        var paradigm = text.Language is "rus" or "ukr" ? await forms.Of(text.Id, cancellationToken) : null;
        return await VerseSearch.Count(db, text.Id, text.Language, typed, scope, widening, cancellationToken, paradigm);
    }

    /// <summary>
    /// The texts printing, for every word typed that is not a joint of their language, a spelling that
    /// holds it, give or take <see cref="EndingLetters"/> at the end: the only texts that can answer it.
    /// </summary>
    internal static async Task<List<Candidate>> Candidates(
        AppDbContext db,
        IReadOnlyList<(int Id, string Slug, string Language)> texts,
        IReadOnlyList<TypedTerm> typed,
        CancellationToken cancellationToken)
    {
        if (typed.Count == 0 || texts.Count == 0)
        {
            return [];
        }

        await db.Database.OpenConnectionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();

        // What each text holds of each word, read once per word however many languages fold to it.
        var asked = new Dictionary<string, Dictionary<int, Held>>(StringComparer.Ordinal);
        var candidates = new List<Candidate>();
        foreach (var language in texts.GroupBy(t => t.Language))
        {
            // A word of a text printed without spaces may run across two of its rows, so no row need
            // hold it: such a text is searched whenever its script was typed.
            if (SearchEndpoints.IsUnspaced(language.Key))
            {
                if (typed.Any(term => term.Text.Any(IsIdeograph)))
                {
                    candidates.AddRange(language.Select(t => new Candidate(t.Id, t.Slug, t.Language, FormTier.Typed, 0)));
                }

                continue;
            }

            var folded = typed.Select(term => (Term: term, Folded: WordFolding.Fold(term.Text, language.Key))).ToList();
            var required = folded.Where(t => SearchWords.Joint(t.Folded, language.Key) is null).ToList();
            if (required.Count == 0)
            {
                required = folded;
            }

            var found = language.ToDictionary(t => t.Id, _ => new Held(FormTier.Typed, 0));
            foreach (var (term, form) in required)
            {
                var quoted = term.Phrase is not null;
                if (!asked.TryGetValue((quoted ? "\"" : "") + form, out var holding))
                {
                    holding = await Holding(connection, form, LookUp(form, quoted), cancellationToken);
                    asked[(quoted ? "\"" : "") + form] = holding;
                }

                foreach (var id in found.Keys.ToList())
                {
                    if (holding.TryGetValue(id, out var held))
                    {
                        found[id] = new Held(Math.Max(found[id].Nearest, held.Nearest), found[id].Words + held.Words);
                    }
                    else
                    {
                        found.Remove(id);
                    }
                }
            }

            candidates.AddRange(language.Where(t => found.ContainsKey(t.Id))
                .Select(t => new Candidate(t.Id, t.Slug, t.Language, found[t.Id].Nearest, found[t.Id].Words)));
        }

        return candidates;
    }

    /// <summary>
    /// How near the nearest spelling a text prints is to a word typed, as a <see cref="FormTier"/> (and
    /// one further where it only holds the word's beginning), and how many words it prints like it.
    /// </summary>
    private sealed record Held(int Nearest, long Words);

    /// <summary>
    /// The spelling a word is looked up by: the word in quotation marks or too short to be part of
    /// another as it is, any other without its last letters, down to <see cref="SearchTerms.ShortestPart"/>.
    /// </summary>
    internal static string LookUp(string folded, bool quoted) =>
        quoted || folded.Length < SearchTerms.ShortestPart
            ? folded
            : folded[..Math.Max(SearchTerms.ShortestPart, folded.Length - EndingLetters)];

    /// <summary>What each text prints that holds <paramref name="pattern"/>, or is it where it is too short to be part of one.</summary>
    private static async Task<Dictionary<int, Held>> Holding(
        NpgsqlConnection connection,
        string folded,
        string pattern,
        CancellationToken cancellationToken)
    {
        // A pattern of fewer than three letters has no trigram to look up, and LIKE would read the table.
        await using var command = new NpgsqlCommand { Connection = connection };
        command.Parameters.AddWithValue("typed", folded);
        command.Parameters.AddWithValue("begins", LikePatterns.Exactly(folded) + "%");
        command.Parameters.AddWithValue("whole", LikePatterns.Containing(folded));
        command.Parameters.AddWithValue("form", pattern);
        command.Parameters.AddWithValue("inside", LikePatterns.Containing(pattern));
        command.CommandText =
            $"""
             SELECT text_id,
                    min(CASE WHEN form = @typed THEN {FormTier.Typed} WHEN form LIKE @begins THEN {FormTier.Begins}
                             WHEN form LIKE @whole THEN {FormTier.Inside} ELSE {FormTier.Inside + 1} END),
                    sum(occurrences)::bigint
             FROM text_form
             WHERE {(pattern.Length >= SearchTerms.ShortestPart ? "form = @form OR form LIKE @inside" : "form = @form")}
             GROUP BY text_id
             """;
        var holding = new Dictionary<int, Held>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            holding[reader.GetInt32(0)] = new Held(reader.GetInt32(1), reader.GetInt64(2));
        }

        return holding;
    }

    /// <summary>A character of the scripts written without spaces between words.</summary>
    private static bool IsIdeograph(char character) =>
        character is >= '\u2E80' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF';
}

/// <summary>The other texts a query finds verses in, most first.</summary>
internal record SearchElsewhereResponse(IList<SearchElsewhereText> Items);

/// <param name="Corpus">The text, by its slug.</param>
/// <param name="Language">The text's language, ISO 639-3.</param>
/// <param name="Total">How many verses it finds there, as the search would on choosing that text.</param>
internal record SearchElsewhereText(string Corpus, string Language, int Total)
{
    /// <summary>
    /// Whether the text prints every word as it was typed, not only a form of it or a word holding it:
    /// «gallo cantó» is the Reina-Valera's spelling, and the Almeida's only in part.
    /// </summary>
    public bool Exact { get; init; }
}
