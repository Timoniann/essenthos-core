using System.Text;
using System.Text.RegularExpressions;
using Essenthos.Core.Conversion;
using Essenthos.Core.Products;

namespace Essenthos.Core.Lexicons;

/// <summary>
/// The key the form dictionaries (<see cref="FormDictionaries"/>) file a word's meaning under: the written form, its grammar in
/// words and its English gloss, <c>בָּרָא|verb qatal qal 3msg|he.created</c>. The model was asked about forms by these keys, so
/// they are made here exactly as <c>scripts/haiku-map/prepare.py</c> made them, from MACULA's morphology and gloss: a key that
/// differs by one letter finds no meaning, and a meaning found under the wrong key would be another form's.
///
/// <para>
/// **Hebrew.** MACULA Hebrew's morphs are grouped as the script grouped them (a morph whose code begins with <c>S</c>, a
/// pronoun suffix, goes with the morph before it) and given to BHSA's words of the verse in order, by consonants: a word takes
/// groups until their consonants are its own. A letterless BHSA word (the article inside <c>בַּ</c>) takes a letterless group,
/// a letterless group BHSA lacks is skipped, and where the consonants part (MACULA's qere against BHSA's ketiv) the rest of the
/// verse has no MACULA at all. The key is the form without cantillation and maqaf, the grammar of the word's first morph and
/// of each morph after it, and the morphs' glosses; a word without MACULA is keyed by its form and BHSA's gloss alone.
/// </para>
///
/// <para>
/// **Greek.** MACULA Greek's words of a verse are Nestle's words of the verse one for one, where the two count the same; the
/// key is MACULA's normalised form, its grammar and its gloss. Elsewhere (a verse whose count differs, a lettered verse) a
/// word is keyed by Nestle's own letters and gloss, as the script keyed it.
/// </para>
///
/// <para>
/// MACULA's <c>gloss</c> and <c>english</c> columns (Andi Wu's Cherith glosses, CC BY 4.0) are read only into the key, which is
/// never served.
/// </para>
/// </summary>
internal static partial class FormKeys
{
    /// <summary>MACULA Hebrew's table under Resources/.</summary>
    public const string HebrewTable = "MaculaHebrew/tsv/macula-hebrew.tsv";

    /// <summary>MACULA Greek's table of Nestle 1904 under Resources/.</summary>
    public const string GreekTable = "Macula/tsv/macula-greek-Nestle1904.tsv";

    /// <summary>One row of a MACULA table, its columns by name; an absent column reads as empty.</summary>
    internal sealed class Row(Dictionary<string, int> columns, string[] fields)
    {
        public string this[string name] => columns.TryGetValue(name, out var at) && at < fields.Length ? fields[at] : "";

        /// <summary>The book, chapter and verse of the row's <c>xml:id</c> (<c>o010010010011</c>, <c>n40001001001</c>).</summary>
        public (int Book, int Chapter, int Verse) Verse
        {
            get
            {
                var id = this["xml:id"];
                return (int.Parse(id.AsSpan(1, 2)), int.Parse(id.AsSpan(3, 3)), int.Parse(id.AsSpan(6, 3)));
            }
        }
    }

