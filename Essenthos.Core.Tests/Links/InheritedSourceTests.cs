using Essenthos.Core.Conversion;
using Essenthos.Core.Corpus;
using Essenthos.Core.Loading.Frame;
using Essenthos.Core.Mapping;
using Essenthos.Core.Products;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Links;

/// <summary>
/// One Septuagint taking another edition's links to the Hebrew through the words both print, on hand-made verses: a link travels
/// to identical and variant words, an absence only to an identical word, an omission only where the edition has nothing there the
/// other lacks, a word tied to two of the other's links takes neither; and the merge setting each only on words the pair's own
/// links leave bare.
/// </summary>
public sealed class InheritedSourceTests : IDisposable
{
    private const string Pair = "SWETE-BHSA";
    private const string Catss = "CATSS";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "essenthos-products", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void Links_travel_through_identical_and_variant_words_absences_only_through_identical_ones()
    {
        var rows = new InheritedSource().Rows(new ProductTexts(Store($"link\t\tx\n{Pair}\tGRCBRENT\tabsence\t\tx\n{Pair}\tGRCBRENT\tomission\t")), Pair, _ => { })
            .ToList();

        rows.Select(row => (row.From, row.To, row.Relation, row.Source)).Should().BeEquivalentTo(new[]
        {
            ("1.1:1.1 1.1:1.2", "1.1:1.1 1.1:1.2", "renders", Sources.InheritedLinkCredit),
            ("1.1:1.2", "1.1:1.2", "renders", Sources.InheritedLinkCredit),
            ("1.1:1.3", "1.1:1.3", "renders", Sources.InheritedLinkCredit),
            ("1.1:1.4 1.1:1.5", "1.1:1.4", "renders", Sources.InheritedLinkCredit),
            ("1.1:1.6", "", "expands", Sources.InheritedAbsenceCredit),
            ("", "1.1:1.5", "omits", Sources.InheritedOmissionCredit),
            ("1.1:2.1", "1.1:2.1", "renders", Sources.InheritedLinkCredit),
        }, "the variant ῥήματα does not take Brenton's word's absence, and Hebrew 1:2 is not left out where Swete has a word Brenton lacks");
        rows.Should().AllSatisfy(row =>
        {
            row.Method.Should().Be(MappingMethods.Inherited);
            row.Evidence.Should().StartWith("GRCBRENT ");
        });
        rows.Should().NotContain(row => row.From.StartsWith("1.1:3.", StringComparison.Ordinal),
            "a word linked to Brenton words of two links is ambiguous");
        MappingMethods.Classify("rule-based", Sources.InheritedOmissionCredit).Should().Be(MappingMethods.Inherited);
    }

    [Fact]
    public void A_kind_the_line_does_not_name_is_not_inherited()
    {
        var rows = new InheritedSource().Rows(new ProductTexts(Store("absence\t2")), Pair, _ => { }).ToList();

        rows.Should().BeEmpty("absence holds only in Exodus here, and Genesis has the only identical word with no counterpart");
        new InheritedSource().States(Store("link\t"), "OTTLEY-BHSA").Should().BeFalse();
        new InheritedSource().Founds(new ProductTexts(Store("link\t"))).Should().Equal(Pair);
    }

    [Fact]
    public void The_merge_sets_an_inherited_row_only_on_words_the_pairs_own_links_leave_bare()
    {
        const string Model = "a model reading";
        var output = MappingMerge.Merge(new MappingMerge.Input(
            Pair, "SWETE", "BHSA",
            new Dictionary<string, List<MappingRow>>
            {
                [MappingMethods.ModelReading] =
                [
                    new MappingRow("1.1:1.3", "1.1:1.3", "renders", MappingMethods.ModelReading, 0.9, Model, null, null, null),
                    new MappingRow("1.1:1.7", "1.1:1.4", "renders", MappingMethods.ModelReading, 0.9, Model, null, null, null),
                ],
                [MappingMethods.Inherited] =
                [
                    Inherited("1.1:1.1 1.1:1.2", "1.1:1.1 1.1:1.2", "renders"),
                    Inherited("1.1:1.2", "1.1:1.2", "renders"),
                    Inherited("1.1:1.3", "1.1:1.3", "renders"),
                    Inherited("1.1:1.4 1.1:1.5", "1.1:1.4", "renders"),
                    Inherited("1.1:1.6", string.Empty, "expands"),
                    Inherited("1.1:1.2", string.Empty, "expands"),
                    Inherited(string.Empty, "1.1:1.5", "omits"),
                ],
            },
            [],
            new Dictionary<(string, VerseKey), string>(),
            new Dictionary<string, IReadOnlyDictionary<VerseKey, string>?>(),
            1));

        output.Methods[MappingMethods.Inherited].Select(row => row.Status).Should().Equal(
            null, null, "withdrawn-by model-reading", "withdrawn-by model-reading", null, "withdrawn-by inherited", null);
        output.Final.Where(row => row.Settled && row.Method == MappingMethods.Inherited).Select(row => row.From + "|" + row.To)
            .Should().BeEquivalentTo("1.1:1.1 1.1:1.2|1.1:1.1 1.1:1.2", "1.1:1.2|1.1:1.2", "1.1:1.6|", "|1.1:1.5");
        output.Final.Count(row => row.Method == MappingMethods.ModelReading).Should().Be(2, "an inherited row takes nothing from the pair's own links");
    }

