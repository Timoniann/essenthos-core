using System.Text;
using Essenthos.Core.Mapping;
using Essenthos.Core.Utils;

namespace Essenthos.Core.Loading.Links;

/// <summary>
/// The first hop of a composition to a middle text written in the source's own language: Kulish's Ukrainian to Ohienko's.
///
/// <para>
/// Two translations of one verse into one language share most of their content words, and where they share a form the
/// correspondence needs no model: <em>Каїна</em> is <em>Каїна</em>. So the hop is drawn from the forms first, verse by verse:
/// the same word, the same word in another spelling, the same stem, the same beginning; each source word takes at most one
/// middle word. A form that occurs once in each verse and matches surely is an anchor, and every other match is weighed by
/// whether it keeps the order of the anchors. A conjunction, preposition, pronoun or particle repeats too often for its form to
/// say which occurrence is meant (four «і» in a verse), so it is taken only beside a content word matched to the word beside
/// its partner, or where it occurs once on each side.
/// </para>
///
/// <para>
/// What the forms leave unmatched, the statistical model of the pair answers as for any middle text (Kulish's <em>рече</em>
/// against Ohienko's <em>сказав</em>), and a pair both name is surer than either. Kulish spells as in 1871: ї after a consonant
/// where the modern text writes і, є at the start of a word for е, a soft sign before a soft consonant (<em>сьвіт</em>), the
/// reflexive <em>ся</em> and the future's <em>му</em> written apart (<em>носити му</em>); <see cref="Fold"/> writes both texts
/// one way, and a word written apart follows the word before it.
/// </para>
/// </summary>
internal static class KinHop
{
    /// <summary>How a pair of forms was matched, surest first.</summary>
    internal enum Match
    {
        None,
        Same,
        Folded,
        Stem,
        Prefix,
        Alike,
        Class,
    }

    /// <summary>Whether a middle text is drawn by forms: one written in the source's language.</summary>
    public static bool Kin(string fromLanguage, string viaLanguage) =>
        string.Equals(fromLanguage, viaLanguage, StringComparison.Ordinal);

    /// <summary>
    /// The hop from the source to a middle text of its language: the model's proposals (<paramref name="modelled"/>) and the
    /// forms' matches joined word by word (<see cref="Join"/>). The forms are matched over the verses the aligner reads the two
    /// texts at, so both readings meet at the same addresses.
    /// </summary>
    public static IReadOnlyList<(long From, long To, double Confidence)> Proposals(
        AlignerFiles aligner, string fromSlug, string viaSlug, IReadOnlyList<(long From, long To, double Confidence)> modelled) =>
        Join(modelled, Forms(aligner, fromSlug, viaSlug));

    /// <summary>The forms' matches of every verse the two texts share, the surest where a verse is read at two addresses.</summary>
    internal static List<(long From, long To, double Confidence)> Forms(AlignerFiles aligner, string fromSlug, string viaSlug)
    {
        var (from, via) = (aligner.Texts[fromSlug], aligner.Texts[viaSlug]);
        var (addresses, source, target) = aligner.Words(fromSlug, viaSlug, AlignmentPipeline.Written, AlignmentPipeline.Written);
        var best = new Dictionary<(long, long), double>();
        foreach (var address in addresses)
        {
            var (sourceWords, targetWords) = (source[address], target[address]);
            var matched = Align(
                [.. sourceWords.Select(word => from.Words[(int)word.Id].Surface)],
                [.. targetWords.Select(word => via.Words[(int)word.Id].Surface)]);
            foreach (var (i, j, score, _) in matched)
            {
                var key = (sourceWords[i].Id, targetWords[j].Id);
                if (!best.TryGetValue(key, out var standing) || score > standing)
                {
                    best[key] = score;
                }
            }
        }

        return [.. best.Select(entry => (entry.Key.Item1, entry.Key.Item2, entry.Value))];
    }

