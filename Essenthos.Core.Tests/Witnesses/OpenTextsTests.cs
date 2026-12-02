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

    internal TextSource Tagalog { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("BiblicaTagalog2025"));

    internal TextSource Elberfelder { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("ElberfelderBibelkommentare2019"));

    internal TextSource Textbibel { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("Textbibel1906"));

    internal TextSource Polish { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("BiblicaPolish2016"));

    internal TextSource Tamil { get; } = EbibleTextSource.Read(TestResources.EbibleFolder("TamilOldVersion1957"));
}

/// <summary>
/// The texts as scripts/fetch-open-texts.ps1 leaves them: whole, every verse the archive holds, and nothing of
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
        (texts.Tagalog.Books.Count, Verses(texts.Tagalog).Count()).Should().Be((66, 30_868));
        (texts.Elberfelder.Books.Count, Verses(texts.Elberfelder).Count()).Should().Be((66, 31_165));
        (texts.Textbibel.Books.Count, Verses(texts.Textbibel).Count()).Should().Be((66, 31_157));
        (texts.Polish.Books.Count, Verses(texts.Polish).Count()).Should().Be((27, 7_915));
        (texts.Tamil.Books.Count, Verses(texts.Tamil).Count()).Should().Be((66, 31_102));
    }

    /// <summary>
    /// The Elberfelder of bibelkommentare.de is NoDerivatives: every word, footnote and supplied word as the edition
    /// prints them, the divine name as HERR, a psalm's title as its first verse.
    /// </summary>
    [Fact]
    public void TheElberfelderKeepsEveryWordAndFootnoteAsPrinted()
    {
        texts.Elberfelder.Definition.Language.Should().Be("deu");
        texts.Elberfelder.Definition.Redistribution.Should().Be(Redistribution.NonCommercialOnly);
        texts.Elberfelder.Definition.Licence.Should().Be("CC-BY-NC-ND-4.0");
        Text(texts.Elberfelder, 1, 1, 1).Should().Be("Im Anfang schuf Gott die Himmel und die Erde.");
        Words(texts.Elberfelder, 1, 1, 1).Should().ContainSingle(word => word.Surface == "Himmel");
        texts.Elberfelder.Books[0].Chapters[0].Verses[0].Notes.Should().ContainSingle()
            .Which.Content.Should().Contain("Im Hebr. steht das Wort „Himmel“ immer in der Mehrzahl");
        Text(texts.Elberfelder, 19, 23, 1).Should().Be("(Ein Psalm von David.) Der HERR ist mein Hirte, mir wird nichts mangeln.");
        Text(texts.Elberfelder, 19, 3, 1).Should().StartWith("(Ein Psalm von David, als er vor seinem Sohn Absalom floh.)");
        Words(texts.Elberfelder, 43, 1, 12).Should().Contain(word => word.Surface == "das" && word.SuppliedSpan != null);
        Verses(texts.Elberfelder).Sum(verse => verse.Notes.Count).Should().Be(9_422);
        texts.Elberfelder.Books.Single(book => book.CanonicalOrdinal == 29).Chapters.Should().HaveCount(4);
    }

    /// <summary>The Textbibel names God Jahwe; the section headings of its typed copy are not words of the verse.</summary>
    [Fact]
    public void TheTextbibelLeavesItsHeadings()
    {
        texts.Textbibel.Definition.Language.Should().Be("deu");
        texts.Textbibel.Definition.Redistribution.Should().Be(Redistribution.PublicDomain);
        Text(texts.Textbibel, 1, 1, 1).Should().Be("Im Anfang schuf Gott den Himmel und die Erde.");
        Text(texts.Textbibel, 19, 23, 1).Should().Be("Ein Psalm Davids. Jahwe ist mein Hirte, mir wird nichts mangeln.");
        Text(texts.Textbibel, 44, 15, 34).Should().Be("(Silas aber entschloß sich, daselbst zu bleiben.)");
        Verses(texts.Textbibel).Should().NotContain(verse =>
            string.Concat(verse.Words.Select(word => word.Surface + word.Trailer)).Contains("Die Schöpfung der Welt"));
    }

    /// <summary>Słowo Życia is the New Testament alone, without its editors' headings, its joined verses labelled.</summary>
    [Fact]
    public void SlowoZyciaIsTheNewTestamentWithoutItsHeadings()
    {
        texts.Polish.Books.Select(book => book.CanonicalOrdinal).Should().Equal(Enumerable.Range(40, 27));
        texts.Polish.Definition.Language.Should().Be("pol");
        texts.Polish.Definition.Redistribution.Should().Be(Redistribution.ShareAlike);
        texts.Polish.Definition.Name.Should().StartWith("Biblica®");
        Text(texts.Polish, 43, 1, 1).Should().Be("Na początku było Słowo. Było ono u Boga i było Bogiem.");
        texts.Polish.Books.Single(book => book.CanonicalOrdinal == 66).Chapters.Single(c => c.Number == 13).Verses
            .Should().Contain(verse => verse.Number == 17 && verse.Label == "-18");
        Text(texts.Polish, 44, 15, 34).Should().EndWith("głosić słowo Pana i nauczać.");
        Verses(texts.Polish).Should().NotContain(verse =>
            string.Concat(verse.Words.Select(word => word.Surface + word.Trailer)).Contains("Nieporozumienie między Pawłem"));
    }

    /// <summary>
    /// The Tagalog marks where a line of poetry may break (<c>//</c>), files notes under a category and links the
    /// references in them, greets at the head of each letter with <c>\po</c> and sets the people's "Amen!" of
    /// Deuteronomy 27 to the right: the greeting and the answer are words of their verses, the rest is not.
    /// </summary>
    [Fact]
    public void TheTagalogKeepsItsGreetingsAndTotalsAndLeavesItsTypesetting()
    {
        texts.Tagalog.Definition.Language.Should().Be("tgl");
        texts.Tagalog.Definition.Redistribution.Should().Be(Redistribution.ShareAlike);
        texts.Tagalog.Definition.Name.Should().StartWith("Biblica®");
        Text(texts.Tagalog, 43, 1, 1).Should().Be("Nang pasimula, naroon na ang Salita. Ang Salita ay kasama ng Diyos at ang Salita ay Diyos.");
        Text(texts.Tagalog, 46, 1, 1).Should().StartWith("Mula kay Pablo na tinawag upang maging apostol");
        Text(texts.Tagalog, 5, 27, 15).Should().EndWith("“Amen!”");
        Text(texts.Tagalog, 15, 1, 9).Should().Contain("bandehado 30");
        Text(texts.Tagalog, 46, 1, 19).Should().Contain("ipapawalang-saysay ko ang katalinuhan");
        Words(texts.Tagalog, 19, 3, 1).Should().Contain(word => word.Superscription);
        Words(texts.Tagalog, 22, 1, 2)[0].Surface.Should().NotBe("Babae");
        texts.Tagalog.Books.Single(book => book.CanonicalOrdinal == 13).Chapters.Single(c => c.Number == 4).Verses
            .Should().Contain(verse => verse.Number == 17 && verse.Label == "-18");
        Verses(texts.Tagalog).SelectMany(verse => verse.Words).Should()
            .NotContain(word => word.Trailer.Contains("//") || word.Surface.Contains('/'));
        Verses(texts.Tagalog).Should().NotContain(verse =>
            string.Concat(verse.Words.Select(word => word.Surface + word.Trailer)).Contains("Nagkatotoo ang Panaginip"));
        Verses(texts.Tagalog).SelectMany(verse => verse.Notes).Should()
            .NotContain(note => note.Content.Contains('|') || note.Content.StartsWith("dup", StringComparison.Ordinal));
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
        Text(texts.Swahili, 15, 2, 42).Should().NotContain("//");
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

    /// <summary>
    /// The 1957 Sathiyavedam as The Free Bible Foundation typed it: the quotation marks it escapes as HTML read as the marks
    /// they are, every book named by the Tamil lines of its title, and the Habakkuk 3 subscript inside verse 19.
    /// </summary>
    [Fact]
    public void TheSathiyavedamReadsItsEscapedMarksAndNamesItsBooksInTamil()
    {
        texts.Tamil.Definition.Language.Should().Be("tam");
        texts.Tamil.Definition.Redistribution.Should().Be(Redistribution.PublicDomain);
        Text(texts.Tamil, 43, 1, 1).Should().Be("ஆதியிலே வார்த்தை இருந்தது, அந்த வார்த்தை தேவனிடத்திலிருந்தது, அந்த வார்த்தை தேவனாயிருந்தது.");
        Text(texts.Tamil, 19, 14, 1).Should().StartWith("\"தேவன் இல்லை\" என்று");
        Verses(texts.Tamil).SelectMany(verse => verse.Words)
            .Should().NotContain(word => word.Surface.Contains('&') || word.Trailer.Contains('&'));
        Text(texts.Tamil, 35, 3, 19).Should().EndWith("இராகத்தலைவனுக்கு ஒப்புவிக்கப்பட்ட சங்கீதம்.");
        texts.Tamil.Books[0].NameNative.Should().Be("ஆதியாகமம்");
        texts.Tamil.Books.Single(book => book.CanonicalOrdinal == 9).NameNative.Should().Be("சாமுவேலின் முதலாம் புஸ்தகம்");
        texts.Tamil.Books.Single(book => book.CanonicalOrdinal == 22).NameNative.Should().Be("சாலொமோனின் உன்னதப்பாட்டு");
        texts.Tamil.Books.Single(book => book.CanonicalOrdinal == 37).NameNative.Should().Be("ஆகாய் தீர்க்கதரிசியின் புஸ்தகம்");
        texts.Tamil.Books.Should().OnlyContain(book => !string.IsNullOrEmpty(book.NameNative) && !book.NameNative!.Any(char.IsAsciiLetter));
    }
}
