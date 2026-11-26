using System.Globalization;
using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// The word links a language model read in a pair's verses, calibrated against hand-read gold (PLN-2065), as
/// <c>model-links/&lt;FROM&gt;-&lt;TO&gt;.tsv</c> holds them: one row per linked pair of words, the FROM text's word, the TO
/// text's word, a calibrated probability and the run that read it. The file is written by
/// <c>scripts/haiku-map/calibrate.py</c>, never by the build, and the store is its only copy; this source turns each row into a
/// <c>renders</c> claim of the pair's <c>model-reading</c> file, as sure as the file says.
///
/// <para>
/// A translation word the model linked to two original words is two rows, so two links, which stand side by side in the merge
/// as one method's links of equal rank do. A row naming a word either text does not have (the file was written from other
/// words), a row without a probability between 0 and 1, and a row whose source does not name the model first are left out
/// and counted in the log.
/// </para>
/// </summary>
internal sealed class ModelReadingSource : IPairSource
{
    public const string Folder = "model-links";

    /// <summary>
    /// How every source of the file begins: the model's maker. A row of the pair's file is this source's by it, so a later run
    /// replaces the rows of an earlier one instead of carrying them.
    /// </summary>
    public const string Model = "Claude ";

    private const string Renders = "renders";

    private const int Examples = 5;

    public string Method => MappingMethods.ModelReading;

    public string Name => "model-reading";

    public static string Product(string pair) => $"{Folder}/{pair}";

    /// <summary>Speaks about no pair without the store, which says which pairs a model read.</summary>
    public bool States(string pair) => false;

    /// <summary>
    /// A pair whose links file the store holds; and a pair whose file this source wrote before, so a links file taken away
    /// leaves the pair with no model links rather than the old ones.
    /// </summary>
    public bool States(ProductStore store, string pair) =>
        store.Exists(Product(pair)) || store.Exists(MappingProducts.Of(pair, MappingMethods.ModelReading));

    public bool Makes(string source) => source.StartsWith(Model, StringComparison.Ordinal);

    public IEnumerable<string> Inputs(ProductStore store, string pair) =>
        store.Find(Product(pair)) is { } file ? [file] : [];

    /// <summary>Every pair a links file names, whether or not its folder exists yet.</summary>
    public IEnumerable<string> Founds(ProductTexts texts)
    {
        var folder = Path.Combine(texts.Store.ResourcesPath, ProductStore.EssenthosFolder, Folder);
        return Directory.Exists(folder)
            ? Directory.GetFiles(folder)
                .Select(Path.GetFileNameWithoutExtension).OfType<string>()
                .Where(name => !name.StartsWith('.') && name.Count(c => c == '-') == 1 && texts.Store.Exists(Product(name)))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
            : [];
    }

    public IEnumerable<MappingRow> Rows(ProductTexts texts, string pair, Action<string> log)
    {
        var product = Product(pair);
        if (!texts.Store.Exists(product))
        {
            log($"no {product} in the store: the pair has no model links");
            return [];
        }

        var (from, to) = MappingProducts.Split(pair);
        var fromWords = texts[from].Words.Select(word => word.Key.Own).ToHashSet(StringComparer.Ordinal);
        var toWords = texts[to].Words.Select(word => word.Key.Own).ToHashSet(StringComparer.Ordinal);

        var rows = new Dictionary<string, MappingRow>(StringComparer.Ordinal);
        var read = 0;
        var twice = 0;
        var stale = new List<string>();
        var unsure = new List<string>();
        var unnamed = new List<string>();
        using (var reader = texts.Store.Open(product, LinkRow.Schema))
        {
            foreach (var link in reader.Rows())
            {
                read++;
                var shown = $"{link.From} {link.To}";
                if (!WordKey.TryParseOwn(link.From, from, out var fromKey) || !fromWords.Contains(fromKey.Own)
                    || !WordKey.TryParseOwn(link.To, to, out var toKey) || !toWords.Contains(toKey.Own))
                {
                    stale.Add(shown);
                    continue;
                }

                if (!double.TryParse(link.Confidence, NumberStyles.Float, CultureInfo.InvariantCulture, out var confidence)
                    || !(confidence is >= 0 and <= 1))
                {
                    unsure.Add($"{shown} {link.Confidence ?? "(none)"}");
                    continue;
                }

                if (link.Source is not { } source || !Makes(source))
                {
                    unnamed.Add($"{shown} '{link.Source}'");
                    continue;
                }

                var row = new MappingRow(fromKey.Own, toKey.Own, Renders, Method, confidence, source, null, null, null);
                if (rows.TryGetValue(row.Shape, out var before))
                {
                    twice++;
                    if (before.Confidence >= confidence)
                    {
                        continue;
                    }
                }

                rows[row.Shape] = row;
            }
        }

        static string Some(List<string> rows) => string.Join("; ", rows.Take(Examples)) + (rows.Count > Examples ? "; ..." : string.Empty);

        log($"{read} rows read, {rows.Count} links");
        if (stale.Count > 0)
        {
            log($"{stale.Count} rows name a word {from} or {to} does not have, left out ({Some(stale)}): the file was written from "
                + "other words; read the verses with the model again");
        }

        if (unsure.Count > 0)
        {
            log($"{unsure.Count} rows without a probability between 0 and 1, left out ({Some(unsure)})");
        }

        if (unnamed.Count > 0)
        {
            log($"{unnamed.Count} rows whose source does not begin with '{Model}', left out ({Some(unnamed)})");
        }

        if (twice > 0)
        {
            log($"{twice} rows repeat a pair of words; the surer of each stands");
        }

        return rows.Values;
    }

    /// <summary>A row of a links file as written; every field is checked before it becomes a claim.</summary>
    internal sealed record LinkRow(string From, string To, string? Confidence, string? Source)
    {
        public static readonly ProductSchema<LinkRow> Schema = new ProductSchema<LinkRow>()
            .Text("from", r => r.From)
            .Text("to", r => r.To)
            .OptionalText("confidence", r => r.Confidence)
            .OptionalText("source", r => r.Source)
            .Reads(row => new LinkRow(row.TextOrNull(0) ?? string.Empty, row.TextOrNull(1) ?? string.Empty,
                NullIfEmpty(row.TextOrNull(2)), NullIfEmpty(row.TextOrNull(3))));

        private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
