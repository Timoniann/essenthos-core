using Essenthos.Core.Corpus;
using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// The Greek function words of a pair linked to the Hebrew word the linking conventions give them, from their head word's
/// link (<see cref="HeadedWords"/>): the <c>attached</c> rows. Which pairs, which kinds and which books the hand file
/// <c>mapping/attached-pairs</c> says, line by line (<see cref="PairKinds"/>).
///
/// <para>
/// **A row hangs on its head.** Each row names, in its evidence, the correspondence it was read from (<see cref="Head"/>); the
/// merge sets it only where that correspondence stands in the final and none of the row's Greek words is named, so a rule here
/// never takes a word from a link and never outlives the link it was read from (<see cref="MappingMerge"/>).
/// </para>
/// </summary>
internal sealed class AttachedSource : IPairSource
{
    /// <summary>The hand file naming each pair, the kinds it attaches by and their books.</summary>
    public const string PairsProduct = MappingProducts.Folder + "/attached-pairs";

    public static readonly string[] Kinds = [HeadedWords.Article, HeadedWords.Pronoun, HeadedWords.Preposition];

    /// <summary>How sure an attached word is: the bar its kind passed in a blind sample before the hand file switched it on.</summary>
    public const double Confidence = 0.95;

    private const string HeadPrefix = "head ";

    public string Method => MappingMethods.Attached;

    public string Name => "attached";

    public bool States(string pair) => false;

    public bool States(ProductStore store, string pair) =>
        Declared(store).Names(pair) || store.Exists(MappingProducts.Of(pair, MappingMethods.Attached));

    public bool Makes(string source) => source.StartsWith(Sources.AttachedCredit, StringComparison.Ordinal);

    public IEnumerable<string> Inputs(ProductStore store, string pair) =>
        PairLinkFiles.Inputs(store, pair, Method).Concat(new[] { store.Find(PairsProduct) }.OfType<string>());

    public IEnumerable<MappingRow> Rows(ProductTexts texts, string pair, Action<string> log)
    {
        var declared = Declared(texts.Store);
        var (fromText, toText) = MappingProducts.Split(pair);
        var greek = texts[fromText];
        var hebrew = texts[toText];
        if (!declared.Names(pair) || !HeadedWords.Speaks(greek, hebrew))
        {
            return [];
        }

        var proposals = HeadedWords.Find(greek, hebrew, PairLinkFiles.Rows(texts.Store, pair, Method),
            (kind, book) => declared.Covers(pair, kind, book));
        var rows = proposals
            .Select(p => new MappingRow(Key(greek, p.Greek), Key(hebrew, p.Hebrew!.Value), "renders", MappingMethods.Attached, Confidence,
                Credit(p.Kind), Evidence(Key(greek, p.GreekHead), Key(hebrew, p.HebrewHead), p.Reason), null, null))
            .ToList();
        foreach (var kind in Kinds)
        {
            log($"{proposals.Count(p => p.Kind == kind)} {kind} words beside a linked head");
        }

        return rows;
    }

    /// <summary>The evidence of a row read from a head: the head's keys first, then why.</summary>
    public static string Evidence(string greekHead, string hebrewHead, string reason) => $"{HeadPrefix}{greekHead}|{hebrewHead}; {reason}";

    /// <summary>The head a row's evidence names, as the keys of its two sides; null for a row that hangs on none.</summary>
    public static (string From, string To)? Head(string? evidence)
    {
        if (evidence is null || !evidence.StartsWith(HeadPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var end = evidence.IndexOf("; ", StringComparison.Ordinal);
        var shape = end < 0 ? evidence[HeadPrefix.Length..] : evidence[HeadPrefix.Length..end];
        var bar = shape.IndexOf('|');
        return bar < 0 ? null : (shape[..bar], shape[(bar + 1)..]);
    }

    public static string Credit(string kind) => kind switch
    {
        HeadedWords.Article => Sources.AttachedArticleCredit,
        HeadedWords.Pronoun => Sources.AttachedPronounCredit,
        HeadedWords.Preposition => Sources.AttachedPrepositionCredit,
        _ => throw new ArgumentException($"No attached kind '{kind}'.", nameof(kind)),
    };

    public static PairKinds Declared(ProductStore store) => PairKinds.Read(store, PairsProduct, Kinds);

    private static string Key(ProductText text, int id) => text.Words[id].Key.Own.ToString();
}
