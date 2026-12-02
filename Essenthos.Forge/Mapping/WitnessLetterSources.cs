using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Loading.Links;
using Essenthos.Core.Products;
using Essenthos.Core.Utils;

namespace Essenthos.Core.Mapping;

/// <summary>
/// Two Greek editions laid against each other by the letters each prints within each address of the canonical frame
/// (<see cref="SeptuagintLinks"/> has the reasons): Swete against Brenton, Ottley, Alexandrinus and Swete's Old Greek against Swete,
/// the Old Greek against Brenton, and the SBL Greek New Testament against Nestle and Scrivener. Read from both texts' words
/// and frames; an address either edition fills with two verses is taken whole, the verses in order.
/// </summary>
internal sealed class GreekLetterSource : IPairSource
{
    public string Method => MappingMethods.Lexical;

    public string Name => "greek-letters";

    private static readonly string[] Pairs =
    [
        "SWETE-GRCBRENT", "OTTLEY-SWETE", "ALEX-SWETE", "SWETEOG-SWETE", "SWETEOG-GRCBRENT", "SBLGNT-NESTLE1904", "SBLGNT-TR1894",
    ];

    public bool States(string pair) => Pairs.Contains(pair);

    /// <summary>Its pairs whose two texts the store holds, a pair with no method file yet among them (Alexandrinus against Swete).</summary>
    public IEnumerable<string> Founds(ProductTexts texts) =>
        Pairs.Where(pair => MappingProducts.Split(pair) is var (from, to) && texts.Holds(from) && texts.Holds(to));

    public bool Makes(string source) => source == SeptuagintLinks.Source;

    public IEnumerable<string> Inputs(ProductStore store, string pair) => [];

    public IEnumerable<MappingRow> Rows(ProductTexts texts, string pair, Action<string> log)
    {
        var (fromText, toText) = MappingProducts.Split(pair);
        var from = texts[fromText];
        var to = texts[toText];
        var drafts = new List<SeptuagintLinks.GreekDraft>(600_000);
        int addresses = 0, unpaired = 0;
        foreach (var (address, left) in from.ByAddress.OrderBy(entry => entry.Key))
        {
            if (!to.ByAddress.TryGetValue(address, out var right))
            {
                unpaired++;
                continue;
            }

            addresses++;
            SeptuagintLinks.Pair(Words(from, left), Words(to, right), drafts);
        }

        unpaired += to.ByAddress.Keys.Count(address => !from.ByAddress.ContainsKey(address));
        log($"{addresses} shared addresses, {unpaired} only one fills, {drafts.Count} links");
        return drafts.Select(draft => Row(from, to, draft.Relation, draft.From, draft.To, draft.Confidence, SeptuagintLinks.Source));
    }

    private static List<SeptuagintLinks.GreekWord> Words(ProductText text, List<int> ids) =>
    [
        .. ids.Select(id => new SeptuagintLinks.GreekWord(id,
            new WitnessForm(GreekLetters.Bare(text.Words[id].Surface), GreekLetters.Bare(text.Words[id].Lemma ?? string.Empty)))),
    ];

    internal static MappingRow Row(ProductText from, ProductText to, LinkRelation relation, List<long> fromIds, List<long> toIds,
        double confidence, string source) =>
        new(MappingText.Keys(fromIds.Select(from.Key)), MappingText.Keys(toIds.Select(to.Key)),
            relation.ToString().ToLowerInvariant(), MappingMethods.Lexical, confidence, source, null, null, null);
}

/// <summary>
/// The Samaritan Pentateuch against BHSA by the consonants both write, verse by verse on the numbering both follow, and the
/// runs of verses the Samaritan writes elsewhere placed where it writes them (<see cref="SamaritanLinks"/> has the
/// reasons). Read from both texts' words.
/// </summary>
internal sealed class HebrewLetterSource : IPairSource
{
    public string Method => MappingMethods.Lexical;

    public string Name => "hebrew-letters";

    public bool States(string pair) => pair == "SP-BHSA";

    public bool Makes(string source) => source == SamaritanLinks.Source;

    public IEnumerable<string> Inputs(ProductStore store, string pair) => [];

    public IEnumerable<MappingRow> Rows(ProductTexts texts, string pair, Action<string> log)
    {
        var (fromText, toText) = MappingProducts.Split(pair);
        var from = texts[fromText];
        var to = texts[toText];
        var here = Verses(from);
        var there = Verses(to);
        var drafts = new List<SamaritanLinks.HebrewDraft>(130_000);
        var expandedAt = new Dictionary<(int Book, int Chapter, int Verse), List<SamaritanLinks.HebrewDraft>>();
        var verses = 0;
        foreach (var (address, left) in here.OrderBy(entry => entry.Key))
        {
            if (!there.TryGetValue(address, out var right))
            {
                continue;
            }

            verses++;
            var before = drafts.Count;
            SamaritanLinks.Pair(left, right, drafts);
            var added = drafts.Skip(before).Where(draft => draft.Relation == LinkRelation.Expands).ToList();
            if (added.Count > 0)
            {
                expandedAt[address] = added;
            }
        }

        var (placed, moved, _) = SamaritanLinks.Relocate(here, there, expandedAt, drafts);
        log($"{verses} verses, {drafts.Count} links; {placed} verses placed where the Samaritan writes them, {moved} words transposed");
        return drafts.Select(draft => GreekLetterSource.Row(from, to, draft.Relation, draft.From, draft.To, draft.Confidence, SamaritanLinks.Source));
    }

    /// <summary>A text's words by the address its own numbering gives each verse, in order.</summary>
    private static Dictionary<(int Book, int Chapter, int Verse), List<SamaritanLinks.HebrewWord>> Verses(ProductText text)
    {
        var verses = new Dictionary<(int, int, int), List<SamaritanLinks.HebrewWord>>(text.Verses.Count);
        foreach (var verse in text.Verses)
        {
            var address = (verse.Book, verse.Chapter, verse.Verse);
            if (!verses.TryGetValue(address, out var words))
            {
                verses[address] = words = [];
            }

            words.AddRange(text.InVerse(verse).Select(id => new SamaritanLinks.HebrewWord(id,
                new WitnessForm(HebrewLetters.Of(text.Words[id].Surface), HebrewLetters.Of(text.Words[id].Lemma ?? string.Empty)))));
        }

        return verses;
    }
}
