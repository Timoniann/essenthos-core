using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Loading.Links;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Links;

/// <summary>
/// The names of a translation placed on the original's names: by whom the text's verses say a word
/// names, by its letters in any script, and by the spelling the text gives an entity where nothing
/// else in the verse could be meant.
/// </summary>
public sealed class NamePlacementTests
{
    private const int Abraham = 1;
    private const int Isaac = 2;
    private const int Egypt = 3;

    private static readonly string Avraham = NameLists.Skeleton("אברהם", "hbo");
    private static readonly string Yitshaq = NameLists.Skeleton("יצחק", "hbo");
    private static readonly string Mitsrayim = NameLists.Skeleton("מצרים", "hbo");

    [Theory]
    [InlineData("अब्राहम", "hin")]
    [InlineData("ആബ്രഹാം", "mal")]
    [InlineData("ஆபிரகாம்", "tam")]
    [InlineData("إبراهيم", "arb")]
    [InlineData("아브라함이", "kor")]
    [InlineData("Авраамові", "ukr")]
    [InlineData("Abrahams", "deu")]
    public void Reads_the_consonants_of_a_name_in_every_script(string written, string language)
    {
        NameLetters.Likeness(NameLetters.Of(written, language), Avraham, written)
            .Should().BeGreaterThanOrEqualTo(NameLists.LeastLikeness, $"{written} is Abraham");
    }

    [Theory]
    [InlineData("Фарра", "rus")]
    [InlineData("Ѳарра", "chu")]
    public void Reads_a_Cyrillic_f_as_the_t_of_a_Greek_theta(string written, string language)
    {
        NameLetters.Likeness(NameLetters.Of(written, language), NameLists.Skeleton("תרח", "hbo"), written)
            .Should().BeGreaterThanOrEqualTo(NameLists.LeastLikeness, $"{written} is Terah");
    }

    [Fact]
    public void A_script_with_no_letters_we_read_has_none()
    {
        NameLetters.Of("亚伯拉罕", "zho").Should().BeEmpty();
    }

    [Fact]
    public void Places_the_names_of_a_verse_by_their_letters_and_whom_they_name()
    {
        var verse = Verse((1, 1, 1),
            [Word(10, "abraham", "eng", Abraham), Word(11, "begat", "eng"), Word(12, "isaac", "eng", Isaac)],
            [Target(20, 0, Avraham, Abraham), Target(21, 2, Yitshaq, Isaac)], 3);

        var placed = NamePlacement.Place([verse]);

        placed.Select(placing => (placing.Source, placing.Target)).Should().BeEquivalentTo([(10L, 20L), (12L, 21L)]);
        placed.Should().OnlyContain(placing => placing.Signals.HasFlag(NameSignal.Entity) && placing.Signals.HasFlag(NameSignal.Letters));
    }

    [Fact]
    public void Learns_a_spelling_where_a_verse_names_one_entity_and_uses_it_where_two_stand()
    {
        // A script whose letters nothing reads: the spelling learned in the first verse is the only
        // signal besides whom the verses say the words name.
        var alone = Verse((1, 12, 10), [Word(1, "埃及", "zho", Egypt), Word(2, "去", "zho")], [Target(30, 0, Mitsrayim, Egypt)], 2);
        var two = Verse((1, 13, 1),
            [Word(3, "亚伯兰", "zho", Abraham), Word(4, "从", "zho"), Word(5, "埃及", "zho", Egypt)],
            [Target(31, 0, Avraham, Abraham), Target(32, 2, Mitsrayim, Egypt)], 3);

        var placed = NamePlacement.Place([alone, two]);

        placed.Should().ContainSingle(placing => placing.Source == 5 && placing.Target == 32)
            .Which.Signals.Should().Be(NameSignal.Entity | NameSignal.Spelling);
        placed.Should().ContainSingle(placing => placing.Source == 3 && placing.Target == 31)
            .Which.Signals.Should().Be(NameSignal.Entity);
    }

    [Fact]
    public void Pairs_an_entity_named_twice_in_the_order_it_is_named()
    {
        var verse = Verse((1, 22, 1),
            [Word(1, "abraham", "eng", Abraham), Word(2, "said", "eng"), Word(3, "abraham", "eng", Abraham)],
            [Target(10, 1, Avraham, Abraham), Target(11, 4, Avraham, Abraham)], 6);

        var placed = NamePlacement.Place([verse]);

        placed.Select(placing => (placing.Source, placing.Target)).Should().BeEquivalentTo([(1L, 10L), (3L, 11L)]);
    }

