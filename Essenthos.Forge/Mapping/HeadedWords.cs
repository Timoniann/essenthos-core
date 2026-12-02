using System.Text.Json;
using Essenthos.Core.Conversion;
using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// The Greek function words of a Greek–Hebrew pair whose place the linking conventions decide from their head word's link:
/// the article, a personal pronoun and a preposition, each beside a Greek word that a correspondence of the pair's method files
/// (<see cref="PairLinkFiles"/>) places on one Hebrew content word. What each proposes is read off that Hebrew word and the
/// words before it:
/// <list type="bullet">
/// <item><see cref="Article"/> (L37): the Hebrew article before the head's word, written or swallowed by a prefix; τοῦ before
/// an infinitive on its לְ; else, where the Hebrew word is definite by itself (a name, a pronominal suffix, the divine names, a
/// construct before a definite word), that word.</item>
/// <item><see cref="IndefiniteArticle"/> (L37): an article whose Hebrew word is a common noun or adjective with none of that,
/// no prefix and no referent unique by itself (heaven, earth, sea …): no counterpart.</item>
/// <item><see cref="Pronoun"/> (L11, L13): μου, σου, αὐτοῦ … beside its head, on the head's Hebrew word that carries a
/// pronominal suffix of the same person and number (and gender, in the third singular).</item>
/// <item><see cref="Preposition"/> (L19, L37): a preposition before its head (an article between), on the Hebrew prefix or
/// preposition of its own kind before the head's word (an article between).</item>
/// </list>
/// Every proposal names its head, the Greek word and the Hebrew word of the correspondence it hangs on: the merge sets it
/// only where that correspondence stands and the function word is bare (<see cref="MappingMerge"/>).
/// </summary>
internal static class HeadedWords
{
    public const string Article = "article";
    public const string IndefiniteArticle = "article-indefinite";
    public const string Pronoun = "pronoun";
    public const string Preposition = "preposition";

    /// <param name="Kind">Which rule proposed it.</param>
    /// <param name="Greek">The function word, an id of the Greek text.</param>
    /// <param name="Hebrew">The Hebrew word it renders, or null for no counterpart.</param>
    /// <param name="GreekHead">The Greek word of the correspondence it hangs on.</param>
    /// <param name="HebrewHead">The Hebrew word of that correspondence.</param>
    public sealed record Proposal(string Kind, int Greek, int? Hebrew, int GreekHead, int HebrewHead, string Reason);

    private const string Greek = "grc";
    private const string Hebrew = "hbo";
    private const string HebrewArticle = "H9009";
    private const string Lamed = "H9005";

    private static readonly HashSet<string> ContentParts = ["subs", "adjv", "nmpr", "verb"];
    private static readonly HashSet<string> Participles = ["ptca", "ptcp"];
    private const string InfinitiveConstruct = "infc";

    /// <summary>אֱלֹהִים, אֵל, אֱלוֹהַּ, the name, יָהּ, אֲדֹנָי, עֶלְיוֹן, שַׁדַּי: definite by themselves where they name God.</summary>
    private static readonly HashSet<string> DivineNouns = ["H430", "H410", "H433", "H3068", "H3069", "H3050", "H136", "H5945", "H7706"];

    /// <summary>Heaven, earth, sea, sun, moon, world, Sheol, the deep: poetry leaves them bare though each is one of a kind.</summary>
    private static readonly HashSet<string> UniqueReferents = ["H8064", "H776", "H3220", "H8121", "H3394", "H8398", "H7585", "H8415"];

    /// <summary>The Hebrew prefixes and prepositions, by Strong number, and the Greek prepositions (lemmas) of their kind.</summary>
    private static readonly Dictionary<string, HashSet<string>> PrepositionKinds = new(StringComparer.Ordinal)
    {
        ["H9003"] = ["ἐν", "εἰς", "ἐπί", "διά", "κατά", "μετά"],
        ["H9005"] = ["εἰς", "πρός", "ἐπί", "ἕνεκα", "ἕνεκεν", "κατά", "ὑπέρ", "περί"],
        ["H9004"] = ["ὡς", "καθώς", "ὥσπερ", "ὡσεί", "καθά", "καθάπερ", "κατά"],
        ["H4480"] = ["ἀπό", "ἐκ", "παρά", "ὑπό", "ὑπέρ"],
        ["H5921"] = ["ἐπί", "περί", "ὑπέρ", "κατά"],
        ["H413"] = ["πρός", "εἰς", "ἐπί"],
        ["H5973"] = ["μετά", "παρά", "σύν"],
        ["H5704"] = ["ἕως", "μέχρι", "ἄχρι"],
    };