    [Fact]
    public void A_composition_reading_the_final_does_not_see_an_inherited_link()
    {
        var store = Store("absence\t");
        using (var writer = store.Create(MappingProducts.Of(Pair, MappingProducts.Final), ProductKind.Machine, FinalRow.Schema, "test", []))
        {
            writer.WriteAll([
                new FinalRow(1, "1.1:1.3", "1.1:1.3", "renders", null, true, MappingMethods.ModelReading, 0.9, "a model reading"),
                new FinalRow(2, "1.1:1.4", "1.1:1.4", "renders", null, true, MappingMethods.Inherited, InheritedSource.Confidence, Sources.InheritedLinkCredit),
            ]);
        }

        new MappingLinks(new ProductTexts(store)).Links("SWETE", "BHSA").Select(link => link.Id).Should().Equal([1L],
            "an inherited link is the other edition's again, so a composition through both would count it twice");
    }

    private static MappingRow Inherited(string from, string to, string relation) =>
        new(from, to, relation, MappingMethods.Inherited, InheritedSource.Confidence,
            relation == "renders" ? Sources.InheritedLinkCredit : Sources.InheritedAbsenceCredit, "GRCBRENT test", null, null);

    /// <summary>
    /// Genesis 1:1-3 in Brenton's Greek, Swete and BHSA. In 1:1 Swete prints Brenton's words, one a variant (ἐποίησε), and Brenton
    /// links ἐν ἀρχῇ over בְּרֵאשִׁית with ἀρχῇ on רֵאשִׁית inside it, ὁ θεός over אֱלֹהִים, and states καί a plus and אֵת left out. In
    /// 1:2 Swete's ῥήματα is a variant of a Brenton word with no counterpart and Swete has a word Brenton lacks. In 1:3 one Swete
    /// word stands for two Brenton words of two links.
    /// </summary>
    private ProductStore Store(string kinds)
    {
        var store = new ProductStore(_root);
        Text(store, "GRCBRENT", "grc",
            ("1.1:1", ["ἐν", "ἀρχῇ", "ἐποίησεν", "ὁ", "θεός", "καί"]),
            ("1.1:2", ["λόγος", "ῥῆμα"]),
            ("1.1:3", ["ὁ", "λόγος"]));
        Text(store, "SWETE", "grc",
            ("1.1:1", ["ἐν", "ἀρχῇ", "ἐποίησε", "ὁ", "θεός", "καί"]),
            ("1.1:2", ["λόγος", "ῥήματα", "δέ"]),
            ("1.1:3", ["ὁλόγος"]));
        Text(store, "BHSA", "hbo",
            ("1.1:1", ["בְּ", "רֵאשִׁית", "בָּרָא", "אֱלֹהִים", "אֵת"]),
            ("1.1:2", ["דָּבָר", "וְ"]),
            ("1.1:3", ["הַ", "דָּבָר"]));
        Final(store, "SWETE-GRCBRENT",
            ("1.1:1.1", "1.1:1.1", "equals"), ("1.1:1.2", "1.1:1.2", "equals"), ("1.1:1.3", "1.1:1.3", "renders"),
            ("1.1:1.4", "1.1:1.4", "equals"), ("1.1:1.5", "1.1:1.5", "equals"), ("1.1:1.6", "1.1:1.6", "equals"),
            ("1.1:2.1", "1.1:2.1", "equals"), ("1.1:2.2", "1.1:2.2", "renders"), ("1.1:2.3", "", "expands"),
            ("1.1:3.1", "1.1:3.1 1.1:3.2", "renders"));
        Final(store, "GRCBRENT-BHSA",
            ("1.1:1.1 1.1:1.2", "1.1:1.1 1.1:1.2", "renders"), ("1.1:1.2", "1.1:1.2", "renders"), ("1.1:1.3", "1.1:1.3", "renders"),
            ("1.1:1.4 1.1:1.5", "1.1:1.4", "renders"), ("1.1:1.6", "", "expands"), ("", "1.1:1.5", "omits"),
            ("1.1:2.1", "1.1:2.1", "renders"), ("1.1:2.2", "", "expands"), ("", "1.1:2.2", "omits"),
            ("1.1:3.1", "1.1:3.1", "renders"), ("1.1:3.2", "1.1:3.2", "renders"));
        Hand(InheritedSource.PairsProduct, $"pair\tthrough\tkind\tbooks\tnote\n{Pair}\tGRCBRENT\t{kinds}\ttest\n");
        return store;
    }

    private static void Final(ProductStore store, string pair, params (string From, string To, string Relation)[] links)
    {
        using var writer = store.Create(MappingProducts.Of(pair, MappingProducts.Final), ProductKind.Machine, FinalRow.Schema, "test", []);
        writer.WriteAll(links.Select((link, n) => new FinalRow(n + 1, link.From, link.To, link.Relation, null, true, MappingMethods.Stated, null, Catss)));
    }

    private void Hand(string product, string body)
    {
        var path = Path.Combine(_root, ProductStore.EssenthosFolder, product + ".tsv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# producer   by hand\n" + body);
    }

    private static void Text(ProductStore store, string text, string language, params (string Verse, string[] Words)[] verses)
    {
        using (var writer = store.Create(TextWord.ProductOf(text), ProductKind.Machine, TextWord.Schema(text), "test", []))
        {
            writer.WriteAll(verses.SelectMany(verse => verse.Words.Select((word, n) => new TextWord(
                new WordKey(text, VerseKey.Parse(verse.Verse), n + 1), word, " ", null, null, null, null, null, null, false, null, null, null))));
        }

        using (var frame = store.Create(FrameFile.Product(text), ProductKind.Machine, FrameRow.Schema, "test", []))
        {
            frame.WriteAll([]);
        }

        using var declaration = store.Create(TextField.ProductOf(text), ProductKind.Hand, TextField.Schema, "test", []);
        declaration.WriteAll([new TextField("slug", text), new TextField("kind", "critical-edition"), new TextField("language", language)]);
    }
}
