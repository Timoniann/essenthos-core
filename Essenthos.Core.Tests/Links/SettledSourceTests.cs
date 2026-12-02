using Essenthos.Core.Conversion;
using Essenthos.Core.Corpus;
using Essenthos.Core.Loading.Frame;
using Essenthos.Core.Mapping;
using Essenthos.Core.Products;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Links;

/// <summary>
/// The words of a pair settled as having no counterpart, from the two texts' words and frames and the hand file naming the
/// pair: a verse the other text does not have, whole; the object marker without a suffix against a Greek text; and the merge
/// setting a settled row only where nothing else of the pair names its words.
/// </summary>
public sealed class SettledSourceTests : IDisposable
{
    private const string Pair = "GRCBRENT-BHSA";
    private const string Machine = "SIL.Machine, aligned as written";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "essenthos-products", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void A_verse_the_other_text_lacks_is_one_absence_on_its_side_and_an_addition_is_held_only_by_its_own_label()
    {
        var rows = new SettledSource().Rows(new ProductTexts(Store("plus-verse,minus-verse")), Pair, _ => { }).ToList();
        var plus = new SettledSource().Rows(new ProductTexts(Store("plus-verse")), Pair, _ => { }).ToList();

        rows.Select(row => (row.From, row.To, row.Relation)).Should().Equal(
            ("17.4:17a.1 17.4:17a.2", "", "expands"),
            ("19.151:1.1", "", "expands"),
            ("", "24.33:14.1 24.33:14.2", "omits"));
        rows.Should().AllSatisfy(row =>
        {
            row.Method.Should().Be(MappingMethods.Settled);
            row.Source.Should().Be(Sources.SettledVerseAbsentCredit);
            row.Confidence.Should().Be(SettledSource.Confidence);
        });
        rows.Should().NotContain(row => row.From.StartsWith("70.", StringComparison.Ordinal), "BHSA holds no book of Tobit to lack a verse of");
        plus.Select(row => row.Relation).Should().Equal(["expands", "expands"], "the Hebrew verses the Greek lacks are a kind of their own");
    }

    [Fact]
    public void The_object_marker_without_a_suffix_has_no_counterpart_in_the_greek_except_in_ecclesiastes()
    {
        var alone = new SettledSource().Rows(new ProductTexts(Store("object-marker")), Pair, _ => { }).ToList();
        var both = new SettledSource().Rows(new ProductTexts(Store("minus-verse,object-marker")), Pair, _ => { })
            .Where(row => row.Source == Sources.SettledObjectMarkerCredit).ToList();

        alone.Select(row => row.To).Should().Equal(["1.1:1.2", "24.33:14.2"], "אֹתוֹ carries its pronoun, Ecclesiastes renders אֵת by σύν and the Greek holds no Exodus");
        alone.Should().AllSatisfy(row => row.Relation.Should().Be("omits"));
        both.Select(row => row.To).Should().Equal(["1.1:1.2"], "a verse settled whole is not settled again word by word");
    }

    [Fact]
    public void An_addition_listed_by_hand_is_one_absence_and_a_verse_the_other_text_has_is_refused()
    {
        var listed = new SettledSource().Rows(
            new ProductTexts(Store("addition", $"{Pair}\tGRCBRENT\t17.4:17a\tAddition C of Esther\n")), Pair, _ => { }).ToList();
        var wrong = () => new SettledSource().Rows(
            new ProductTexts(Store("addition", $"{Pair}\tGRCBRENT\t17.4:17\tnot an addition\n")), Pair, _ => { }).ToList();

        listed.Should().ContainSingle();
        listed[0].From.Should().Be("17.4:17a.1 17.4:17a.2");
        listed[0].Relation.Should().Be("expands");
        listed[0].Source.Should().Be(Sources.SettledAdditionCredit);
        listed[0].Evidence.Should().Contain("Addition C of Esther");
        wrong.Should().Throw<InvalidDataException>().WithMessage("*17.4:17 is not a verse of GRCBRENT that the other text lacks*");
    }