    /// <summary>
    /// The mentions another method's links pair are not counted among those the verse still has to pair (PRB-2093). In the
    /// Elizabeth Bible's Leviticus 7:29 a composition links the first «Господу» to the first יְהוָה, and the consensus no longer
    /// says whom that word names: counted against both יְהוָה, the second «Господу» named the entity once against twice and
    /// was refused, and the second יְהוָה was left with no link.
    /// </summary>
    [Fact]
    public void A_mention_another_method_pairs_leaves_the_free_ones_paired_among_themselves()
    {
        var verse = Verse((3, 7, 29),
            [Word(1, "abraham", "eng"), Word(2, "said", "eng"), Word(3, "abraham", "eng", Abraham)],
            [Target(10, 1, Avraham, Abraham), Target(11, 4, Avraham, Abraham)], 6);
        var linked = new LinkedWords(new HashSet<long> { 1 }, new HashSet<long> { 10 }, new HashSet<long> { 1 });

        NamePlacement.Place([verse]).Where(NamePolicy.Default.Places).Should().BeEmpty();
        NamePlacement.Place([verse], linked).Where(NamePolicy.Default.Places)
            .Select(placing => (placing.Source, placing.Target)).Should().Equal((3L, 11L));
    }

    /// <summary>
    /// A translation word linked to a word that names nobody is never placed, but it is still a mention: the other is paired
    /// with the original's mention in its own place, not with the first.
    /// </summary>
    [Fact]
    public void A_word_linked_to_no_name_is_not_placed_and_still_counts_as_a_mention()
    {
        var verse = Verse((1, 22, 1),
            [Word(1, "abraham", "eng", Abraham), Word(2, "said", "eng"), Word(3, "abraham", "eng", Abraham)],
            [Target(10, 1, Avraham, Abraham), Target(11, 4, Avraham, Abraham)], 6);
        var linked = new LinkedWords(new HashSet<long> { 1 }, new HashSet<long>(), new HashSet<long>());

        NamePlacement.Place([verse], linked).Where(NamePolicy.Default.Places)
            .Select(placing => (placing.Source, placing.Target)).Should().Equal((3L, 11L));
    }

    /// <summary>
    /// Where the free mentions stand one against two because a linked word still counts on its side, names-pairs keeps what
    /// counting every mention placed, as before: the Elberfelder's «Joabs Hand» of 2 Samuel 20:10, whose second Joab is
    /// linked to a word that names nobody and whose original's second Joab is linked to another word.
    /// </summary>
    [Fact]
    public void Names_pairs_keeps_what_counting_every_mention_placed_where_the_free_ones_stand_uneven()
    {
        var verse = Verse((10, 20, 10),
            [Word(1, "joab", "eng", Abraham), Word(2, "and", "eng"), Word(3, "joab", "eng", Abraham)],
            [Target(10, 1, Avraham, Abraham), Target(11, 4, Avraham, Abraham)], 6);
        var linked = new LinkedWords(new HashSet<long> { 3 }, new HashSet<long> { 11 }, new HashSet<long>());

        NamePlacement.Place([verse], linked).Where(NamePolicy.Default.Places).Should().BeEmpty();
        Essenthos.Core.Mapping.NamesFirstSource.Kept(NamePlacement.Place([verse], linked), NamePlacement.Place([verse]), NamePolicy.Default)
            .Select(placing => (placing.Source, placing.Target)).Should().Contain((1L, 10L));
    }

    [Fact]
    public void Puts_one_translation_word_on_both_words_of_a_name_the_original_writes_as_two()
    {
        var bethlehem = 7;
        var verse = Verse((8, 1, 1),
            [Word(1, "bethlehem", "eng", bethlehem)],
            [Target(10, 0, NameLists.Skeleton("בית", "hbo"), bethlehem), Target(11, 1, NameLists.Skeleton("לחם", "hbo"), bethlehem)], 2);

        var placed = NamePlacement.Place([verse]);

        placed.Select(placing => placing.Target).Should().BeEquivalentTo([10L, 11L]);
        placed.Should().ContainSingle(placing => placing.Beside);
    }

    [Fact]
    public void A_word_the_verses_say_names_the_people_is_not_put_on_their_father_by_its_letters()
    {
        const int israelites = 8;
        const int jacob = 9;
        var verse = Verse((2, 1, 7),
            [Word(1, "israelites", "eng", israelites)],
            [Target(10, 0, NameLists.Skeleton("בני", "hbo"), israelites, proper: false), Target(11, 1, NameLists.Skeleton("ישראל", "hbo"), jacob)], 2);

        NamePlacement.Place([verse]).Should().BeEmpty("the בְּנֵי the word renders is no name, and יִשְׂרָאֵל is the man");
    }

    [Fact]
    public void A_short_name_is_not_read_off_a_capitalised_word_the_text_also_writes_in_lower_case()
    {
        var jesus = 10;
        var verse = Verse((44, 9, 20),
            [new NameSourceWord(1, "son", NameLetters.Of("son", "eng"), "son", new HashSet<int>(), Marked: true, Named: false)],
            [Target(10, 0, NameLists.Skeleton("Ἰησοῦν"), jesus)], 1);

        NamePlacement.Place([verse]).Should().BeEmpty("Ἰησοῦν is SN, and so is Son");
    }

    private const int Rahab = 11;

    private static readonly string Rhb = NameLists.Skeleton("רהב", "hbo");

