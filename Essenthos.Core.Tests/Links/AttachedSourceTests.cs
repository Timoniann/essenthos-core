using Essenthos.Core.Conversion;
using Essenthos.Core.Corpus;
using Essenthos.Core.Loading.Frame;
using Essenthos.Core.Mapping;
using Essenthos.Core.Products;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Links;

/// <summary>
/// Greek function words placed by the linking conventions beside their head word's link, on hand-made verses: the article on
/// the Hebrew article, with a noun definite by itself, on לְ before an infinitive or a name, and no counterpart before an
/// indefinite noun; a pronoun on the word carrying its suffix; a preposition on the prefix of its kind; and the merge setting
/// each only where its head stands and its words are bare.
/// </summary>
public sealed class AttachedSourceTests : IDisposable
{
    private const string Pair = "GRCBRENT-BHSA";
    private const string Aligner = "SIL.Machine ibm4";

    private const string Subs = "{\"pos\": \"subs\", \"state\": \"a\"}";
    private const string Name = "{\"pos\": \"nmpr\"}";
    private const string Art = "{\"pos\": \"art\"}";
    private const string Prep = "{\"pos\": \"prep\"}";
    private const string Yours = "{\"pos\": \"subs\", \"suffixPerson\": \"p2\", \"suffixNumber\": \"sg\", \"suffixGender\": \"m\"}";
    private const string Hers = "{\"pos\": \"subs\", \"suffixPerson\": \"p3\", \"suffixNumber\": \"sg\", \"suffixGender\": \"f\"}";
    private const string Infinitive = "{\"pos\": \"verb\", \"tense\": \"infc\"}";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "essenthos-products", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void The_article_goes_on_the_hebrew_article_on_a_definite_noun_and_on_lamed_and_a_pronoun_and_a_preposition_on_their_words()
    {
        var rows = new AttachedSource().Rows(new ProductTexts(Store("19")), Pair, _ => { }).ToList();

        rows.Select(row => (row.From, row.To, row.Source)).Should().BeEquivalentTo(new[]
        {
            ("19.1:1.1", "19.1:1.1", Sources.AttachedArticleCredit),
            ("19.1:2.1", "19.1:2.1", Sources.AttachedArticleCredit),
            ("19.1:2.3", "19.1:2.1", Sources.AttachedPronounCredit),
            ("19.1:3.1", "19.1:3.1", Sources.AttachedArticleCredit),
            ("19.1:4.1", "19.1:4.1", Sources.AttachedArticleCredit),
            ("19.1:5.1", "19.1:5.1", Sources.AttachedPrepositionCredit),
            ("19.1:5.2", "19.1:5.2", Sources.AttachedArticleCredit),
        });
        rows.Should().AllSatisfy(row =>
        {
            row.Method.Should().Be(MappingMethods.Attached);
            row.Relation.Should().Be("renders");
            AttachedSource.Head(row.Evidence).Should().NotBeNull();
        });
        AttachedSource.Head(rows.Single(row => row.From == "19.1:2.3").Evidence).Should().Be(("19.1:2.2", "19.1:2.1"),
            "the pronoun hangs on the link of the noun before it");
        rows.Should().NotContain(row => row.From.StartsWith("19.1:6.", StringComparison.Ordinal),
            "τοῖς is not the article of a genitive after it, and αὐτοῦ does not agree with a feminine suffix");
    }

    [Fact]
    public void An_article_before_an_indefinite_noun_is_settled_as_having_no_counterpart_beside_its_head()
    {
        var rows = new SettledSource().Rows(new ProductTexts(Store("19", settled: "article-indefinite\t19")), Pair, _ => { }).ToList();

        rows.Should().ContainSingle();
        rows[0].From.Should().Be("19.1:7.1");
        rows[0].Relation.Should().Be("expands");
        rows[0].Source.Should().Be(Sources.SettledIndefiniteArticleCredit);
        AttachedSource.Head(rows[0].Evidence).Should().Be(("19.1:7.2", "19.1:7.1"));
    }

    [Fact]
    public void A_kind_holds_only_in_the_books_its_line_names()
    {
        new AttachedSource().Rows(new ProductTexts(Store("20")), Pair, _ => { })
            .Should().ContainSingle("the Psalms are not among the books the lines name").Which.From.Should().Be("20.1:1.1");
        new AttachedSource().States(Store("20"), "SWETE-BHSA").Should().BeFalse();
        MappingMethods.Classify("rule-based", Sources.AttachedPronounCredit).Should().Be(MappingMethods.Attached);
    }

