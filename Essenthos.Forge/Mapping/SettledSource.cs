using Essenthos.Core.Corpus;
using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// The words of a pair settled as having no counterpart in the other text, from evidence of this project's own: the
/// <c>expands</c> and <c>omits</c> rows of the pair's <c>settled</c> file. Which pairs it speaks about, and by which kinds of
/// evidence, the hand file <c>mapping/settled-pairs</c> says, line by line.
///
/// <para>
/// **A row only fills silence.** The merge sets a settled row only where no standing link of the pair names any of its
/// words (<see cref="MappingMerge"/>), so a rule here never takes a word from a link and never keeps one from being made:
/// a word it marks that a link renders is the link's. What it writes is therefore every word the evidence covers, not only
/// the bare ones; the merge decides which of them are bare.
/// </para>
///
/// The kinds:
/// <list type="bullet">
/// <item><see cref="PlusVerse"/> and <see cref="MinusVerse"/>: a verse of a book both texts hold that the other text has at
/// none of its frame addresses, a verse of the FROM text (an <c>expands</c>) or of the TO text (an <c>omits</c>). One row for
/// the whole verse, so the merge sets it only where not one word of the verse is linked: a verse the other text tells
/// elsewhere and is linked there keeps those links across the verse boundary and is not settled. The two are switched on
/// apart because they measure apart: against BHSA, Brenton's lettered additions read right, while the Hebrew verses the
/// Greek lacks at their place include material the Greek moved chapters away (1 Kings 5:6 at 3 Kingdoms 2:46i, 14:11 at
/// 12:24m, Jeremiah 23:7-8 after 23:40) and verses it shortened (Jeremiah 2:1), which are not absent. A lettered verse (3 Kingdoms 2:35a, Esther
/// 4:17a) stands at the address of the verse it follows, so it is held only by a verse of the other text with the same label
/// (linking conventions L41); a label beginning with a hyphen is a run of verses printed as one, not an addition.</item>
/// <item><see cref="ObjectMarker"/>: the Hebrew object marker אֵת (H853) without a pronominal suffix, against a Greek text,
/// one row a word (linking conventions L18, L39), outside a verse already settled whole. Ecclesiastes is left out: its Greek
/// renders אֵת by σύν.</item>
/// </list>
/// </summary>
internal sealed class SettledSource : IPairSource
{
    /// <summary>The hand file naming each pair and the kinds of evidence it settles by.</summary>
    public const string PairsProduct = MappingProducts.Folder + "/settled-pairs";

    /// <summary>A verse of the FROM text the TO text does not have.</summary>
    public const string PlusVerse = "plus-verse";

    /// <summary>A verse of the TO text the FROM text does not have.</summary>
    public const string MinusVerse = "minus-verse";

    public const string ObjectMarker = "object-marker";

    /// <summary>
    /// How sure a settled word is: the bar a kind must pass on a pair before the hand file switches it on there, 38 of 40 words
    /// of a blind sample read right (NOT-0228). A kind measured under it is switched off, not kept at a lower confidence.
    /// </summary>
    public const double Confidence = 0.95;

    private static readonly string[] Kinds = [PlusVerse, MinusVerse, ObjectMarker];

    private const string Hebrew = "hbo";
    private const string Greek = "grc";
    private const string ObjectMarkerNumber = "H853";
    private const string SuffixPerson = "\"suffixPerson\"";
    private const int Ecclesiastes = 21;

    public string Method => MappingMethods.Settled;

    public string Name => "settled";

    /// <summary>Speaks about no pair without the store, whose hand file names them.</summary>
    public bool States(string pair) => false;

    /// <summary>A pair the hand file names; and a pair whose file this source wrote before, so a line taken out empties it.</summary>
    public bool States(ProductStore store, string pair) =>
        Declared(store).ContainsKey(pair) || store.Exists(MappingProducts.Of(pair, MappingMethods.Settled));

    public bool Makes(string source) => source.StartsWith(Sources.SettledCredit, StringComparison.Ordinal);

    public IEnumerable<string> Inputs(ProductStore store, string pair) =>
        store.Find(PairsProduct) is { } file ? [file] : [];

    public IEnumerable<MappingRow> Rows(ProductTexts texts, string pair, Action<string> log)
    {
        var kinds = Declared(texts.Store).GetValueOrDefault(pair) ?? new HashSet<string>();
        var (fromText, toText) = MappingProducts.Split(pair);
        var from = texts[fromText];
        var to = texts[toText];
        var rows = new List<MappingRow>();

        var fromAbsent = kinds.Contains(PlusVerse) ? AbsentVerses(from, to) : [];
        var toAbsent = kinds.Contains(MinusVerse) ? AbsentVerses(to, from) : [];
        rows.AddRange(fromAbsent.Select(verse => VerseRow(from, to, verse, true)));
        rows.AddRange(toAbsent.Select(verse => VerseRow(to, from, verse, false)));
        log($"{fromAbsent.Count} verses of {fromText} and {toAbsent.Count} of {toText} the other text does not have");

        if (kinds.Contains(ObjectMarker))
        {
            var before = rows.Count;
            rows.AddRange(ObjectMarkers(from, to, fromAbsent, true));
            rows.AddRange(ObjectMarkers(to, from, toAbsent, false));
            log($"{rows.Count - before} object markers without a suffix");
        }

        return rows;
    }