    /// <summary>
    /// The model's proposals and the forms' matches as one hop. A pair both name is surer than either (their confidences
    /// joined as independent evidence); a word only the forms match keeps their score; where the two name different middle
    /// words the model's stands, since on Kulish against Ohienko it was right 15 times of 20 such words and the forms 7.
    /// </summary>
    internal static List<(long From, long To, double Confidence)> Join(
        IReadOnlyList<(long From, long To, double Confidence)> modelled, IReadOnlyList<(long From, long To, double Confidence)> forms)
    {
        var byForms = forms.GroupBy(f => f.From).ToDictionary(g => g.Key, g => g.ToDictionary(f => f.To, f => f.Confidence));
        var modelledWords = new HashSet<long>();
        var joined = new List<(long, long, double)>(modelled.Count + forms.Count);
        foreach (var (from, to, confidence) in modelled)
        {
            modelledWords.Add(from);
            joined.Add(byForms.TryGetValue(from, out var matched) && matched.TryGetValue(to, out var score)
                ? (from, to, 1 - ((1 - confidence) * (1 - score)))
                : (from, to, confidence));
        }

        joined.AddRange(forms.Where(f => !modelledWords.Contains(f.From)));
        return joined;
    }

    /// <summary>
    /// The form both spellings meet in: lower case, no apostrophe or soft sign, ї as і, є as е, ё as о, letters and digits
    /// only.
    /// </summary>
    internal static string Fold(string surface)
    {
        var folded = new StringBuilder(surface.Length);
        foreach (var letter in UnicodeNormalization.Composed(surface.ToLowerInvariant()))
        {
            switch (letter)
            {
                case 'ї':
                    folded.Append('і');
                    break;
                case 'є':
                    folded.Append('е');
                    break;
                case 'ё':
                    folded.Append('о');
                    break;
                case 'ы':
                    folded.Append('и');
                    break;
                case 'ь' or 'ъ':
                    break;
                default:
                    if (char.IsLetterOrDigit(letter))
                    {
                        folded.Append(letter);
                    }

                    break;
            }
        }

        return folded.ToString();
    }

    /// <summary>Words written apart in the older spelling that belong to the word before them.</summary>
    private static readonly HashSet<string> Detached = new(StringComparer.Ordinal) { "ся", "сь", "му", "меш", "ме", "мемо", "мете", "муть" };

    /// <summary>
    /// Function words matched with one another only by their class, each with its own: «і» with «та», «у» with «в», «з» with
    /// «від», «а» with «але».
    /// </summary>
    private static readonly Dictionary<string, string> Classes = new(StringComparer.Ordinal)
    {
        ["і"] = "and", ["й"] = "and", ["та"] = "and", ["и"] = "and",
        ["а"] = "but", ["але"] = "but", ["но"] = "but", ["же"] = "particle", ["ж"] = "particle",
        ["у"] = "in", ["в"] = "in", ["во"] = "in", ["ув"] = "in",
        ["з"] = "from", ["із"] = "from", ["зі"] = "from", ["од"] = "from", ["від"] = "from",
        ["до"] = "to", ["к"] = "to",
        ["що"] = "that", ["щоб"] = "so", ["щоби"] = "so", ["аби"] = "so",
        ["бо"] = "for",
        ["не"] = "not", ["ні"] = "not", ["ані"] = "not",
    };

    /// <summary>Words that repeat too often in a verse for their form to say which occurrence is meant (folded).</summary>
    private static readonly HashSet<string> Function = new(Classes.Keys.Concat(
    [
        "він", "вона", "воно", "вони", "його", "іі", "іх", "ім", "йому", "ій", "ним", "ними", "ного", "неі", "них", "него", "нему",
        "я", "ти", "ми", "ви", "мене", "тебе", "нас", "вас", "мені", "тобі", "нам", "вам", "мною", "тобою", "собі", "себе", "собою",
        "мій", "моя", "мое", "мої", "мои", "твій", "твоя", "свій", "своя", "свою", "свого", "своіх", "своі", "наш", "ваш",
        "то", "те", "так", "як", "коли", "тут", "там", "се", "це", "той", "ту", "тих", "тим", "тому", "аж", "ось", "от",
        "на", "по", "під", "над", "при", "за", "про", "перед", "між", "через", "без", "для", "ради", "о", "об",
        "хто", "який", "котрий", "котрі", "яка", "які", "чи", "хоч", "ще", "вже", "уже", "все", "усе", "всі", "усі",
        "був", "була", "було", "були", "буде", "будуть", "буду", "е", "есть",
    ]), StringComparer.Ordinal);

    internal static bool IsFunction(string folded) => folded.Length <= 2 || Function.Contains(folded);

    /// <summary>A word as the hop compares it: as written, folded, its stem, and whether it is a function word.</summary>
    private sealed record Form(string Written, string Folded, string Stem, bool Function)
    {
        public static Form Of(string written)
        {
            var folded = Fold(written);
            return new Form(written, folded, SlavicStemmer.Stem(folded), IsFunction(folded));
        }
    }