    [Fact]
    public void The_merge_sets_an_attached_word_only_beside_its_standing_head_and_on_bare_words()
    {
        var head = new MappingRow("19.1:1.2", "19.1:1.2", "renders", MappingMethods.Aligner, 0.5, Aligner, null, null, null);
        var output = MappingMerge.Merge(new MappingMerge.Input(
            Pair, "GRCBRENT", "BHSA",
            new Dictionary<string, List<MappingRow>>
            {
                [MappingMethods.Aligner] =
                [
                    head,
                    new MappingRow("19.1:3.1", "19.1:3.9", "renders", MappingMethods.Aligner, 0.5, Aligner, null, null, null),
                    new MappingRow("19.1:4.9", "19.1:4.1", "renders", MappingMethods.Aligner, 0.5, Aligner, null, null, null),
                    new MappingRow("19.1:4.2", "19.1:4.2", "renders", MappingMethods.Aligner, 0.5, Aligner, null, null, null),
                    new MappingRow("19.1:3.2", "19.1:3.2", "renders", MappingMethods.Aligner, 0.5, Aligner, null, null, null),
                ],
                [MappingMethods.Attached] =
                [
                    Attached("19.1:1.1", "19.1:1.1", "19.1:1.2", "19.1:1.2"),
                    Attached("19.1:2.1", "19.1:2.1", "19.1:2.2", "19.1:2.2"),
                    Attached("19.1:3.1", "19.1:3.1", "19.1:3.2", "19.1:3.2"),
                    Attached("19.1:4.1", "19.1:4.1", "19.1:4.2", "19.1:4.2"),
                ],
                [MappingMethods.Settled] =
                [
                    new MappingRow("19.1:5.1", string.Empty, "expands", MappingMethods.Settled, SettledSource.Confidence,
                        Sources.SettledIndefiniteArticleCredit, AttachedSource.Evidence("19.1:5.2", "19.1:5.2", "L37"), null, null),
                ],
            },
            [],
            new Dictionary<(string, VerseKey), string>(),
            new Dictionary<string, IReadOnlyDictionary<VerseKey, string>?>(),
            1));

        output.Methods[MappingMethods.Attached].Select(row => row.Status).Should().Equal(
            null, MappingStatus.Unheaded, "withdrawn-by aligner", "withdrawn-by aligner");
        output.Methods[MappingMethods.Settled].Single().Status.Should().Be(MappingStatus.Unheaded);
        output.Final.Where(row => row.Settled && row.Method == MappingMethods.Attached).Select(row => row.From + "|" + row.To)
            .Should().Equal("19.1:1.1|19.1:1.1");
        output.Final.Where(row => row.Method == MappingMethods.Aligner).Should().HaveCount(5, "an attached word takes nothing from a link");
    }

    private static MappingRow Attached(string from, string to, string greekHead, string hebrewHead) =>
        new(from, to, "renders", MappingMethods.Attached, AttachedSource.Confidence, Sources.AttachedArticleCredit,
            AttachedSource.Evidence(greekHead, hebrewHead, "L37"), null, null);