    private static readonly HashSet<string> GreekPrepositions = [.. PrepositionKinds.Values.SelectMany(lemmas => lemmas)];

    /// <summary>The dative articles, as the Greek text normalises them: before an indeclinable name they carry its case (L38).</summary>
    private static readonly HashSet<string> DativeArticles = ["τω", "τη", "τοισ", "ταισ"];

    /// <summary>The personal pronouns, as the Greek text normalises them, with the person, number and gender of the suffix they render.</summary>
    private static readonly Dictionary<string, (string Person, string Number, string? Gender)> Pronouns = new(StringComparer.Ordinal)
    {
        ["μου"] = ("p1", "sg", null), ["εμου"] = ("p1", "sg", null), ["με"] = ("p1", "sg", null), ["μοι"] = ("p1", "sg", null),
        ["σου"] = ("p2", "sg", null), ["σε"] = ("p2", "sg", null), ["σοι"] = ("p2", "sg", null),
        ["αυτου"] = ("p3", "sg", "m"), ["αυτον"] = ("p3", "sg", "m"), ["αυτω"] = ("p3", "sg", "m"),
        ["αυτησ"] = ("p3", "sg", "f"), ["αυτην"] = ("p3", "sg", "f"),
        ["αυτων"] = ("p3", "pl", null), ["αυτουσ"] = ("p3", "pl", null), ["αυτοισ"] = ("p3", "pl", null), ["αυτασ"] = ("p3", "pl", null),
        ["ημων"] = ("p1", "pl", null), ["ημασ"] = ("p1", "pl", null), ["ημιν"] = ("p1", "pl", null),
        ["υμων"] = ("p2", "pl", null), ["υμασ"] = ("p2", "pl", null), ["υμιν"] = ("p2", "pl", null),
    };

    /// <summary>Whether the rules speak about the pair: Greek against Hebrew.</summary>
    public static bool Speaks(ProductText from, ProductText to) => from.Language == Greek && to.Language == Hebrew;

    /// <summary>
    /// The proposals of the kinds asked for, in the books <paramref name="covers"/> lets each hold in, from the correspondences of
    /// <paramref name="drawn"/> (rows of the pair's method files, as keys).
    /// </summary>
    public static List<Proposal> Find(ProductText greek, ProductText hebrew, IEnumerable<MappingRow> drawn, Func<string, int, bool> covers)
    {
        var greekIds = PairLinkFiles.Ids(greek);
        var hebrewIds = PairLinkFiles.Ids(hebrew);
        var heads = new Dictionary<int, SortedSet<int>>();
        var pronounsOn = new HashSet<int>();
        foreach (var row in drawn.Where(row => row.Relation is "renders" or "equals"))
        {
            var to = PairLinkFiles.Words(row.To, hebrewIds);
            foreach (var word in PairLinkFiles.Words(row.From, greekIds))
            {
                if (!heads.TryGetValue(word, out var targets))
                {
                    heads[word] = targets = [];
                }

                targets.UnionWith(to);
                if (Pronouns.ContainsKey(Normal(greek.Words[word])))
                {
                    pronounsOn.UnionWith(to);
                }
            }
        }

        var hebrewWords = new HebrewWords(hebrew);
        var proposals = new List<Proposal>();
        foreach (var verse in greek.Verses)
        {
            var book = verse.Book;
            bool Wants(string kind) => covers(kind, book);
            if (!Wants(Article) && !Wants(IndefiniteArticle) && !Wants(Pronoun) && !Wants(Preposition))
            {
                continue;
            }

            var words = greek.InVerse(verse).ToList();
            for (var at = 0; at < words.Count; at++)
            {
                var word = greek.Words[words[at]];
                if (IsArticle(word) && (Wants(Article) || Wants(IndefiniteArticle)))
                {
                    if (ArticleProposal(words, at, greek, heads, hebrewWords) is { } article && Wants(article.Kind))
                    {
                        proposals.Add(article);
                    }
                }
                else if (Wants(Pronoun) && Pronouns.TryGetValue(Normal(word), out var suffix))
                {
                    if (PronounProposal(words, at, suffix, heads, hebrewWords) is { } pronoun)
                    {
                        proposals.Add(pronoun);
                    }
                }
                else if (Wants(Preposition) && word.Lemma is { } lemma && GreekPrepositions.Contains(lemma))
                {
                    if (PrepositionProposal(words, at, lemma, greek, heads, hebrewWords) is { } preposition)
                    {
                        proposals.Add(preposition);
                    }
                }
            }
        }

        // A suffix renders one pronoun: where two would land on one word, or a correspondence already places a pronoun there, none is proposed.
        var crowded = proposals.Where(p => p.Kind == Pronoun).GroupBy(p => p.Hebrew).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        proposals.RemoveAll(p => p.Kind == Pronoun && (crowded.Contains(p.Hebrew) || pronounsOn.Contains(p.Hebrew!.Value)));
        return proposals;
    }