    /// <summary>How alike two content words are, and how they were matched; a function word is never matched here.</summary>
    internal static (double Score, Match How) Alike(string a, string b) => Alike(Form.Of(a), Form.Of(b));

    private static (double Score, Match How) Alike(Form a, Form b)
    {
        var (fa, fb) = (a.Folded, b.Folded);
        if (fa.Length == 0 || fb.Length == 0 || a.Function || b.Function)
        {
            return (0, Match.None);
        }

        if (fa == fb)
        {
            return string.Equals(a.Written, b.Written, StringComparison.OrdinalIgnoreCase) ? (1.0, Match.Same) : (0.97, Match.Folded);
        }

        var (sa, sb) = (a.Stem, b.Stem);
        if (sa.Length >= 3 && sa == sb)
        {
            return (0.9, Match.Stem);
        }

        var prefix = 0;
        while (prefix < fa.Length && prefix < fb.Length && fa[prefix] == fb[prefix])
        {
            prefix++;
        }

        var (shorter, longer) = (Math.Min(fa.Length, fb.Length), Math.Max(fa.Length, fb.Length));
        if (prefix >= 4 && prefix >= 0.6 * shorter)
        {
            return (0.75 + (0.1 * prefix / longer), Match.Prefix);
        }

        if (shorter >= 5)
        {
            var (ratio, block) = Similarity(fa, fb);
            if (ratio >= 0.8 && block >= 4)
            {
                return (0.5 + (0.3 * (ratio - 0.8) / 0.2), Match.Alike);
            }
        }

        return (0, Match.None);
    }