    [Fact]
    public void A_kind_settles_only_in_the_books_its_line_names()
    {
        var rows = new SettledSource().Rows(new ProductTexts(Store("object-marker", objectMarkerBooks: "24")), Pair, _ => { }).ToList();

        rows.Select(row => row.To).Should().Equal(["24.33:14.2"], "Genesis is not among the books the line names");
    }

    [Fact]
    public void A_pair_the_hand_file_does_not_name_is_not_spoken_about()
    {
        var store = Store("minus-verse,object-marker");

        new SettledSource().States(store, Pair).Should().BeTrue();
        new SettledSource().States(store, "SWETE-BHSA").Should().BeFalse();
        new SettledSource().Makes(Sources.SettledObjectMarkerCredit).Should().BeTrue();
        new SettledSource().Makes(Sources.CatssMinusCredit).Should().BeFalse();
        MappingMethods.Classify("rule-based", Sources.SettledVerseAbsentCredit).Should().Be(MappingMethods.Settled);
    }

    [Fact]
    public void An_unknown_kind_is_refused_naming_the_kinds()
    {
        var store = Store("plus-verse,everything");

        var read = () => SettledSource.Declared(store);

        read.Should().Throw<InvalidDataException>().WithMessage("*everything*plus-verse, minus-verse, object-marker, addition, article-indefinite*");
    }

    [Fact]
    public void The_merge_sets_a_settled_absence_only_where_no_link_of_the_pair_names_its_words()
    {
        var output = MappingMerge.Merge(new MappingMerge.Input(
            Pair, "GRCBRENT", "BHSA",
            new Dictionary<string, List<MappingRow>>
            {
                [MappingMethods.Settled] =
                [
                    Settled("1.1:1.1", "", "expands"),
                    Settled("1.1:2.1 1.1:2.2", "", "expands"),
                    Settled("", "1.1:1.2", "omits"),
                    Settled("", "1.1:1.3", "omits"),
                ],
                [MappingMethods.Aligner] =
                [
                    new MappingRow("1.1:2.2", "1.1:2.5", "renders", MappingMethods.Aligner, 0.3, "SIL.Machine ibm4", null, null, null),
                ],
                [MappingMethods.Composed] =
                [
                    new MappingRow("1.1:1.4", "1.1:1.3", "renders", MappingMethods.Composed, 0.9, Machine, null, null, null),
                ],
            },
            [],
            new Dictionary<(string, VerseKey), string>(),
            new Dictionary<string, IReadOnlyDictionary<VerseKey, string>?>(),
            1));

        output.Final.Where(row => row.Method == MappingMethods.Settled).Select(row => row.From + "|" + row.To)
            .Should().BeEquivalentTo("1.1:1.1|", "|1.1:1.2");
        output.Methods[MappingMethods.Settled].Select(row => row.Status).Should().Equal(
            null, "withdrawn-by aligner", null, "withdrawn-by composed");
        output.Final.Should().Contain(row => row.Method == MappingMethods.Aligner,
            "a settled verse never takes a word from even the weakest link: one linked word keeps the whole verse unsettled");
    }

    [Fact]
    public void A_ruling_pinning_the_same_absence_stands_as_the_ruling()
    {
        var output = MappingMerge.Merge(new MappingMerge.Input(
            Pair, "GRCBRENT", "BHSA",
            new Dictionary<string, List<MappingRow>> { [MappingMethods.Settled] = [Settled("1.1:1.1", "", "expands")] },
            [new RulingRow(RulingRow.Accept, "1.1:1.1", string.Empty, "expands", string.Empty, "a plus of the Greek, read by hand")],
            new Dictionary<(string, VerseKey), string>(),
            new Dictionary<string, IReadOnlyDictionary<VerseKey, string>?>(),
            1));

        output.Final.Should().ContainSingle(row => row.Settled).Which.Method.Should().Be(MappingMethods.Ruling);
    }