    /// <summary>The verses of <paramref name="here"/>, in a book both texts hold, that <paramref name="there"/> does not have.</summary>
    public static List<VerseKey> AbsentVerses(ProductText here, ProductText there)
    {
        var books = new HashSet<int>();
        var held = new HashSet<(int, int, int)>();
        foreach (var verse in there.Verses)
        {
            foreach (var address in there.Addresses(verse))
            {
                books.Add(address.Book);
                if (!Lettered(verse))
                {
                    held.Add((address.Book, address.Chapter, address.Verse));
                }
            }
        }

        var own = there.Verses.ToHashSet();
        var absent = new List<VerseKey>();
        foreach (var verse in here.Verses)
        {
            var addresses = here.Addresses(verse);
            if (!books.Contains(addresses[0].Book))
            {
                continue;
            }

            var present = Lettered(verse)
                ? own.Contains(verse)
                : addresses.Any(address => held.Contains((address.Book, address.Chapter, address.Verse)));
            if (!present && here.InVerse(verse).Any())
            {
                absent.Add(verse);
            }
        }

        return absent;
    }

    /// <summary>A verse the edition labels as an addition beside a numbered one; a hyphen begins a run of verses instead.</summary>
    private static bool Lettered(VerseKey verse) =>
        Addition(verse.VerseLabel) || Addition(verse.ChapterLabel);

    private static bool Addition(string label) => label.Length > 0 && label[0] != '-';

    private static MappingRow VerseRow(ProductText here, ProductText there, VerseKey verse, bool fromSide)
    {
        var keys = MappingText.Keys(here.InVerse(verse).Select(id => here.Key(id)));
        var address = here.Addresses(verse)[0];
        var evidence = Lettered(verse)
            ? $"{here.Slug} {verse} is an addition; {there.Slug} has no verse {verse}"
            : $"{there.Slug} has no verse at {address.Book}.{address.Chapter}:{address.Verse}";
        return fromSide
            ? new MappingRow(keys, string.Empty, "expands", MappingMethods.Settled, Confidence, Sources.SettledVerseAbsentCredit, evidence, null, null)
            : new MappingRow(string.Empty, keys, "omits", MappingMethods.Settled, Confidence, Sources.SettledVerseAbsentCredit, evidence, null, null);
    }

    private static IEnumerable<MappingRow> ObjectMarkers(ProductText here, ProductText there, List<VerseKey> absent, bool fromSide)
    {
        if (here.Language != Hebrew || there.Language != Greek)
        {
            yield break;
        }

        var settled = absent.ToHashSet();
        foreach (var verse in here.Verses.Where(verse => verse.Book != Ecclesiastes && !settled.Contains(verse)))
        {
            foreach (var id in here.InVerse(verse))
            {
                var word = here.Words[id];
                if (word.Strong != ObjectMarkerNumber || word.Morphology?.Contains(SuffixPerson, StringComparison.Ordinal) == true)
                {
                    continue;
                }

                var key = word.Key.Own.ToString();
                const string Evidence = "L18, L39: the object marker has no counterpart unless it carries a suffix";
                yield return fromSide
                    ? new MappingRow(key, string.Empty, "expands", MappingMethods.Settled, Confidence, Sources.SettledObjectMarkerCredit, Evidence, null, null)
                    : new MappingRow(string.Empty, key, "omits", MappingMethods.Settled, Confidence, Sources.SettledObjectMarkerCredit, Evidence, null, null);
            }
        }
    }

    /// <summary>The kinds each pair of the hand file settles by; empty where the store has no such file.</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> Declared(ProductStore store)
    {
        if (!store.Exists(PairsProduct))
        {
            return new Dictionary<string, IReadOnlySet<string>>();
        }

        using var reader = store.Open(PairsProduct, SettledPairRow.Schema);
        var declared = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var row in reader.Rows())
        {
            var kinds = row.Kinds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            if (kinds.FirstOrDefault(kind => !Kinds.Contains(kind)) is { } unknown)
            {
                throw new InvalidDataException(
                    $"{PairsProduct}: {row.Pair} names the kind '{unknown}'; the kinds are {string.Join(", ", Kinds)}.");
            }

            _ = MappingProducts.Split(row.Pair);
            if (!declared.TryAdd(row.Pair, kinds))
            {
                throw new InvalidDataException($"{PairsProduct}: {row.Pair} stands on two lines; give it one, with every kind it settles by.");
            }
        }

        return declared;
    }
}

/// <summary>A line of <c>mapping/settled-pairs</c>: a pair, the kinds of evidence it settles by (comma-separated), and why.</summary>
internal sealed record SettledPairRow(string Pair, string Kinds, string Note)
{
    public static readonly ProductSchema<SettledPairRow> Schema = new ProductSchema<SettledPairRow>()
        .Text("pair", r => r.Pair)
        .Text("kinds", r => r.Kinds)
        .Text("note", r => r.Note)
        .Reads(row => new SettledPairRow(row.Text(0), row.Text(1), row.Text(2)));
}