    private static Proposal? ArticleProposal(List<int> words, int at, ProductText greek, Dictionary<int, SortedSet<int>> heads, HebrewWords hebrew)
    {
        if (at + 1 >= words.Count || IsArticle(greek.Words[words[at + 1]]))
        {
            return null;
        }

        var head = words[at + 1];
        var article = greek.Words[words[at]];
        if (greek.Words[head].Lemma is { } lemma && GreekPrepositions.Contains(lemma) || !Agrees(Normal(article), Normal(greek.Words[head]))
            || OneContentWord(head, heads, hebrew) is not { } target)
        {
            return null;
        }

        var tense = hebrew.Field(target, "tense");
        if (hebrew.Part(target) == "verb" && !Participles.Contains(tense ?? string.Empty) && tense != InfinitiveConstruct)
        {
            return null;
        }

        var before = hebrew.Before(target);
        if (before is { } written && hebrew.Strong(written) == HebrewArticle)
        {
            return new Proposal(Article, words[at], written, head, target, "L37: the article on the Hebrew article");
        }

        if (before is { } lamed && hebrew.Strong(lamed) == Lamed
            && (Normal(article) == "του" && tense == InfinitiveConstruct || DativeArticles.Contains(Normal(article)) && hebrew.Part(target) == "nmpr"))
        {
            return new Proposal(Article, words[at], lamed, head, target,
                tense == InfinitiveConstruct ? "L37: τοῦ before an infinitive on its לְ" : "L38: the dative article of a name on its לְ");
        }

        if (Definite(target, hebrew))
        {
            return new Proposal(Article, words[at], target, head, target, "L37: the article with a Hebrew noun definite by itself");
        }

        var indefinite = hebrew.Part(target) is "subs" or "adjv"
                         && hebrew.Field(target, "state") is null or "a"
                         && !UniqueReferents.Contains(hebrew.Strong(target) ?? string.Empty)
                         && (before is not { } prefix || !PrepositionKinds.ContainsKey(hebrew.Strong(prefix) ?? string.Empty));
        return indefinite
            ? new Proposal(IndefiniteArticle, words[at], null, head, target, "L37: the article before an indefinite Hebrew noun has no counterpart")
            : null;
    }

    private static Proposal? PronounProposal(
        List<int> words, int at, (string Person, string Number, string? Gender) suffix, Dictionary<int, SortedSet<int>> heads, HebrewWords hebrew)
    {
        foreach (var side in new[] { -1, 1 })
        {
            var next = at + side;
            if (next < 0 || next >= words.Count || !heads.TryGetValue(words[next], out var targets))
            {
                continue;
            }

            var agreeing = targets.Where(target => hebrew.Agrees(target, suffix)).ToList();
            if (agreeing.Count == 1)
            {
                return new Proposal(Pronoun, words[at], agreeing[0], words[next], agreeing[0], "L11, L13: the pronoun on the word carrying its suffix");
            }

            if (agreeing.Count > 1)
            {
                return null;
            }
        }

        return null;
    }

    private static Proposal? PrepositionProposal(
        List<int> words, int at, string lemma, ProductText greek, Dictionary<int, SortedSet<int>> heads, HebrewWords hebrew)
    {
        var next = at + 1;
        while (next < words.Count && IsArticle(greek.Words[words[next]]))
        {
            next++;
        }

        if (next >= words.Count || OneContentWord(words[next], heads, hebrew) is not { } target)
        {
            return null;
        }

        var before = hebrew.Before(target);
        if (before is { } article && hebrew.Strong(article) == HebrewArticle)
        {
            before = hebrew.Before(article);
        }

        return before is { } prefix && PrepositionKinds.TryGetValue(hebrew.Strong(prefix) ?? string.Empty, out var lemmas) && lemmas.Contains(lemma)
            ? new Proposal(Preposition, words[at], prefix, words[next], target, "L19, L37: the preposition on the Hebrew prefix of its kind")
            : null;
    }

