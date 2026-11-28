namespace Essenthos.Core.Utils;

/// <summary>
/// Hebrew vowel points and Greek accents are separate codepoints, so a correctly spelled query
/// answers nothing against text that carries them: the unaccented Greek word is not a substring of
/// the accented one, and the unpointed Hebrew word is not a substring of the pointed one. Folding
/// removes them from both sides of the comparison; the stored text is never changed, only the
/// column that is searched against.
///
/// The folding is done by Postgres on both sides — the migration that fills
/// <c>original_words.normalized_text</c> and the search that folds the caller's term run the same
/// expression over the same pattern. Doing one of the two in C# looked simpler and was wrong: the
/// API is built with <c>InvariantGlobalization</c>, under which <c>String.Normalize</c> is a
/// no-op, so a precomposed accent would have survived on the query side and matched nothing.
/// </summary>
public static class DiacriticFolding
{
    /// <summary>
    /// The combining marks that occur in the loaded corpora, as a Postgres regex character class.
    /// Postgres has no Unicode-property classes, so the range is spelled out.
    ///
    /// Greek uses U+0300-U+036F; Hebrew uses U+0591-U+05BD (accents and points), U+05BF (rafe),
    /// U+05C1 and U+05C2 (shin and sin dots), U+05C4 and U+05C5 (marks) and U+05C7 (qamats
    /// qatan). The gaps matter: U+05BE (maqaf) and U+05C0 (paseq) are punctuation rather than
    /// marks, and stripping them would join words the text separates.
    /// </summary>
    public const string CombiningMarkPattern =
        "[\u0300-\u036F\u0591-\u05BD\u05BF\u05C1\u05C2\u05C4\u05C5\u05C7]";

    /// <summary>
    /// The letters transliteration schemes use for the glottal stop and the pharyngeal \u2014 the
    /// modifier apostrophes that open a transliteration like the one for elohim. They are letters
    /// rather than marks, so decomposition leaves them in place, and nobody searching for the word
    /// types them.
    /// </summary>
    public const string ModifierLetterPattern = "[\u02B9\u02BA\u02BB\u02BC\u02BD\u2018\u2019']";

    /// <summary>
    /// The folding itself, as a Postgres expression over one column or parameter. Kept here so the
    /// migration that fills a folded column and the query that folds the caller's term are the
    /// same text and cannot drift apart.
    /// </summary>
    public static string Expression(string source)
    {
        return $"lower(regexp_replace(regexp_replace(normalize({source}, NFD), " +
               $"'{Quoted(CombiningMarkPattern)}', '', 'g'), '{Quoted(ModifierLetterPattern)}', '', 'g'))";
    }

    /// <summary>
    /// A looser folding for Strong's Hebrew transliterations, which spell a word as no reader types
    /// it: <em>shâlôwm</em>, <em>chêçêd</em>, <em>ʼĕlôhîym</em>, <em>ṭôwb</em>. Both sides fold to
    /// what the everyday spellings of a word share:
    /// <list type="bullet">
    /// <item>the vowel letters Strong writes after a long vowel go (<em>ôw</em>, <em>ûw</em>,
    /// <em>îy</em>, <em>êy</em>), then every mark; the samekh's <em>ç</em> is <em>s</em>, the
    /// raised shewa <em>ᵉ</em> is <em>e</em>, and the aleph, the ayin, spaces and hyphens go;</item>
    /// <item>the letters a Hebrew sound is written with one way or another become one: <em>ch</em>
    /// and <em>kh</em> are <em>h</em> (chesed, khesed, hesed), <em>ph</em> and <em>f</em> are
    /// <em>p</em>, <em>th</em> is <em>t</em>, <em>ts</em> and <em>tz</em> are <em>s</em> (tsedeq,
    /// tzedek, sedeq), <em>q</em> is <em>k</em>, <em>v</em> and <em>w</em> are <em>b</em> (the
    /// spirant bet of kavod and tov), <em>j</em> and <em>y</em> are <em>i</em>;</item>
    /// <item>a doubled letter is one (shabbath, shabat).</item>
    /// </list>
    /// A kaph is not an <em>h</em>: <em>k</em> stands for the qoph as well, and qodesh is not
    /// chodesh. The kaph written <em>ch</em> (melech) is a spelling the folding does not reach.
    /// Mark and modifier classes are spelled out as in <see cref="Expression"/>: the regex has no
    /// Unicode properties, and a decomposed capital is folded by the ASCII <c>lower</c>.
    /// </summary>
    public static string Transliteration(string source)
    {
        var folded = $"lower(normalize({source}, NFD))";
        folded = $"replace({folded}, 'c\u0327', 's')";
        folded = $"regexp_replace({folded}, '([ou])\u0302w', '\\1', 'g')";
        folded = $"regexp_replace({folded}, '([ie])\u0302y', '\\1', 'g')";
        folded = $"regexp_replace({folded}, '[\u0300-\u036F]', '', 'g')";
        folded = $"translate({folded}, '\u1D49\u0259', 'ee')";
        folded = $"regexp_replace({folded}, '{Quoted("[\u02B9\u02BA\u02BB\u02BC\u02BD\u02E2\u2018\u2019' -]")}', '', 'g')";
        folded = $"regexp_replace({folded}, '[ck]h', 'h', 'g')";
        folded = $"replace({folded}, 'ph', 'p')";
        folded = $"replace({folded}, 'th', 't')";
        folded = $"regexp_replace({folded}, 't[sz]', 's', 'g')";
        folded = $"translate({folded}, 'jyfqvw', 'iipkbb')";
        return $"regexp_replace({folded}, '(.)\\1+', '\\1', 'g')";
    }

    /// <summary>
    /// The modifier-letter class contains an apostrophe, which closes the SQL string literal it is
    /// embedded in unless it is doubled.
    /// </summary>
    private static string Quoted(string pattern)
    {
        return pattern.Replace("'", "''");
    }
}
