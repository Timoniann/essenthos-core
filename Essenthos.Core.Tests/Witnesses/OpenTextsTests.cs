using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Loading;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Witnesses;

/// <summary>Read once: the texts of TSK-2143, whose rights holders publish them under open terms.</summary>
public sealed class OpenTexts
{
    internal TextSource Bereia { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("BibliaBereia"));

    internal TextSource Portuguese { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("BiblicaPortuguese2007"));

    internal TextSource Czech { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("BiblicaCzech2012"));

    internal TextSource Swahili { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("BiblicaSwahili2015"));
}

/// <summary>
/// The four texts as scripts/fetch-open-texts.ps1 leaves them: whole, every verse the archive holds, and nothing of
/// the editors' apparatus read as words of the text, which is served verbatim.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Corpus)]
public class OpenTextsTests(OpenTexts texts) : IClassFixture<OpenTexts>
{
    private static IEnumerable<VerseDraft> Verses(TextSource source) =>
        source.Books.SelectMany(book => book.Chapters).SelectMany(chapter => chapter.Verses);

    private static IReadOnlyList<WordDraft> Words(TextSource source, int book, int chapter, int verse) =>
        source.Books.Single(b => b.CanonicalOrdinal == book).Chapters.Single(c => c.Number == chapter).Verses
            .Single(v => v.Number == verse).Words;

    private static string Text(TextSource source, int book, int chapter, int verse) =>
        string.Concat(Words(source, book, chapter, verse).Select(word => word.Surface + word.Trailer)).TrimEnd();

    [Fact]
    public void EachTextHoldsEveryVerseItsArchiveHolds()
    {
        (texts.Bereia.Books.Count, Verses(texts.Bereia).Count()).Should().Be((66, 31_103));
        (texts.Portuguese.Books.Count, Verses(texts.Portuguese).Count()).Should().Be((66, 31_105));
        (texts.Czech.Books.Count, Verses(texts.Czech).Count()).Should().Be((27, 7_301));
        (texts.Swahili.Books.Count, Verses(texts.Swahili).Count()).Should().Be((66, 31_103));
    }

    /// <summary>
    /// The Bereia names its books in Portuguese abbreviations in <c>\id</c> (Gn, Jo); the number its file name begins
    /// with places each, and its headings, parallel passages and acrostic letters are not words.
    /// </summary>
    [Fact]
    public void TheBereiaIsPlacedByItsFileNumbersWithoutItsHeadings()
    {
        texts.Bereia.Books.Select(book => book.CanonicalOrdinal).Should().Equal(Enumerable.Range(1, 66));
        texts.Bereia.Definition.Language.Should().Be("por");
        texts.Bereia.Definition.Redistribution.Should().Be(Redistribution.PublicDomain);
        texts.Bereia.Books.Single(book => book.CanonicalOrdinal == 43).NameNative.Should().Be("João");
        Text(texts.Bereia, 1, 1, 1).Should().Be("No princípio Deus criou os céus e a terra.");
        Text(texts.Bereia, 1, 1, 3).Should().Be("Então Deus disse: Haja luz! E houve luz.");
        Text(texts.Bereia, 43, 1, 1).Should().Be("No princípio era a Palavra, e a Palavra estava com Deus, e a Palavra era Deus.");
        Words(texts.Bereia, 19, 3, 1).Should().Contain(word => word.Superscription);
        Verses(texts.Bereia).SelectMany(verse => verse.Words).Should()
            .NotContain(word => word.Surface == "Criação" || word.Surface == "(João");
    }

    /// <summary>
    /// Biblica's Portuguese and Swahili set the speakers over the Song of Songs as a guess of the editors; Neno sets
    /// Joshua's list of kings as a table whose cells are the verse, and the Portuguese a line over Jacob's sons.
    /// </summary>
    [Fact]
    public void BiblicasBiblesKeepTheirListsAndTablesAndLeaveTheirSpeakers()
    {
        Text(texts.Portuguese, 43, 3, 16).Should().StartWith("Porque Deus amou tanto o mundo");
        Verses(texts.Portuguese).SelectMany(verse => verse.Words).Should().NotContain(word => word.Surface == "Moça:");
        Text(texts.Portuguese, 1, 35, 22).Should().EndWith("Jacó teve doze filhos.");
        Text(texts.Swahili, 6, 12, 9).Should().Be("mfalme wa Yeriko mmoja mfalme wa Ai (karibu na Betheli) mmoja");
        Text(texts.Swahili, 43, 1, 1).Should().StartWith("Hapo mwanzo alikuwako Neno");
        Words(texts.Swahili, 19, 3, 1).Should().Contain(word => word.Superscription);
        texts.Swahili.Definition.Language.Should().Be("swh");
        texts.Swahili.Definition.Redistribution.Should().Be(Redistribution.ShareAlike);
        texts.Portuguese.Definition.Name.Should().StartWith("Biblica®");
    }

    /// <summary>Slovo na cestu is the New Testament alone, and where it renders two verses as one the second is the label.</summary>
    [Fact]
    public void SlovoNaCestuIsTheNewTestamentWithItsJoinedVerses()
    {
        texts.Czech.Books.Select(book => book.CanonicalOrdinal).Should().Equal(Enumerable.Range(40, 27));
        Text(texts.Czech, 43, 1, 1).Should().StartWith("Kristus existoval od věčnosti");
        texts.Czech.Books.Single(book => book.CanonicalOrdinal == 40).Chapters.Single(c => c.Number == 4).Verses
            .Should().Contain(verse => verse.Number == 1 && verse.Label == "-2");
        Text(texts.Czech, 46, 16, 23).Should().EndWith("V jeho lásce, která nás spojuje. Váš Pavel");
        texts.Czech.Definition.Redistribution.Should().Be(Redistribution.ShareAlike);
    }
}