    /// <summary>
    /// Isaiah 30:7 as BHSA names it since FTR-1752: מִצְרַיִם names Egypt, and רַהַב names the creature Rahab and, below it,
    /// Egypt, in a verse of fourteen words; the translation's words stand where they are given.
    /// </summary>
    private static NameVerse Isaiah307(params NameSourceWord[] source) =>
        Verse((23, 30, 7), source,
            [
                new NameTargetWord(20, 1, Mitsrayim, new HashSet<int> { Egypt }, EntityKind.Place, Mitsrayim),
                new NameTargetWord(21, 10, Rhb, new HashSet<int> { Egypt }, EntityKind.Place, Rhb, Given: new HashSet<int> { Rahab }),
            ], 14);

    private static NameSourceWord At(long id, string surface, string language, params int[] entities) => Word(id, surface, language, entities);

    private static IEnumerable<NameSourceWord> Filler(long first, int count) =>
        Enumerable.Range(0, count).Select(at => new NameSourceWord(first + at, "x", [], "x", new HashSet<int>(), Marked: false));

    [Theory]
    [InlineData("eng")]
    [InlineData("ben")]
    public void A_word_giving_a_creatures_name_to_a_land_is_no_second_mention_of_the_land(string language)
    {
        // OHCB, OTTLEY and the IRV: the verses say the Egypt word names Egypt; the Rahab word is read by its letters.
        var verse = Isaiah307([At(1, "Masar", "eng", Egypt), .. Filler(2, 8), new NameSourceWord(10, "Rahab", NameLetters.Of("Rahab", "eng"), "rahab", new HashSet<int>(), Marked: true, Named: true), At(11, "x", "eng")]);

        var placed = NamePlacement.Place([verse]).Where(NamePolicy.Default.For(language).Places).ToList();

        placed.Select(placing => (placing.Source, placing.Target)).Should().BeEquivalentTo([(1L, 20L), (10L, 21L)],
            "Egypt is named once by name, and Rahab is the creature's name given to it");
    }

    [Fact]
    public void A_translation_word_its_verses_say_names_the_land_goes_to_the_word_giving_it_the_creatures_name_where_it_stands()
    {
        // The Chinese Union: its 拉哈伯 is read as Rahab-2, folded into Egypt; nothing reads its letters.
        var verse = Isaiah307([At(1, "埃及的", "zho"), .. Filler(2, 8), At(10, "拉哈伯", "zho", Egypt) with { Folded = true }, At(11, "x", "zho")]);

        var placed = NamePlacement.Place([verse]).Where(NamePolicy.Default.Places).ToList();

        placed.Select(placing => (placing.Source, placing.Target)).Should().Equal([(10L, 21L)]);
    }

    [Fact]
    public void A_land_named_more_often_in_the_translation_still_leaves_only_its_own_mentions_unplaced()
    {
        // The Korean: 애굽 twice, and 라합 read as Egypt. Which 애굽 is מִצְרַיִם is not given; Rahab still is.
        var verse = Isaiah307([At(1, "애굽의", "kor", Egypt), .. Filler(2, 5), At(7, "애굽을", "kor", Egypt), .. Filler(8, 2),
            At(10, "라합이라", "kor", Egypt), At(11, "x", "kor")]);

        var placed = NamePlacement.Place([verse]).Where(NamePolicy.Default.For("kor").Places).ToList();

        placed.Select(placing => (placing.Source, placing.Target)).Should().Equal([(10L, 21L)]);
    }

    [Fact]
    public void A_word_its_verses_say_names_the_land_by_the_lands_own_name_is_not_given_the_creatures()
    {
        // The Elberfelder: Ägypten twice, the second rendering "her", and the only one its verses say names Egypt; it prints
        // Rahab as Großtuer.
        var verse = Isaiah307([.. Filler(1, 6), At(7, "Ägypten", "deu"), .. Filler(8, 4), At(12, "Ägypten", "deu", Egypt), At(13, "großtuer", "deu")]);

        NamePlacement.Place([verse]).Should().NotContain(placing => placing.Target == 21,
            "the second Ägypten names Egypt by its own name, not by Rahab's");
    }

    [Fact]
    public void Families_join_an_entity_and_its_other_name()
    {
        var families = new NameFamilies([(5, 9)]);

        families.Of(9).Should().Be(families.Of(5));
        families.Of(6).Should().Be(6);
    }

    private static NameVerse Verse(
        (int, int, int) address, IReadOnlyList<NameSourceWord> source, IReadOnlyList<NameTargetWord> targets, int length) =>
        new(address, source, targets, length);

    private static NameSourceWord Word(long id, string surface, string language, params int[] entities) =>
        new(id, surface, NameLetters.Of(surface, language), NameLetters.Form(surface, language), entities.ToHashSet(),
            Marked: entities.Length > 0, Named: entities.Length > 0);

    private static NameTargetWord Target(long id, int index, string letters, int entity, bool proper = true) =>
        new(id, index, letters, new HashSet<int> { entity }, EntityKind.Person, letters, proper);
}