    private static int? OneContentWord(int head, Dictionary<int, SortedSet<int>> heads, HebrewWords hebrew)
    {
        if (!heads.TryGetValue(head, out var targets))
        {
            return null;
        }

        var content = targets.Where(target => ContentParts.Contains(hebrew.Part(target) ?? string.Empty)).Take(2).ToList();
        return content.Count == 1 ? content[0] : null;
    }

    private static bool Definite(int word, HebrewWords hebrew)
    {
        if (hebrew.Part(word) == "nmpr" || hebrew.Suffixed(word) || DivineNouns.Contains(hebrew.Strong(word) ?? string.Empty))
        {
            return true;
        }

        if (hebrew.Field(word, "state") != "c" || hebrew.After(word) is not { } genitive)
        {
            return false;
        }

        return hebrew.Strong(genitive) == HebrewArticle || hebrew.Part(genitive) == "nmpr" || hebrew.Suffixed(genitive)
               || DivineNouns.Contains(hebrew.Strong(genitive) ?? string.Empty);
    }

    private static bool IsArticle(TextWord word) => word.Lemma == "ὁ";

    /// <summary>
    /// Whether an article may be its next word's: a word ending as a genitive or a dative plural takes only an article of that
    /// case (τοῖς Περσῶν … ἐνδόξοις is the article of ἐνδόξοις, not of Περσῶν), or ὁ for a nominative in -ων (ὁ ἄρχων). Other
    /// endings say too little to refuse.
    /// </summary>
    private static bool Agrees(string article, string word) =>
        word.EndsWith("ων", StringComparison.Ordinal) ? article is "των" or "ο"
        : word.EndsWith("οισ", StringComparison.Ordinal) || word.EndsWith("αισ", StringComparison.Ordinal) ? article is "τοισ" or "ταισ"
        : true;

    private static string Normal(TextWord word) => (word.Normalised ?? word.Surface).ToLowerInvariant();

    /// <summary>The Hebrew words' parts of speech, states and suffixes, read from their morphology once each.</summary>
    private sealed class HebrewWords(ProductText text)
    {
        private readonly Dictionary<int, Dictionary<string, string>> _fields = [];
        private readonly Dictionary<int, (VerseKey Verse, int At)> _place = Places(text);

        public string? Strong(int word) => text.Words[word].Strong;

        public string? Part(int word) => Field(word, "pos");

        public bool Suffixed(int word) => Field(word, "suffixPerson") is not null;

        public bool Agrees(int word, (string Person, string Number, string? Gender) suffix) =>
            Field(word, "suffixPerson") == suffix.Person && Field(word, "suffixNumber") == suffix.Number
            && (suffix.Gender is null || Field(word, "suffixGender") == suffix.Gender);

        public int? Before(int word) => Neighbour(word, -1);

        public int? After(int word) => Neighbour(word, 1);

        public string? Field(int word, string name)
        {
            if (!_fields.TryGetValue(word, out var fields))
            {
                _fields[word] = fields = Read(text.Words[word].Morphology);
            }

            return fields.GetValueOrDefault(name);
        }

        private int? Neighbour(int word, int side)
        {
            var (verse, at) = _place[word];
            var words = text.InVerse(verse).ToList();
            var next = at + side;
            return next >= 0 && next < words.Count ? words[next] : null;
        }

        private static Dictionary<int, (VerseKey, int)> Places(ProductText text)
        {
            var places = new Dictionary<int, (VerseKey, int)>(text.Words.Count);
            foreach (var verse in text.Verses)
            {
                var at = 0;
                foreach (var word in text.InVerse(verse))
                {
                    places[word] = (verse, at++);
                }
            }

            return places;
        }

        private static Dictionary<string, string> Read(string? morphology)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(morphology))
            {
                return fields;
            }

            using var json = JsonDocument.Parse(morphology);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                return fields;
            }

            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    fields[property.Name] = property.Value.GetString()!;
                }
            }

            return fields;
        }
    }
}