    /// <summary>
    /// Seven verses of Psalm 1, each a Greek phrase and its Hebrew, with the aligner's link of every head word: ὁ βασιλεύς /
    /// הַ מֶּלֶךְ; ὁ λαός σου / עַמְּךָ; τῷ Δαυίδ / לְ דָוִד; τοῦ φυλάξαι / לִ שְׁמֹר; ἐν τῷ οἴκῳ / בְּ (ה) בַּיִת; τοῖς Περσῶν
    /// αὐτοῦ / פָּרַס עַמָּהּ; ὁ ἄφρων / כְּסִיל.
    /// </summary>
    private ProductStore Store(string books, string? settled = null)
    {
        var store = new ProductStore(_root);
        Text(store, "GRCBRENT", "grc",
            ("19.1:1", [("ὁ", "ὁ", "ο"), ("βασιλεύς", "βασιλεύς", "βασιλευσ")]),
            ("19.1:2", [("ὁ", "ὁ", "ο"), ("λαός", "λαός", "λαοσ"), ("σου", "σύ", "σου")]),
            ("19.1:3", [("τῷ", "ὁ", "τω"), ("Δαυίδ", "Δαυίδ", "δαυιδ")]),
            ("19.1:4", [("τοῦ", "ὁ", "του"), ("φυλάξαι", "φυλάσσω", "φυλαξαι")]),
            ("19.1:5", [("ἐν", "ἐν", "εν"), ("τῷ", "ὁ", "τω"), ("οἴκῳ", "οἶκος", "οικω")]),
            ("19.1:6", [("τοῖς", "ὁ", "τοισ"), ("Περσῶν", "Πέρσης", "περσων"), ("αὐτοῦ", "αὐτός", "αυτου")]),
            ("19.1:7", [("ὁ", "ὁ", "ο"), ("ἄφρων", "ἄφρων", "αφρων")]),
            ("20.1:1", [("ὁ", "ὁ", "ο"), ("βασιλεύς", "βασιλεύς", "βασιλευσ")]));
        Text(store, "BHSA", "hbo",
            ("19.1:1", [("הַ", "H9009", Art), ("מֶּלֶךְ", "H4428", Subs)]),
            ("19.1:2", [("עַמְּךָ", "H5971", Yours)]),
            ("19.1:3", [("לְ", "H9005", Prep), ("דָוִד", "H1732", Name)]),
            ("19.1:4", [("לִ", "H9005", Prep), ("שְׁמֹר", "H8104", Infinitive)]),
            ("19.1:5", [("בְּ", "H9003", Prep), ("", "H9009", Art), ("בַּיִת", "H1004", Subs)]),
            ("19.1:6", [("פָּרַס", "H6539", Name), ("עַמָּהּ", "H5971", Hers)]),
            ("19.1:7", [("כְּסִיל", "H3684", Subs)]),
            ("20.1:1", [("הַ", "H9009", Art), ("מֶּלֶךְ", "H4428", Subs)]));
        using (var aligner = store.Create(MappingProducts.Of(Pair, MappingMethods.Aligner), ProductKind.Machine, MappingRow.Schema, "test", []))
        {
            aligner.WriteAll(new[]
            {
                ("19.1:1.2", "19.1:1.2"), ("19.1:2.2", "19.1:2.1"), ("19.1:3.2", "19.1:3.2"), ("19.1:4.2", "19.1:4.2"),
                ("19.1:5.3", "19.1:5.3"), ("19.1:6.2", "19.1:6.1"), ("19.1:6.2", "19.1:6.2"), ("19.1:7.2", "19.1:7.1"), ("20.1:1.2", "20.1:1.2"),
            }.Select(link => new MappingRow(link.Item1, link.Item2, "renders", MappingMethods.Aligner, 0.5, Aligner, null, null, null)));
        }

        Hand(AttachedSource.PairsProduct, $"pair\tkind\tbooks\tnote\n{Pair}\tarticle\t{books}\ttest\n{Pair}\tpronoun\t{books}\ttest\n{Pair}\tpreposition\t{books}\ttest\n");
        Hand(SettledSource.PairsProduct, $"pair\tkind\tbooks\tnote\n{(settled is null ? string.Empty : $"{Pair}\t{settled}\ttest\n")}");
        return store;
    }

    private void Hand(string product, string body)
    {
        var path = Path.Combine(_root, ProductStore.EssenthosFolder, product + ".tsv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# producer   by hand\n" + body);
    }

    private static void Text(ProductStore store, string text, string language,
        params (string Verse, (string Surface, string? Second, string? Third)[] Words)[] verses)
    {
        var greek = language == "grc";
        using (var writer = store.Create(TextWord.ProductOf(text), ProductKind.Machine, TextWord.Schema(text), "test", []))
        {
            writer.WriteAll(verses.SelectMany(verse => verse.Words.Select((word, n) => new TextWord(
                new WordKey(text, VerseKey.Parse(verse.Verse), n + 1), word.Surface, " ",
                greek ? word.Second : null, greek ? null : word.Second, null, greek ? null : word.Third,
                greek ? word.Third : null, null, false, null, null, null))));
        }

        using (var frame = store.Create(FrameFile.Product(text), ProductKind.Machine, FrameRow.Schema, "test", []))
        {
            frame.WriteAll([]);
        }

        using var declaration = store.Create(TextField.ProductOf(text), ProductKind.Hand, TextField.Schema, "test", []);
        declaration.WriteAll([new TextField("slug", text), new TextField("kind", "critical-edition"), new TextField("language", language)]);
    }
}
