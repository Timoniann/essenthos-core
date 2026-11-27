using Essenthos.Core.Conversion;
using Essenthos.Core.Loading;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Witnesses;

/// <summary>
/// Ohienko's text as the converter reads it: bible4u's file with the repairs of <c>texts/UBIO/corrections.tsv</c>.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Corpus)]
public class OhienkoRepairTests
{
    private static readonly Lazy<TextSource> Read = new(() =>
        TextCatalogue.Find(Bible4uTextSource.Ohienko).Read(TestResources.Folder("."), ShippedCorrections.Of(Bible4uTextSource.Ohienko)));

    private static IReadOnlyList<WordDraft> Words(int book, int chapter, int verse) =>
        Read.Value.Books.Single(b => b.CanonicalOrdinal == book)
            .Chapters.Single(c => c.Number == chapter)
            .Verses.Single(v => v.Number == verse && v.Label.Length == 0).Words;

    /// <summary>
    /// The file drops a clause of Revelation 10:1 (ὡς ὁ ἥλιος καὶ οἱ πόδες αὐτοῦ): the angel's face is "as pillars of
    /// fire". The printed Ohienko reads «обличчя його — немов сонце, а ноги його — як стовпи огняні»; the text keeps the
    /// file's convention of no dashes. The words after the clause move five places on.
    /// </summary>
    [Fact]
    public void RevelationTenOneHasTheClauseTheFileDrops()
    {
        var words = Words(66, 10, 1);

        string.Concat(words.Select(word => word.Surface + word.Trailer)).TrimEnd().Should().Be(
            "І бачив я іншого потужного Ангола, що сходив із неба. Був одягнений в хмару, і над його головою веселка була, "
            + "а обличчя його немов сонце, а ноги його як стовпи огняні,");
        words.Should().HaveCount(31);
        words.Skip(20).Select(word => word.Surface).Should().Equal(
            "а", "обличчя", "його", "немов", "сонце", "а", "ноги", "його", "як", "стовпи", "огняні");
    }
}