    private static MappingRow Settled(string from, string to, string relation) =>
        new(from, to, relation, MappingMethods.Settled, SettledSource.Confidence, Sources.SettledVerseAbsentCredit, null, null, null);

    /// <summary>
    /// Brenton's Greek with an addition after Esther 4:17, Psalm 151 and a verse of Tobit; BHSA with Esther 4:17, Psalm 150,
    /// and Jeremiah 33:14 the Greek lacks; the object marker bare, with a suffix, in Ecclesiastes and in Exodus, which the Greek lacks.
    /// </summary>
    private ProductStore Store(string kinds, string? additions = null, string objectMarkerBooks = "")
    {
        var store = new ProductStore(_root);
        Text(store, "GRCBRENT", "grc",
            ("1.1:1", [("ἐν", null, null), ("ἀρχῇ", null, null)]),
            ("17.4:17", [("καὶ", null, null)]),
            ("17.4:17a", [("καὶ", null, null), ("Μαρδοχαῖος", null, null)]),
            ("19.150:1", [("αἰνεῖτε", null, null)]),
            ("19.151:1", [("μικρὸς", null, null)]),
            ("21.1:1", [("ῥήματα", null, null)]),
            ("24.33:13", [("ἐν", null, null)]),
            ("70.1:1", [("βίβλος", null, null)]));
        Text(store, "BHSA", "hbo",
            ("1.1:1", [("בְּ", "H9003", null), ("אֵת", "H853", "{\"pos\": \"prep\"}"), ("אֹתוֹ", "H853", "{\"pos\": \"prep\", \"suffixPerson\": \"p3\"}")]),
            ("2.1:1", [("אֵת", "H853", "{\"pos\": \"prep\"}")]),
            ("17.4:17", [("וַ", "H9000", null)]),
            ("19.150:1", [("הַלְלוּ", "H1984", null)]),
            ("21.1:1", [("אֵת", "H853", "{\"pos\": \"prep\"}")]),
            ("24.33:13", [("בְּ", "H9003", null)]),
            ("24.33:14", [("הִנֵּה", "H2009", null), ("אֵת", "H853", "{\"pos\": \"prep\"}")]));
        var lines = string.Concat(kinds.Split(',').Select(kind => $"{Pair}\t{kind}\t{(kind == "object-marker" ? objectMarkerBooks : string.Empty)}\ttest\n"));
        Hand(SettledSource.PairsProduct, $"pair\tkind\tbooks\tnote\n{lines}");
        if (additions is not null)
        {
            Hand(SettledSource.AdditionsProduct, $"pair\ttext\tverse\treason\n{additions}");
        }

        return store;
    }

    private void Hand(string product, string body)
    {
        var path = Path.Combine(_root, ProductStore.EssenthosFolder, product + ".tsv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# producer   by hand\n" + body);
    }

    private static void Text(ProductStore store, string text, string language,
        params (string Verse, (string Surface, string? Strong, string? Morphology)[] Words)[] verses)
    {
        using (var writer = store.Create(TextWord.ProductOf(text), ProductKind.Machine, TextWord.Schema(text), "test", []))
        {
            writer.WriteAll(verses.SelectMany(verse => verse.Words.Select((word, n) => new TextWord(
                new WordKey(text, VerseKey.Parse(verse.Verse), n + 1), word.Surface, " ", null, word.Strong, null, word.Morphology,
                null, null, false, null, null, null))));
        }

        using (var frame = store.Create(FrameFile.Product(text), ProductKind.Machine, FrameRow.Schema, "test", []))
        {
            frame.WriteAll([]);
        }

        using var declaration = store.Create(TextField.ProductOf(text), ProductKind.Hand, TextField.Schema, "test", []);
        declaration.WriteAll([new TextField("slug", text), new TextField("kind", "critical-edition"), new TextField("language", language)]);
    }
}
