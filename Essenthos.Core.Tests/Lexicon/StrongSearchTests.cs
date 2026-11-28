using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Migrations;
using Essenthos.Core.Utils;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace Essenthos.Core.Tests.Lexicon;

/// <summary>
/// What the lexicon's search box answers to the two things a student types into it: a Strong
/// number, and the plain spelling of a word. Asked of Postgres, because the accents are folded
/// there.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class StrongSearchTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;

    public StrongSearchTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();

        Entry("G26", "ἀγάπη", "agápē", "love, i.e. affection or benevolence", "(feast of) charity");
        Entry("G27", "ἀγαπητός", "agapētós", "beloved", "(dearly, well) beloved");
        Entry("G2647", "καταλύω", "katalýō", "to demolish; specially (compare G2646) to halt for the night",
            "destroy, dissolve");
        Entry("G5368", "φιλέω", "philéō", "to be a friend to; while G25 is wider", "kiss, love");
        Entry("H5368", "נְקַשׁ", "nᵉqash", "to knock", "smote");
        Entry("H430", "אֱלֹהִים", "ʼĕlôhîym", "gods in the ordinary sense", "God");
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
    }

    [Theory]
    [InlineData("G5368", null)]
    [InlineData("g5368", null)]
    [InlineData(" G05368 ", null)]
    [InlineData("5368", "greek")]
    [InlineData("5368", "G")]
    public async Task ANumberFindsItsEntry(string query, string? language)
    {
        (await Numbers(query, language)).Should().Equal("G5368");
    }

    /// <summary>
    /// G2647's definition says "compare G2646", which holds G26 as a run of letters; a number is
    /// not a run of letters.
    /// </summary>
    [Fact]
    public async Task ANumberIsNotFoundInsideAnotherNumber()
    {
        (await Numbers("G26", null)).Should().Equal("G26");
    }

    [Fact]
    public async Task BareDigitsWithNoLanguageFindBothLanguages()
    {
        (await Numbers("5368", null)).Should().BeEquivalentTo("H5368", "G5368");
    }

    [Theory]
    [InlineData("phileo", "G5368")]
    [InlineData("PHILEO", "G5368")]
    [InlineData("φιλεω", "G5368")]
    [InlineData("elohiym", "H430")]
    public async Task APlainSpellingFindsTheAccentedWord(string query, string number)
    {
        (await Numbers(query, null)).Should().Equal(number);
    }

    [Fact]
    public async Task APlainSpellingFindsEveryWordItIsPartOf()
    {
        (await Numbers("agape", "greek")).Should().BeEquivalentTo("G26", "G27");
    }

    /// <summary>
    /// καταφιλέω holds φιλέω, and its number comes first; a student who typed the word itself
    /// wants the word itself first, then the words it opens.
    /// </summary>
    [Fact]
    public async Task TheWordSpelledExactlyComesFirstThenTheWordsItOpens()
    {
        Entry("G2705", "καταφιλέω", "kataphiléō", "to kiss earnestly", "kiss");
        Entry("G5384", "φίλος", "phílos", "actively, fond, i.e. friendly", "friend");
        await _db.SaveChangesAsync();

        (await Numbers("phileo", "greek")).Should().Equal("G5368", "G2705");
        (await Numbers("φιλεω", null)).Should().Equal("G5368", "G2705");
        (await Numbers("phil", "greek")).Should().Equal("G5368", "G5384", "G2705");
    }

    [Fact]
    public async Task GlossesAreStillSearched()
    {
        (await Numbers("demolish", null)).Should().Equal("G2647");
        (await Numbers("kiss", "greek")).Should().Equal("G5368");
        (await Numbers("kiss", "hebrew")).Should().BeEmpty();
    }

    [Fact]
    public async Task AWildcardIsTypedNotObeyed()
    {
        (await Numbers("%", null)).Should().BeEmpty();
    }

    /// <summary>
    /// The folded lemma and transliteration are indexed by an expression a migration wrote down. A
    /// search that folds otherwise is still right, and reads every entry again on every keystroke.
    /// </summary>
    [Theory]
    [InlineData("lemma")]
    [InlineData("transliteration")]
    public void TheSearchFoldsAsItsIndexesWereBuilt(string column)
    {
        DiacriticFolding.Expression(column).Should().Be(
            string.Format(LexiconSearchFindsSpellingsThroughTrigrams.Fold, column),
            "a new fold needs a migration that builds the lexicon's trigram indexes again");
    }

    [Fact]
    public void TheLooseSearchFoldsAsItsIndexWasBuilt()
    {
        DiacriticFolding.Transliteration("transliteration").Should().Be(
            string.Format(HebrewTransliterationsFoldAsEverydaySpellings.Fold, "transliteration"),
            "a new folding needs a migration that builds the loose trigram index again");
    }

    /// <summary>
    /// Strong spells shalom shâlôwm and hesed chêçêd; a reader types neither, and the main entry has
    /// to come before the names that hold the word (Abishalom, Paruach) and before a rarer word that
    /// folds the same (the verb rûwach, ṭôrach).
    /// </summary>
    [Theory]
    [InlineData("shalom", "H7965")]
    [InlineData("hesed", "H2617")]
    [InlineData("chesed", "H2617")]
    [InlineData("khesed", "H2617")]
    [InlineData("elohim", "H430")]
    [InlineData("torah", "H8451")]
    [InlineData("ruach", "H7307")]
    [InlineData("tov", "H2896")]
    [InlineData("tzedek", "H6664")]
    [InlineData("sedeq", "H6664")]
    [InlineData("shabbat", "H7676")]
    [InlineData("nefesh", "H5315")]
    public async Task AnEverydaySpellingFindsTheHebrewWordFirst(string query, string number)
    {
        HebrewWords();
        await _db.SaveChangesAsync();

        (await Numbers(query, null)).Should().StartWith(number);
    }

    [Fact]
    public async Task TheWordSpelledSoComesBeforeTheNamesThatHoldIt()
    {
        HebrewWords();
        await _db.SaveChangesAsync();

        (await Numbers("shalom", null)).Should().Equal("H7965", "H53", "H3073");
        (await Numbers("ruach", null)).Should().Equal("H7307", "H7306", "H6515");
        (await Numbers("chesed", null)).Should().Equal("H2617", "H2618", "H3777");
    }

    /// <summary>
    /// A k is a kaph or a qoph and never a cheth: kodesh is holiness, hodesh the month.
    /// </summary>
    [Fact]
    public async Task AKIsNotACheth()
    {
        HebrewWords();
        await _db.SaveChangesAsync();

        (await Numbers("kodesh", null)).Should().Equal("H6944");
        (await Numbers("hodesh", null)).Should().Equal("H2320");
    }

    /// <summary>
    /// The kaph Strong writes k is written ch in melech, and a ch is a cheth everywhere else; the
    /// spelling is in the list of those no folding reaches.
    /// </summary>
    [Fact]
    public async Task AListedSpellingNamesItsEntry()
    {
        HebrewWords();
        await _db.SaveChangesAsync();

        StrongSpellings.Named(" Melech ").Should().Equal("H4428");
        (await Numbers("melech", null)).Should().StartWith("H4428");
    }

    [Fact]
    public void EveryListedSpellingIsWrittenAsTheSearchComparesIt()
    {
        StrongSpellings.All.Should().NotBeEmpty();
        StrongSpellings.All.Keys.Should().OnlyContain(s => s.Length > 0 && s == s.ToLowerInvariant());
        StrongSpellings.All.Values.SelectMany(n => n).Should().OnlyContain(n => n.StartsWith('H'));
    }

    /// <summary>
    /// The loose folding reads Strong's Hebrew scheme; a Greek transliteration is compared only
    /// without its accents, as before.
    /// </summary>
    [Fact]
    public async Task GreekIsNotFoldedLoosely()
    {
        Entry("G5384", "φίλος", "phílos", "actively, fond, i.e. friendly", "friend");
        await _db.SaveChangesAsync();

        (await Numbers("philos", "greek")).Should().Equal("G5384");
        (await Numbers("filos", "greek")).Should().BeEmpty();
    }

    /// <summary>
    /// chârîyts folds loosely to what charis does, but a reader who spelled cháris exactly typed
    /// Greek: the Greek words it opens come before the Hebrew one.
    /// </summary>
    [Fact]
    public async Task AWordSpelledAsGreekKeepsItsGreekWordsFirst()
    {
        Entry("G5485", "χάρις", "cháris", "graciousness", "grace");
        Entry("G5486", "χάρισμα", "chárisma", "a (divine) gratuity", "free gift");
        Hebrew("H2757", "חָרִיץ", "chârîyts", "a threshing-sledge", "harrow, slice", 3);
        await _db.SaveChangesAsync();

        (await Numbers("charis", null)).Should().Equal("G5485", "G5486", "H2757");
        (await Numbers("harits", null)).Should().Equal("H2757");
    }

    /// <summary>
    /// Plain index scans are off as well as table scans: over the few rows of this test, reading the
    /// whole number index costs less than the six lookups, which over the lexicon is the other way round.
    /// </summary>
    [Fact]
    public async Task ASpellingIsLookedUpThroughTheIndexes()
    {
        await _db.Database.ExecuteSqlRawAsync(
            "SET LOCAL enable_seqscan = off; SET LOCAL enable_indexscan = off; SET LOCAL enable_indexonlyscan = off");
        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        await using var explain = new NpgsqlCommand(
            "EXPLAIN " + StrongEndpoints.WordSearch.Replace("{0}", "@contains").Replace("{1}", "@exactly")
                .Replace("{2}", "@opening").Replace("{3}", "@named").Replace("{4}", "@loose"),
            connection,
            (NpgsqlTransaction)_transaction.GetDbTransaction());
        explain.Parameters.AddWithValue("contains", "%phil%");
        explain.Parameters.AddWithValue("exactly", "phil");
        explain.Parameters.AddWithValue("opening", "phil%");
        explain.Parameters.AddWithValue("named", Array.Empty<string>());
        explain.Parameters.AddWithValue("loose", "phil");

        var plan = new List<string>();
        await using (var reader = await explain.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                plan.Add(reader.GetString(0));
            }
        }

        string.Join('\n', plan).Should()
            .Contain("ix_strong_entry_lemma_folded").And.Contain("ix_strong_entry_transliteration_folded")
            .And.Contain("ix_strong_entry_definition").And.Contain("ix_strong_entry_kjv_definition")
            .And.Contain("ix_strong_entry_transliteration_loose")
            .And.NotContain("Seq Scan");
    }

    private async Task<List<string>> Numbers(string query, string? language)
    {
        return await StrongEndpoints.Matching(_db, query, language)
            .Select(e => e.StrongNumber)
            .ToListAsync();
    }

    /// <summary>Hebrew entries as Strong spells them, with how often each stands (BibleData's counts).</summary>
    private void HebrewWords()
    {
        Hebrew("H7965", "שָׁלוֹם", "shâlôwm", "safe, i.e. (figuratively) well, happy, friendly", "peace", 236);
        Hebrew("H53", "אֲבִישָׁלוֹם", "ʼĂbîyshâlôwm", "Abshalom, a son of David", "Abishalom, Absalom", 111);
        Hebrew("H3073", "יְהֹוָה שָׁלוֹם", "Yᵉhôvâh shâlôwm", "Jehovah-Shalom, a symbolical name of an altar", "Jehovah-shalom", 1);
        Hebrew("H7307", "רוּחַ", "rûwach", "wind; by resemblance breath", "spirit, wind", 378);
        Hebrew("H7306", "רוּחַ", "rûwach", "to blow, i.e. breathe; to smell", "accept, smell", 11);
        Hebrew("H6515", "פָּרוּחַ", "Pârûwach", "Paruach, an Israelite", "Paruah", 1);
        Hebrew("H2617", "חֵסֵד", "chêçêd", "kindness; by implication (towards God) piety", "mercy", 248);
        Hebrew("H2618", "חֶסֶד", "Cheçed", "Chesed, an Israelite", "Hesed", 1);
        Hebrew("H3777", "כֶּשֶׂד", "Keçed", "Kesed, a relative of Abraham", "Chesed", 1);
        Hebrew("H8451", "תּוֹרָה", "tôwrâh", "a precept or statute", "law", 219);
        Hebrew("H2960", "טֹרַח", "ṭôrach", "a burden", "cumbrance, trouble", 2);
        Hebrew("H2896", "טוֹב", "ṭôwb", "good (as an adjective) in the widest sense", "good", 561);
        Hebrew("H2895", "טוֹב", "ṭôwb", "to be (transitive, do or make) good", "be well, please", 28);
        Hebrew("H6664", "צֶדֶק", "tsedeq", "the right (natural, moral or legal)", "righteousness", 119);
        Hebrew("H7676", "שַׁבָּת", "shabbâth", "intermission, i.e. the Sabbath", "sabbath", 111);
        Hebrew("H7673", "שָׁבַת", "shâbath", "to repose, i.e. desist from exertion", "cease, rest", 71);
        Hebrew("H5315", "נֶפֶשׁ", "nephesh", "a breathing creature", "soul", 753);
        Hebrew("H6944", "קֹדֶשׁ", "qôdesh", "a sacred place or thing", "holy", 470);
        Hebrew("H2320", "חֹדֶשׁ", "chôdesh", "the new moon; by implication, a month", "month", 283);
        Hebrew("H4428", "מֶלֶךְ", "melek", "a king", "king, royal", 2523);
    }

    private void Hebrew(string number, string lemma, string transliteration, string definition, string kjv, int occurrences)
    {
        Entry(number, lemma, transliteration, definition, kjv);
        _db.StrongProfiles.Add(new StrongProfile
        {
            StrongNumber = number,
            Language = "hbo",
            Occurrences = occurrences,
            Source = "BibleData",
        });
    }

    private void Entry(string number, string lemma, string transliteration, string definition, string kjv)
    {
        _db.StrongEntries.Add(new StrongEntry
        {
            StrongNumber = number,
            Lemma = lemma,
            Transliteration = transliteration,
            Definition = definition,
            KjvDefinition = kjv,
        });
    }
}
