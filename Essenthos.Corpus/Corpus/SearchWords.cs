using Essenthos.Core.Loading.Links;

namespace Essenthos.Core.Corpus;

/// <summary>
/// What a verse search makes of a word in each language: the stem two forms of it share, and which
/// words of the language are only its joints.
///
/// <para>
/// The stem comes from Postgres's Snowball dictionary where the language has one, read in SQL by
/// <see cref="Dictionary"/>, both when the forms of a text are counted and when a reader's term is
/// read, so the two cannot disagree. Ukrainian has none there and is stemmed by
/// <see cref="SlavicStemmer"/>, the aligner's Snowball Russian with the Ukrainian endings, on both
/// sides too. A language with neither — Hebrew, Greek, Latin, Syriac, Ge'ez and the rest — is searched
/// by the word as folded, as it always was.
/// </para>
/// </summary>
internal static class SearchWords
{
    /// <summary>The Snowball dictionaries Postgres ships, by the corpus's language codes.</summary>
    private static readonly IReadOnlyDictionary<string, string> Dictionaries = new Dictionary<string, string>
    {
        ["eng"] = "english_stem",
        ["rus"] = "russian_stem",
        ["deu"] = "german_stem",
        ["fra"] = "french_stem",
        ["spa"] = "spanish_stem",
        ["por"] = "portuguese_stem",
        ["arb"] = "arabic_stem",
        ["hin"] = "hindi_stem",
        ["tam"] = "tamil_stem",
    };

    private const string Ukrainian = "ukr";

    /// <summary>
    /// The accents a reader of the language leaves off when typing, and the letters they stand on.
    /// Only marks that never make a different word of their own right: Spanish <em>ñ</em> is no
    /// <em>n</em> with a mark but a letter (<em>año</em> is not <em>ano</em>) and stays out, and
    /// German <em>ä ö ü ß</em>, which a reader writes as <em>ae oe ue ss</em> or plain, are not one
    /// letter for one letter and are folded apart, by <see cref="Unaccented"/> and <see cref="SpelledOut"/>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, (string From, string To)> Accents = new Dictionary<string, (string, string)>
    {
        ["spa"] = ("áéíóúü", "aeiouu"),
        ["por"] = ("áàâãçéêíóôõú", "aaaaceeiooou"),
        ["fra"] = ("àâäçéèêëîïôöùûüÿ", "aaaceeeeiioouuuy"),
    };

    /// <summary>The letters a search in this language reads as their unaccented kind, as the arguments of SQL's <c>translate</c>; null where none are.</summary>
    public static (string From, string To)? Accented(string? language) =>
        language is not null && Accents.TryGetValue(language, out var accents) ? accents : null;

    private const string German = "deu";

    /// <summary>Whether a search in this language reads a word without the marks or the spellings its text prints.</summary>
    public static bool Folds(string? language) => language == German || Accented(language) is not null;

    /// <summary>
    /// A lower-case word without the accents a reader of its language does not type: <em>corazón</em> is
    /// <em>corazon</em>. German is read the way a reader types it: <em>ä ö ü</em> as <em>a o u</em> and
    /// <em>ß</em> (or capital <em>ẞ</em>) as <em>ss</em>, so <em>über</em> is <em>uber</em>; <em>ae oe ue</em> stay.
    /// </summary>
    public static string Unaccented(string word, string? language)
    {
        if (language == German)
        {
            return word.ToLowerInvariant().Replace('ä', 'a').Replace('ö', 'o').Replace('ü', 'u').Replace("ß", "ss", StringComparison.Ordinal);
        }

        if (Accented(language) is not { } accents)
        {
            return word;
        }

        return string.Create(word.Length, (word, accents), static (kept, state) =>
        {
            for (var at = 0; at < kept.Length; at++)
            {
                var found = state.accents.From.IndexOf(state.word[at]);
                kept[at] = found < 0 ? state.word[at] : state.accents.To[found];
            }
        });
    }

