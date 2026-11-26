using Essenthos.Core.Build;
using Essenthos.Core.Conversion;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Loading.Frame;
using Essenthos.Core.Mapping;
using Essenthos.Core.Products;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Links;

/// <summary>
/// A language model's calibrated word links (<c>model-links/&lt;pair&gt;.tsv</c>) made into the pair's model-reading file from
/// files, with no database: each row a claim as sure as the file says, a word the texts lack reported and left out.
/// </summary>
public sealed class ModelReadingSourceTests : IDisposable
{
    private const string Pair = "UBIO-BHSA";

    private const string Run = "Claude Haiku 5.5 reading (run ot1, 2026-11-26), calibrated against the hand gold";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "essenthos-products", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void A_model_reading_outranks_a_stated_source_only_when_calibrated_at_095_or_more_and_never_a_ruling()
    {
        var stated = MappingMethods.Rank(MappingMethods.Stated, null, null);
        MappingMethods.Rank(MappingMethods.ModelReading, 0.95, null).Should().BeGreaterThan(stated)
            .And.BeLessThan(MappingMethods.Rank(MappingMethods.Ruling, null, null));
        MappingMethods.Rank(MappingMethods.ModelReading, 0.949, null).Should().BeLessThan(stated)
            .And.BeGreaterThan(MappingMethods.Rank(MappingMethods.Composed, 0.99, null));
    }

    [Fact]
    public void Each_row_of_the_links_file_is_a_model_reading_claim_as_sure_as_the_file_says()
    {
        var store = Store();
        Links(store, $"1.1:1.1\t1.1:1.1\t0.9934\t{Run}", $"1.1:1.2\t1.1:1.2\t0.61\t{Run}", $"1.1:1.2\t1.1:1.3\t0.4\t{Run}");

        var rows = Write(store, out _);

        rows.Should().HaveCount(3, "a word linked to two original words is two rows");
        rows.Should().AllSatisfy(row => row.Should().Match<MappingRow>(r =>
            r.Method == MappingMethods.ModelReading && r.Relation == "renders" && r.Source == Run && r.Evidence == null));
        rows.Select(row => (row.From, row.To, row.Confidence)).Should().Equal(
            ("1.1:1.1", "1.1:1.1", 0.9934), ("1.1:1.2", "1.1:1.2", 0.61), ("1.1:1.2", "1.1:1.3", 0.4));
        MappingMethods.DatabaseMethod(rows[0].Method).Should().Be(LinkMethod.ModelReading);
    }

    [Fact]
    public void The_file_says_it_was_remade_from_the_words_as_they_stand()
    {
        var store = Store();
        Links(store, $"1.1:1.1\t1.1:1.1\t0.9\t{Run}");
        Write(store, out _);

        using var reader = store.Open(MappingProducts.Of(Pair, MappingMethods.ModelReading), MappingRow.Schema);

        MethodFiles.KeptSources(store, reader.Header, "UBIO", "BHSA").Should().BeEmpty(
            "every row was made from both texts' words as the store holds them, so the merge holds none of a moved verse");
        reader.Header!.Inputs.Select(input => input.Path).Should().Contain("Essenthos/model-links/UBIO-BHSA.tsv");
    }

    [Fact]
    public void A_pair_without_a_links_file_is_not_made()
    {
        var store = Store();

        PairSources.Pairs(new ProductTexts(store), MappingMethods.ModelReading).Should().BeEmpty();
        new ModelReadingSource().Rows(new ProductTexts(store), Pair, _ => { }).Should().BeEmpty();
    }

    [Fact]
    public void A_pair_whose_links_file_is_taken_away_keeps_no_model_links()
    {
        var store = Store();
        Links(store, $"1.1:1.1\t1.1:1.1\t0.9\t{Run}");
        Write(store, out _).Should().ContainSingle();

        File.Delete(Path.Combine(store.ResourcesPath, store.Find(ModelReadingSource.Product(Pair))!));

        PairSources.Pairs(new ProductTexts(store), MappingMethods.ModelReading).Should().Equal(Pair);
        Write(store, out _).Should().BeEmpty("the links the file held are no longer anybody's word");
    }

    [Fact]
    public void A_row_naming_a_word_the_texts_lack_is_reported_and_left_out()
    {
        var store = Store();
        Links(store, $"1.1:1.1\t1.1:1.1\t0.9\t{Run}", $"1.1:1.9\t1.1:1.1\t0.9\t{Run}", $"1.1:1.2\t1.1:2.1\t0.9\t{Run}",
            $"not-a-key\t1.1:1.1\t0.9\t{Run}");

        var rows = Write(store, out var log);

        rows.Should().ContainSingle().Which.From.Should().Be("1.1:1.1");
        log.Should().Contain(line => line.Contains("3 rows name a word UBIO or BHSA does not have") && line.Contains("1.1:1.9 1.1:1.1"));
    }

