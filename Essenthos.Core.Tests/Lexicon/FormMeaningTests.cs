using Essenthos.Core.Conversion;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Lexicons;
using Essenthos.Core.Products;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace Essenthos.Core.Tests.Lexicon;

/// <summary>
/// The meaning of a word's written form in the reader's language: the key a word is filed under, made from MACULA as the
/// script that asked the model made it, and the card's answer, in the language asked for or not at all.
/// </summary>
public sealed class FormKeyTests
{
    private const string HebrewColumns = "xml:id\tref\tclass\ttext\tgloss\tenglish\tstem\tmorph\tlemma\tpos\tperson\tgender\tnumber\tstate\ttype";

    private static string Hebrew(string id, string text, string gloss, string morph, string pos, string stem = "", string person = "",
        string gender = "", string number = "", string state = "", string type = "", string english = "") =>
        string.Join('\t', id, "", "", text, gloss, english, stem, morph, "", pos, person, gender, number, state, type);

    private static TextWord Word(string text, int verse, int position, string surface, string? gloss = null, bool elided = false) =>
        new(new WordKey(text, new VerseKey(1, 1, "", verse, ""), position), surface, " ", null, null, gloss, null, null, null, elided, null, null, null);

    [Fact]
    public void AHebrewWordIsKeyedByItsFormWithoutCantillationItsGrammarAndItsGlosses()
    {
        var words = new[] { Word("BHSA", 1, 1, "בְּ", "in"), Word("BHSA", 1, 2, "רֵאשִׁ֖ית", "beginning"), Word("BHSA", 1, 3, "בָּרָ֣א", "create") };
        var macula = new[]
        {
            HebrewColumns,
            Hebrew("o010010010011", "בְּ", "in", "R", "preposition"),
            Hebrew("o010010010012", "רֵאשִׁ֖ית", "beginning", "Ncfsa", "noun", gender: "feminine", number: "singular", state: "absolute", type: "common"),
            Hebrew("o010010010021", "בָּרָ֣א", "he.created", "Vqp3ms", "verb", "qal", "third", "masculine", "singular", type: "qatal"),
        };

        FormKeys.Hebrew(words, macula).Values.Should().Equal("בְּ|preposition|in", "רֵאשִׁית|noun common fsg|beginning", "בָּרָא|verb qatal qal 3msg|he.created");
    }

    [Fact]
    public void APronounSuffixIsGroupedWithItsHostAndSaidAfterAPlus()
    {
        var words = new[] { Word("BHSA", 1, 1, "עֲבָדָ֔יו", "servant") };
        var macula = new[]
        {
            HebrewColumns,
            Hebrew("o010010010011", "עֲבָדָ֔י", "servants", "Ncmpc", "noun", gender: "masculine", number: "plural", state: "construct", type: "common"),
            Hebrew("o010010010012", "ו", "his", "Sp3ms", "suffix", english: "his", type: "pronominal"),
        };

        FormKeys.Hebrew(words, macula).Values.Should().Equal("עֲבָדָיו|noun common mpl construct + suffix 3msg \"his\"|servants his");
    }

    [Fact]
    public void AnElidedArticleTakesTheLetterlessMorphSoTheNounAfterItIsNoArticle()
    {
        var words = new[] { Word("BHSA", 1, 1, "לַ", "to"), Word("BHSA", 1, 2, "", "the", elided: true), Word("BHSA", 1, 3, "מֶּ֣לֶךְ", "king") };
        var macula = new[]
        {
            HebrewColumns,
            Hebrew("o010010010011", "לַ", "to", "R", "preposition"),
            Hebrew("o010010010012", "", "the", "Td", "particle", type: "definite article"),
            Hebrew("o010010010013", "מֶּ֣לֶךְ", "the.king", "Ncmsa", "noun", gender: "masculine", number: "singular", state: "absolute", type: "common"),
        };

        var keys = FormKeys.Hebrew(words, macula);

        keys.Should().HaveCount(2, "a word BHSA does not print has no form to render");
        keys[words[2].Key].Should().Be("מֶּלֶךְ|noun common msg|the.king");
    }

    [Fact]
    public void WhereTheConsonantsPartTheRestOfTheVerseIsKeyedByItsFormAndBhsasGloss()
    {
        var words = new[] { Word("BHSA", 1, 1, "בְּ", "in"), Word("BHSA", 1, 2, "הוֹצֵא", "bring out") };
        var macula = new[]
        {
            HebrewColumns,
            Hebrew("o010010010011", "בְּ", "in", "R", "preposition"),
            Hebrew("o010010010012", "הַיְצֵא", "bring.out", "Vhv2ms", "verb", "hiphil", type: "imperative"),
        };

        FormKeys.Hebrew(words, macula).Values.Should().Equal("בְּ|preposition|in", "הוֹצֵא||bring out");
    }