    /// <summary>The rows of a MACULA table. A field is taken as it stands: the columns read here hold no quoted field.</summary>
    internal static IEnumerable<Row> Rows(IEnumerable<string> lines)
    {
        Dictionary<string, int>? columns = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (columns is null)
            {
                columns = line.Split('\t').Select((name, at) => (name, at)).ToDictionary(c => c.name, c => c.at, StringComparer.Ordinal);
                continue;
            }

            if (line.Length > 0)
            {
                yield return new Row(columns, line.Split('\t'));
            }
        }
    }

    /// <summary>Every BHSA word's key but the words BHSA does not print (<see cref="TextWord.Elided"/>), which no dictionary renders.</summary>
    public static Dictionary<WordKey, string> Hebrew(IEnumerable<TextWord> words, IEnumerable<string> macula)
    {
        var groups = new Dictionary<(int, int, int), List<List<Row>>>();
        foreach (var row in Rows(macula))
        {
            var verse = row.Verse;
            if (!groups.TryGetValue(verse, out var list))
            {
                groups[verse] = list = [];
            }

            if (row["morph"].StartsWith('S') && list.Count > 0)
            {
                list[^1].Add(row);
            }
            else
            {
                list.Add([row]);
            }
        }

        var keys = new Dictionary<WordKey, string>();
        foreach (var verse in words.GroupBy(w => w.Key.Verse))
        {
            var held = verse.OrderBy(w => w.Key.Position).ToList();
            var parts = verse.Key.VerseLabel.Length == 0
                ? Join(held, groups.GetValueOrDefault((verse.Key.Book, verse.Key.Chapter, verse.Key.Verse)) ?? [])
                : new List<Row>?[held.Count];
            for (var i = 0; i < held.Count; i++)
            {
                var word = held[i];
                if (word.Elided)
                {
                    continue;
                }

                var morphs = parts[i];
                var gloss = word.Gloss ?? "";
                var english = morphs is null ? "" : string.Join(' ', morphs.Select(m => First(m["gloss"], m["english"])));
                var grammar = morphs is null ? "" : HebrewGrammar(morphs);
                var form = Plain(word.Surface);
                keys[word.Key] = $"{(form.Length > 0 ? form : $"[{First(gloss, "elided")}]")}|{grammar}|{First(english, gloss)}";
            }
        }

        return keys;
    }

    /// <summary>Every Nestle word's key.</summary>
    public static Dictionary<WordKey, string> Greek(IEnumerable<TextWord> words, IEnumerable<string> macula)
    {
        var rows = Rows(macula).GroupBy(row => row.Verse).ToDictionary(g => g.Key, g => g.ToList());
        var keys = new Dictionary<WordKey, string>();
        foreach (var verse in words.GroupBy(w => w.Key.Verse))
        {
            var held = verse.OrderBy(w => w.Key.Position).ToList();
            var theirs = verse.Key.VerseLabel.Length == 0
                ? rows.GetValueOrDefault((verse.Key.Book, verse.Key.Chapter, verse.Key.Verse))
                : null;
            var paired = theirs is not null && theirs.Count == held.Count;
            for (var i = 0; i < held.Count; i++)
            {
                var word = held[i];
                var gloss = word.Gloss ?? "";
                keys[word.Key] = paired
                    ? $"{theirs![i]["normalized"]}|{GreekGrammar(theirs[i])}|{First(First(theirs[i]["gloss"], theirs[i]["english"]), gloss)}"
                    : $"{word.Surface}||{gloss}";
            }
        }

        return keys;
    }

    /// <summary>The first that is not empty, as Python's <c>a or b</c>.</summary>
    private static string First(string a, string b) => a.Length > 0 ? a : b;

    private static bool IsConsonant(char c) => c is >= 'א' and <= 'ת';

    private static string Consonants(string text) => string.Concat(text.Where(IsConsonant));

    private static string Consonants(IEnumerable<Row> morphs) => string.Concat(morphs.Select(m => Consonants(m["text"])));

    /// <summary>The pointed form without cantillation, maqaf kept off: the dictionaries' spelling of a word.</summary>
    internal static string Plain(string surface) => Cantillation().Replace(surface, "").Replace("־", "").Trim();

    [GeneratedRegex("[֑-ֽ֯׀׃-׆]")]
    private static partial Regex Cantillation();

    /// <summary>MACULA's groups placed on BHSA's words of one verse by consonants; null for a word left without.</summary>
    internal static List<Row>?[] Join(IReadOnlyList<TextWord> words, IReadOnlyList<List<Row>> groups)
    {
        var placed = new List<Row>?[words.Count];
        var g = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var want = Consonants(words[i].Surface);
            if (want.Length == 0)
            {
                if (g < groups.Count && Consonants(groups[g]).Length == 0)
                {
                    placed[i] = groups[g++];
                }

                continue;
            }

            while (g < groups.Count && Consonants(groups[g]).Length == 0)
            {
                g++;
            }

            var got = new StringBuilder();
            var taken = new List<Row>();
            while (g < groups.Count && got.Length < want.Length)
            {
                got.Append(Consonants(groups[g]));
                taken.AddRange(groups[g]);
                g++;
            }

            if (got.ToString() != want)
            {
                return placed;
            }

            placed[i] = taken;
        }

        return placed;
    }

    private static readonly Dictionary<char, string> PartsOfSpeech = new()
    {
        ['N'] = "noun", ['V'] = "verb", ['A'] = "adjective", ['P'] = "pronoun", ['R'] = "preposition", ['C'] = "conjunction",
        ['D'] = "adverb", ['T'] = "particle", ['S'] = "suffix",
    };

    private static readonly Dictionary<string, string> Persons = new() { ["first"] = "1", ["second"] = "2", ["third"] = "3" };

    private static readonly Dictionary<string, string> Genders = new() { ["masculine"] = "m", ["feminine"] = "f", ["common"] = "c", ["both"] = "c" };

    private static readonly Dictionary<string, string> Numbers = new() { ["singular"] = "sg", ["plural"] = "pl", ["dual"] = "du" };

    private static string Agreement(Row row) =>
        Persons.GetValueOrDefault(row["person"], "") + Genders.GetValueOrDefault(row["gender"], "") + Numbers.GetValueOrDefault(row["number"], "");

    /// <summary>MACULA's description of one BHSA word in words: <c>noun common mpl construct + suffix 3msg "his"</c>.</summary>
    internal static string HebrewGrammar(IReadOnlyList<Row> morphs)
    {
        var main = morphs[0];
        var bits = new List<string>
        {
            First(main["pos"], main["morph"].Length > 0 ? PartsOfSpeech.GetValueOrDefault(main["morph"][0], "") : ""),
        };
        if (main["type"].Length > 0 && main["pos"] is "verb" or "particle" or "noun" or "pronoun")
        {
            bits.Add(main["type"]);
        }

        bits.Add(main["stem"]);
        bits.Add(Agreement(main));
        if (main["state"] == "construct")
        {
            bits.Add("construct");
        }

        foreach (var suffix in morphs.Skip(1))
        {
            var said = First(suffix["english"], suffix["gloss"]);
            bits.Add("+ " + Suffix(suffix["morph"]) + (said.Length > 0 ? $" \"{said}\"" : ""));
        }

        return string.Join(' ', bits.Where(b => b.Length > 0));
    }

    /// <summary><c>Sp3ms</c> as <c>suffix 3msg</c>; <c>suffix</c> where the code says no more.</summary>
    private static string Suffix(string code)
    {
        var match = SuffixCode().Match(code);
        if (!match.Success)
        {
            return "suffix";
        }

        var gender = match.Groups[2].Value == "b" ? "c" : match.Groups[2].Value;
        var number = match.Groups[3].Value switch { "s" => "sg", "p" => "pl", _ => "du" };
        return $"suffix {match.Groups[1].Value}{gender}{number}";
    }

    [GeneratedRegex("^S[pdh]?([123])([mfcb])([spd])")]
    private static partial Regex SuffixCode();

    /// <summary>MACULA Greek's description of one Nestle word in words: <c>verb aorist active indicative 3sg</c>.</summary>
    internal static string GreekGrammar(Row row)
    {
        var bits = new List<string> { row["class"] };
        if (row["type"].Length > 0 && row["class"] is "noun" or "pron" or "det" or "adv" or "conj" or "ptcl")
        {
            bits.Add(row["type"]);
        }

        bits.AddRange([row["tense"], row["voice"], row["mood"], row["case"], Agreement(row), row["degree"]]);
        return string.Join(' ', bits.Where(b => b.Length > 0));
    }
}