    /// <summary>
    /// The share of letters two forms have in common in order (twice the common subsequence over both lengths) and the
    /// longest run of them: <em>вродила</em> and <em>породила</em> share <em>родила</em>.
    /// </summary>
    internal static (double Ratio, int Block) Similarity(string a, string b)
    {
        var lcs = new int[a.Length + 1, b.Length + 1];
        var run = new int[a.Length + 1, b.Length + 1];
        var block = 0;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                if (a[i - 1] == b[j - 1])
                {
                    lcs[i, j] = lcs[i - 1, j - 1] + 1;
                    run[i, j] = run[i - 1, j - 1] + 1;
                    block = Math.Max(block, run[i, j]);
                }
                else
                {
                    lcs[i, j] = Math.Max(lcs[i - 1, j], lcs[i, j - 1]);
                }
            }
        }

        return (2.0 * lcs[a.Length, b.Length] / (a.Length + b.Length), block);
    }

    /// <summary>
    /// One verse's source words against the middle text's: for each source word matched, the middle word, the score and how
    /// it was matched. A word written apart (<see cref="Detached"/>) takes the match of the word before it.
    /// </summary>
    internal static List<(int Source, int Target, double Score, Match How)> Align(IReadOnlyList<string> source, IReadOnlyList<string> target)
    {
        var result = new List<(int, int, double, Match)>();
        if (source.Count == 0 || target.Count == 0)
        {
            return result;
        }

        var glued = new List<string>(source.Count);
        var owner = new int[source.Count];
        for (var i = 0; i < source.Count; i++)
        {
            if (glued.Count > 0 && Detached.Contains(Fold(source[i])))
            {
                glued[^1] += source[i];
            }
            else
            {
                glued.Add(source[i]);
            }

            owner[i] = glued.Count - 1;
        }

        var (n, m) = (glued.Count, target.Count);
        var sourceForms = glued.Select(Form.Of).ToArray();
        var targetForms = target.Select(Form.Of).ToArray();
        var sourceFolded = sourceForms.Select(f => f.Folded).ToArray();
        var targetFolded = targetForms.Select(f => f.Folded).ToArray();
        var sourceFunction = sourceForms.Select(f => f.Function).ToArray();
        var targetFunction = targetForms.Select(f => f.Function).ToArray();
        var sourceCount = sourceFolded.GroupBy(f => f).ToDictionary(g => g.Key, g => g.Count());
        var targetCount = targetFolded.GroupBy(f => f).ToDictionary(g => g.Key, g => g.Count());
        double Distance(int i, int j) => Math.Abs(((i + 0.5) / n) - ((j + 0.5) / m));

        var chosen = new Dictionary<int, (int Target, double Score, Match How)>();
        var taken = new HashSet<int>();
        void Take(int i, int j, double score, Match how)
        {
            chosen[i] = (j, score, how);
            taken.Add(j);
        }

        var candidates = new List<(double Score, double Distance, int I, int J, Match How)>();
        for (var i = 0; i < n; i++)
        {
            if (sourceFunction[i])
            {
                continue;
            }

            for (var j = 0; j < m; j++)
            {
                if (targetFunction[j])
                {
                    continue;
                }

                var (score, how) = Alike(sourceForms[i], targetForms[j]);
                if (score > 0)
                {
                    candidates.Add((score, Distance(i, j), i, j, how));
                }
            }
        }

        // Anchors: a sure match of forms that occur once in each verse.
        foreach (var c in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Distance).ThenBy(c => c.I).ThenBy(c => c.J))
        {
            if (c.Score >= 0.9 && c.Distance < 0.5 && sourceCount[sourceFolded[c.I]] == 1 && targetCount[targetFolded[c.J]] == 1
                && !chosen.ContainsKey(c.I) && !taken.Contains(c.J))
            {
                Take(c.I, c.J, c.Score, c.How);
            }
        }

        double Order(int i, int j)
        {
            var (agree, total) = (0, 0);
            foreach (var (a, (b, score, _)) in chosen)
            {
                if (score < 0.9 || sourceFunction[a])
                {
                    continue;
                }

                total++;
                if ((a - i) * (b - j) > 0)
                {
                    agree++;
                }
            }

            return total == 0 ? 0.5 : (double)agree / total;
        }

        var rest = candidates.Where(c => !chosen.ContainsKey(c.I) && !taken.Contains(c.J)).ToList();
        while (rest.Count > 0)
        {
            var best = rest.OrderByDescending(c => (c.Score * (0.5 + (0.5 * Order(c.I, c.J)))) - (0.3 * c.Distance))
                .ThenBy(c => c.I).ThenBy(c => c.J).First();
            Take(best.I, best.J, best.Score * (0.6 + (0.4 * Order(best.I, best.J))), best.How);
            rest.RemoveAll(c => c.I == best.I || c.J == best.J);
        }

        // Function words, beside the content words matched.
        int? ContentNear(bool[] function, int at, int step)
        {
            for (var x = at + step; x >= 0 && x < function.Length && Math.Abs(x - at) <= 3; x += step)
            {
                if (!function[x])
                {
                    return x;
                }
            }

            return null;
        }

        var functions = new List<(double Score, int I, int J, Match How)>();
        for (var i = 0; i < n; i++)
        {
            if (!sourceFunction[i])
            {
                continue;
            }

            for (var j = 0; j < m; j++)
            {
                if (!targetFunction[j] || taken.Contains(j))
                {
                    continue;
                }

                var (fa, fb) = (sourceFolded[i], targetFolded[j]);
                double score;
                Match how;
                if (fa == fb)
                {
                    (score, how) = string.Equals(glued[i], target[j], StringComparison.OrdinalIgnoreCase) ? (1.0, Match.Same) : (0.97, Match.Folded);
                }
                else if (Classes.TryGetValue(fa, out var one) && Classes.TryGetValue(fb, out var other) && one == other)
                {
                    (score, how) = (0.85, Match.Class);
                }
                else
                {
                    continue;
                }

                var context = 0.0;
                foreach (var step in new[] { 1, -1 })
                {
                    if (ContentNear(sourceFunction, i, step) is { } ki && ContentNear(targetFunction, j, step) is { } uj
                        && chosen.TryGetValue(ki, out var match) && match.Target == uj)
                    {
                        context += Math.Abs(ki - i) == Math.Abs(uj - j) ? 1 : 0.6;
                    }
                }

                if (fa == fb && sourceCount[fa] == 1 && targetCount[fb] == 1 && Distance(i, j) < 0.35)
                {
                    context += 0.5;
                }

                if (context > 0)
                {
                    functions.Add((score * Math.Min(1.0, 0.75 + (0.2 * context)), i, j, how));
                }
            }
        }

        foreach (var f in functions.OrderByDescending(f => f.Score).ThenBy(f => f.I).ThenBy(f => f.J))
        {
            if (!chosen.ContainsKey(f.I) && !taken.Contains(f.J))
            {
                Take(f.I, f.J, f.Score, f.How);
            }
        }

        for (var i = 0; i < source.Count; i++)
        {
            if (chosen.TryGetValue(owner[i], out var match))
            {
                result.Add((i, match.Target, match.Score, match.How));
            }
        }

        return result;
    }
}