    private const string GreekColumns = "xml:id\tref\tclass\ttype\tenglish\tgloss\ttext\tnormalized\tperson\tnumber\tgender\tcase\ttense\tvoice\tmood\tdegree";

    private static string Greek(string id, string normalized, string gloss, string @class, string type = "", string person = "", string number = "",
        string gender = "", string @case = "", string tense = "", string voice = "", string mood = "") =>
        string.Join('\t', id, "", @class, type, "", gloss, normalized, normalized, person, number, gender, @case, tense, voice, mood, "");

    [Fact]
    public void AGreekWordIsKeyedByMaculasFormGrammarAndGlossWhereTheVerseCountsTheSame()
    {
        var words = new[] { Word("NESTLE1904", 1, 1, "εἶπεν"), Word("NESTLE1904", 1, 2, "αὐτοῦ") };
        var macula = new[]
        {
            GreekColumns,
            Greek("n01001001001", "εἶπεν", "said", "verb", person: "third", number: "singular", tense: "aorist", voice: "active", mood: "indicative"),
            Greek("n01001001002", "αὐτοῦ", "of him", "pron", "personal", "third", "singular", "masculine", "genitive"),
        };

        FormKeys.Greek(words, macula).Values.Should().Equal("εἶπεν|verb aorist active indicative 3sg|said", "αὐτοῦ|pron personal genitive 3msg|of him");
    }

    [Fact]
    public void AGreekVerseThatCountsOtherwiseIsKeyedByNestlesLettersAndGloss()
    {
        var words = new[] { Word("NESTLE1904", 1, 1, "Τελευτήσαντος", "having died") };
        var macula = new[] { GreekColumns, Greek("n01001001001", "τελευτήσαντος", "Having died", "verb"), Greek("n01001001002", "δέ", "now", "conj") };

        FormKeys.Greek(words, macula).Values.Should().Equal("Τελευτήσαντος||having died");
    }

    [Theory]
    [InlineData("—", false)]
    [InlineData(" — / – ", false)]
    [InlineData("— / he (as a pronoun)", true)]
    [InlineData("(він) створив", true)]
    public void AMeaningThatHoldsNoWordIsNoMeaning(string meaning, bool says) => FormDictionaries.SaysSomething(meaning).Should().Be(says);

    [Theory]
    [InlineData("— / the", "the")]
    [InlineData("— / той (як займенник)", "той (як займенник)")]
    [InlineData("Бога / Бога", "Бога")]
    [InlineData(" (він) створив / сотворив ", "(він) створив / сотворив")]
    [InlineData("и/или", "и/или")]
    public void AReaderIsShownTheRenderingsThatSaySomethingOnce(string meaning, string shown) =>
        FormDictionaries.Shown(meaning).Should().Be(shown);
}

[Collection(WitnessDatabaseCollection.Name)]
public sealed class FormMeaningAnswerTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;
    private readonly long _created;

    public FormMeaningAnswerTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();
        var hebrew = Corpus.Add(_db, "BHSA", TextKind.PrintedEdition, "hbo", (1, 1, ["בָּרָא", "אֱלֹהִים"]));
        _db.SaveChanges();
        _created = _db.WordAt(hebrew, 1, 1, 1).Id;
        _db.FormMeanings.Add(new FormMeaning
        {
            Id = 7, Form = "בָּרָא|verb qatal qal 3msg|he.created", Uk = "(він) створив", En = "(he) created", Model = "claude-haiku-5-5",
            Run = "a-test-run", Made = new DateOnly(2026, 11, 26), Source = "a test",
        });
        _db.FormOccurrences.Add(new FormOccurrence { WordId = _created, FormId = 7 });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
    }

    [Fact]
    public async Task TheMeaningIsInTheLanguageAskedFor()
    {
        (await WordEndpoints.FormMeaningOf(_db, _created, "ukr", default)).Should()
            .Be(new FormMeaningResponse("(він) створив", "ukr", "claude-haiku-5-5", "2026-11-26"));
        (await WordEndpoints.FormMeaningOf(_db, _created, "eng", default))!.Text.Should().Be("(he) created");
    }

    [Fact]
    public async Task ALanguageTheFormHasNoMeaningInGetsNoneAndNotTheEnglish()
    {
        (await WordEndpoints.FormMeaningOf(_db, _created, "deu", default)).Should().BeNull();
        (await WordEndpoints.FormMeaningOf(_db, _created, null, default)).Should().BeNull();
        (await WordEndpoints.FormMeaningOf(_db, _created, "fra", default)).Should().BeNull();
    }

    [Fact]
    public async Task AWordWithNoFormGetsNone()
    {
        var other = _db.WordAt(_db.Texts.Single(t => t.Slug == "BHSA"), 1, 1, 2).Id;
        (await WordEndpoints.FormMeaningOf(_db, other, "ukr", default)).Should().BeNull();
    }
}