    [Fact]
    public void A_row_without_a_probability_or_named_by_another_model_is_reported_and_left_out()
    {
        var store = Store();
        Links(store, $"1.1:1.1\t1.1:1.1\t\t{Run}", $"1.1:1.1\t1.1:1.2\t1.5\t{Run}", "1.1:1.2\t1.1:1.2\t0.9\tsomebody's guess",
            $"1.1:1.2\t1.1:1.3\t0.7\t{Run}");

        var rows = Write(store, out var log);

        rows.Should().ContainSingle().Which.To.Should().Be("1.1:1.3");
        log.Should().Contain(line => line.Contains("2 rows without a probability between 0 and 1"));
        log.Should().Contain(line => line.Contains("1 rows whose source does not begin with 'Claude '"));
    }

    [Fact]
    public void A_later_run_replaces_the_rows_of_an_earlier_one()
    {
        var store = Store();
        Links(store, $"1.1:1.1\t1.1:1.1\t0.9\t{Run}");
        Write(store, out _);
        var later = Run.Replace("run ot1", "run ot2", StringComparison.Ordinal);
        Links(store, $"1.1:1.2\t1.1:1.2\t0.8\t{later}");

        Write(store, out _).Should().ContainSingle().Which.Should().Match<MappingRow>(row => row.From == "1.1:1.2" && row.Source == later);
    }

    [Fact]
    public void Only_a_model_s_rows_are_the_source_s_so_another_file_of_the_pair_keeps_what_it_carries()
    {
        var source = new ModelReadingSource();

        source.Makes(Run).Should().BeTrue();
        source.Makes("an export nobody makes").Should().BeFalse();
    }

    private ProductStore Store()
    {
        var store = new ProductStore(_root);
        Text(store, "UBIO", "ukr", "translation", ("1.1:1", ["На", "початку"]));
        Text(store, "BHSA", "hbo", "critical-edition", ("1.1:1", ["בְּ", "רֵאשִׁית", "בָּרָא"]));
        return store;
    }

    private static void Links(ProductStore store, params string[] rows)
    {
        var path = Path.Combine(store.ResourcesPath, ProductStore.EssenthosFolder, ModelReadingSource.Folder, $"{Pair}.tsv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path,
        [
            $"# product    Essenthos/model-links/{Pair}.tsv",
            "# producer   scripts/haiku-map/calibrate.py (kept: written by hand, never by the build)",
            "# note       a test",
            "from\tto\tconfidence\tsource",
            .. rows,
        ]);
    }

    private static List<MappingRow> Write(ProductStore store, out List<string> log)
    {
        var lines = new List<string>();
        log = lines;
        // The store holds no other source's declarations, so only this source decides which rows of the file are its own.
        var outcome = PairSources.Write(new ProductTexts(store), MappingMethods.ModelReading, Pair, force: true, lines.Add, [new ModelReadingSource()]);
        outcome.Written.Should().NotBeNull();
        var graph = Path.Combine(store.ResourcesPath, ProductStore.EssenthosFolder, "build", "products.tsv");
        Directory.CreateDirectory(Path.GetDirectoryName(graph)!);
        File.Copy(TestResources.Shipped(Path.Combine(ProductStore.EssenthosFolder, "build", "products.tsv")), graph, overwrite: true);
        ProductGraph.Read(store).Check(store.Manifest, _ => []).Should().BeEmpty("every file the source reads is declared on its line");
        using var reader = store.Open(MappingProducts.Of(Pair, MappingMethods.ModelReading), MappingRow.Schema);
        return reader.ReadAll();
    }

    private static void Text(ProductStore store, string slug, string language, string kind, params (string Verse, string[] Words)[] verses)
    {
        using (var declared = store.Create(TextField.ProductOf(slug), ProductKind.Hand, TextField.Schema, "test", []))
        {
            declared.WriteAll([new TextField("slug", slug), new TextField("kind", kind), new TextField("language", language),
                new TextField("versification", "kjv")]);
        }

        using (var writer = store.Create(TextWord.ProductOf(slug), ProductKind.Machine, TextWord.Schema(slug), "test", []))
        {
            writer.WriteAll(verses.SelectMany(verse => verse.Words.Select((surface, n) => new TextWord(
                new WordKey(slug, VerseKey.Parse(verse.Verse), n + 1), surface, " ", null, null, null, null, null, null, false, null, null, null))));
        }

        using var frame = store.Create(FrameFile.Product(slug), ProductKind.Machine, FrameRow.Schema, "test", []);
        frame.WriteAll([]);
    }
}
