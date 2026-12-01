using Essenthos.Core.Corpus;
using Essenthos.Core.Loading.Links;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Lexicon;

/// <summary>
/// A reader of Portuguese types <em>coracao</em> and <em>nao</em> without the marks, and the forms of
/// a word that the Almeida prints with them are still its forms.
/// </summary>
public class PortugueseSearchTests
{
    [Theory]
    [InlineData("coração", "coracao")]
    [InlineData("corações", "coracoes")]
    [InlineData("ação", "acao")]
    [InlineData("não", "nao")]
    [InlineData("misericórdia", "misericordia")]
    public void AWordAndItsSpellingWithoutAccentsComeToOneSearchStem(string printed, string typed) =>
        PortugueseStemmer.Search(printed).Should().Be(PortugueseStemmer.Search(typed));

    [Theory]
    [InlineData("filho", "filhos", "filha", "filhas")]
    [InlineData("falar", "falava", "falaram")]
    public void TheFormsOfOneWordLandTogether(params string[] forms) =>
        forms.Select(PortugueseStemmer.Search).Distinct().Should().ContainSingle();

    [Fact]
    public void ThePlainStemTheAlignerCountsWithIsNotChangedBySearching() =>
        PortugueseStemmer.Stem("não").Should().Be("não");

    [Fact]
    public void AFormIndexOfPortugueseGathersTheFormsASearchWithoutAccentsMeans()
    {
        var index = new FormIndex("por", [new("coração", 40), new("filho", 12), new("filhos", 30), new("coroa", 7)]);

        index.Stems.Should().BeTrue();
        index.Matching("coracao", exact: false).Select(form => form.Text).Should().BeEquivalentTo("coração");
        index.Matching("filho", exact: false).Select(form => form.Text).Should().BeEquivalentTo("filho", "filhos");
    }
}
