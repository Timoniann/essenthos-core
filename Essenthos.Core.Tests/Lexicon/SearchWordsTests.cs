using Essenthos.Core.Loading.Links;
using Essenthos.Core.Corpus;
using Essenthos.Core.Endpoints;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Lexicon;

/// <summary>What a verse search makes of a word: the stem its forms share, and the joints a verse need not hold.</summary>
public class SearchWordsTests
{
    [Theory]
    [InlineData("працює", "працювати", "працюють", "працював", "працюючи")]
    [InlineData("воскресіння", "воскресінні")]
    [InlineData("життя", "життям")]
    public void TheFormsOfAUkrainianWordShareAStem(params string[] forms) =>
        forms.Select(form => SearchWords.StemHere(form, "ukr")).Distinct().Should()
            .ContainSingle(because: string.Join(", ", forms.Select(f => $"{f} -> {SearchWords.StemHere(f, "ukr")}")));

    [Fact]
    public void TwoSpellingsOfOneWordAreNotOneStem() =>
        SearchWords.StemHere("воскресіння", "ukr").Should().NotBe(SearchWords.StemHere("воскресення", "ukr"),
            "a near spelling is offered, never matched in silence");

    [Theory]
    [InlineData("і", "й")]
    [InlineData("у", "в")]
    public void AJointIsEitherOfItsSpellings(string typed, string printed) =>
        SearchWords.Joint(typed, "ukr").Should().Contain(printed);

    [Fact]
    public void NotIsNoJoint() => SearchWords.Joint("не", "ukr").Should().BeNull();

    [Theory]
    [InlineData("воскресення", "воскресіння", true)]
    [InlineData("борони", "ворони", false)]
    public void AWordThePrintedTextHoldsIsSecondGuessedOnlyInItsVowels(string near, string typed, bool vowelsOnly) =>
        (VerseSearch.Consonants(near) == VerseSearch.Consonants(typed)).Should().Be(vowelsOnly);

    [Theory]
    [InlineData("їсти", "їсть", true)]
    [InlineData("рамесес", "рамсес", false)]
    public void AnotherEndingIsNoMisspelling(string near, string typed, bool ending) =>
        VerseSearch.OtherEnding(near, typed).Should().Be(ending);

    [Fact]
    public void AWordHeldWholeInALongerOneIsOneLetterAway() =>
        VerseSearch.Apart("всевишнього", "вишнього").Should().Be(1);

    [Theory]
    [InlineData("spa", "corazón", "corazon")]
    [InlineData("spa", "pingüino", "pinguino")]
    [InlineData("spa", "año", "año")]
    [InlineData("spa", "cañón", "cañon")]
    [InlineData("por", "coração", "coracao")]
    [InlineData("fra", "église", "eglise")]
    [InlineData("fra", "où", "ou")]
    [InlineData("deu", "über", "uber")]
    [InlineData("deu", "Straße", "strasse")]
    [InlineData("deu", "STRAẞE", "strasse")]
    [InlineData("deu", "Feuer", "feuer")]
    [InlineData("eng", "café", "café")]
    public void ALanguagesAccentsAreFoldedAndItsOtherLettersAreNot(string language, string printed, string folded) =>
        SearchWords.Unaccented(printed, language).Should().Be(folded);

    [Theory]
    [InlineData("corazón", "corazon")]
    [InlineData("corazones", "corazon")]
    [InlineData("canción", "cancion")]
    public void ASpanishWordAndItsSpellingWithoutAccentsComeToOneSearchStem(string printed, string typed) =>
        SpanishStemmer.Search(printed).Should().Be(SpanishStemmer.Search(typed));

    [Fact]
    public void ASpanishFormIndexGathersTheFormsASearchWithoutAccentsMeans()
    {
        var index = new FormIndex("spa", [new("corazón", 40), new("corazones", 3), new("coro", 7), new("año", 5), new("ano", 1)]);

        index.Matching("corazon", exact: false).Select(form => form.Text).Should().BeEquivalentTo("corazón", "corazones");
        index.Matching("año", exact: false).Select(form => form.Text).Should().BeEquivalentTo("año");
    }

    [Theory]
    [InlineData("über", "ueber")]
    [InlineData("Straße", "strasse")]
    [InlineData("Müller", "mueller")]
    [InlineData("Feuer", "feuer")]
    public void AGermanWordCanBeSpelledOutAsAWriterWithoutUmlautsDoes(string printed, string spelledOut) =>
        SearchWords.SpelledOut(printed).Should().Be(spelledOut);

    [Fact]
    public void AGermanFormIndexGathersTheFormsASearchWithOrWithoutUmlautsMeans()
    {
        var index = new FormIndex("deu", [new("über", 40), new("ueber", 3), new("feuer", 7), new("fer", 1), new("neue", 5), new("neu", 2)]);

        index.Matching("uber", exact: false).Select(form => form.Text).Should().BeEquivalentTo("über");
        index.Matching("ueber", exact: false).Select(form => form.Text).Should().BeEquivalentTo("über", "ueber");
        index.Matching("feuer", exact: false).Select(form => form.Text).Should().BeEquivalentTo("feuer");
    }
}