    /// <summary>
    /// A lower-case German word with its umlauts written out as a writer without them does:
    /// <em>über</em> is <em>ueber</em>, <em>Straße</em> is <em>strasse</em>. The other spelling a word of the text
    /// is searchable under; a typed <em>ue</em> is never folded the other way, so <em>Feuer</em> stays.
    /// </summary>
    public static string SpelledOut(string word) =>
        word.ToLowerInvariant().Replace("ä", "ae", StringComparison.Ordinal).Replace("ö", "oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal).Replace("ß", "ss", StringComparison.Ordinal);

    /// <summary>Whether a form the text prints is the word a reader typed, <paramref name="key"/> being <see cref="Unaccented"/> of it, under any spelling the language reads it by.</summary>
    public static bool Spells(string form, string key, string? language) =>
        Unaccented(form, language) == key || (language == German && SpelledOut(form) == key);

    /// <summary>
    /// The SQL condition that a column's value is the typed word under a folding of this language, the word
    /// being <c>@fold</c> (<see cref="Unaccented"/> of what was typed). Spanish, Portuguese and French fold with
    /// <c>translate</c> (parameters <c>@from</c>, <c>@to</c>); German matches the column read either way.
    /// </summary>
    public static string FoldMatches(string? language, string column) =>
        language == German
            ? $"(replace(translate({column}, 'äöü', 'aou'), 'ß', 'ss') = @fold OR replace(replace(replace(replace({column}, 'ä', 'ae'), 'ö', 'oe'), 'ü', 'ue'), 'ß', 'ss') = @fold)"
            : $"translate({column}, @from, @to) = @fold";

    /// <summary>The Postgres dictionary that stems this language, or null where none does.</summary>
    public static string? Dictionary(string? language) =>
        language is not null ? Dictionaries.GetValueOrDefault(language) : null;

    /// <summary>Whether this language's words are stemmed here rather than by Postgres.</summary>
    public static bool StemmedHere(string? language) => language == Ukrainian;

    /// <summary>Whether a search of a text in this language matches the forms of a word, not only the one typed.</summary>
    public static bool Stems(string? language) => StemmedHere(language) || Dictionary(language) is not null;

    /// <summary>The stem of a folded word, where it is made here; null where Postgres makes it or nobody does.</summary>
    public static string? StemHere(string folded, string? language) =>
        StemmedHere(language) ? UkrainianVerb(SlavicStemmer.Stem(folded)) : null;

    /// <summary>
    /// What the Snowball Russian stem leaves of a Ukrainian verb's own suffixes: <em>працювати</em> stems
    /// to <em>працюв</em>, <em>працюють</em> to <em>працюют</em> and <em>працює</em> to <em>прац</em>,
    /// three words where a reader typed one. The aligner counts with the stem as it is; a search, which
    /// matches a reader's form to the text's, takes the suffix off too.
    /// </summary>
    private static string UkrainianVerb(string stem)
    {
        foreach (var suffix in VerbSuffixes)
        {
            if (stem.EndsWith(suffix, StringComparison.Ordinal) && stem.Length - suffix.Length >= ShortestVerbStem)
            {
                return stem[..^suffix.Length];
            }
        }

        return stem;
    }

    /// <summary>Longest first, so <em>-ююч</em> comes off before <em>-юч</em>.</summary>
    private static readonly string[] VerbSuffixes = ["ююч", "уюч", "юют", "уют", "юйт", "уйт", "ают", "яют", "юв", "ув", "юч", "ют"];

    private const int ShortestVerbStem = 3;

    /// <summary>
    /// The joints of each language: conjunctions and prepositions a reader quoting from memory puts in
    /// or leaves out, and a translation words either way. A verse need not hold them to be found; a
    /// verse that does is ranked above one that does not. <em>Не</em> and its kind are never among them:
    /// leaving out a negation reverses the verse.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string[][]> Joints = new Dictionary<string, string[][]>
    {
        // Each group is one joint in its spellings: Ukrainian writes «і» or «й», «у» or «в», by the sound
        // around it, so a reader's «і» is the text's «й».
        [Ukrainian] = [["і", "й"], ["у", "в"], ["та"]],
        ["rus"] = [["и"], ["в", "во"]],
        ["eng"] = [["and"], ["the"], ["a"], ["an"]],
        ["deu"] = [["und"]],
        ["fra"] = [["et"]],
        ["spa"] = [["y", "e"]],
        ["por"] = [["e"]],
    };

    /// <summary>
    /// The spellings a joint is written in, the one typed among them, or null where the folded word
    /// is not a joint of the language.
    /// </summary>
    public static IReadOnlyList<string>? Joint(string folded, string? language) =>
        language is not null && Joints.TryGetValue(language, out var joints)
            ? joints.FirstOrDefault(group => group.Contains(folded))
            : null;
}
