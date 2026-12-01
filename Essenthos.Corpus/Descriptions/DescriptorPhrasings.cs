using Essenthos.Core.Corpus;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;

namespace Essenthos.Core.Descriptions;

/// <summary>
/// How one relation reads in one language: what comes before the target's name, the case the name
/// goes in, and what comes after it.
/// </summary>
/// <remarks>
/// Three fields and not a format string, because the name is a link and the pieces on either side
/// of it are not. A template with a hole in it would have to be split again by whoever renders it,
/// and splitting a sentence to find a link is what this whole layer exists to stop.
/// </remarks>
internal sealed record Phrasing(string Before, string Case, string After = "");

internal static partial class DescriptorPhrasings
{
    /// <summary>
    /// The Ukrainian preposition that has to agree with the word after it.
    ///
    /// <para>
    /// §11 of the orthography decides one direction and only one: <em>у</em> stands before a word
    /// beginning with <em>в</em> or <em>ф</em>, whatever the word before it ended in. So
    /// <em>місто в Вавилоні</em> is wrong and <em>місто у Вавилоні</em> is right, and 32 of the
    /// corpus's locatives are that.
    /// </para>
    ///
    /// <para>
    /// The other direction is deliberately left alone. A consonant before a vowel — <em>жив у
    /// Авані</em> — is not one of the cases §11 settles, both are written, and changing it would be
    /// taste rather than orthography.
    /// </para>
    ///
    /// <para>
    /// It cannot live in the table beside the phrase, because the right word depends on the name
    /// that follows and a phrasing is written before the name is known.
    /// </para>
    /// </summary>
    public static string AgreeWithWhatFollows(string before, string next)
    {
        var first = next.AsSpan().TrimStart();
        if (first.IsEmpty || (first[0] != 'в' && first[0] != 'В'
            && first[0] != 'ф' && first[0] != 'Ф'))
        {
            return before;
        }

        var lead = before.AsSpan().TrimEnd();
        return lead.Length > 1 && lead[^1] == 'в' && char.IsWhiteSpace(lead[^2])
            ? string.Concat(before.AsSpan(0, lead.Length - 1), "у", before.AsSpan(lead.Length))
            : before;
    }
}

/// <summary>
/// What each relation says, in each language the encyclopedia speaks.
///
/// A relation is in the vocabulary only if it has a phrasing here, and the test over this asserts
/// exactly that: the loader refuses a relation that is not in <see cref="DescriptorRelations"/>, and
/// nothing may be in <see cref="DescriptorRelations"/> that a language it claims to speak cannot
/// say. The alternative is a reader meeting <c>father-in-law-of</c> on a page.
///
/// <para>
/// **The tables are the languages the interface is written in**, which the owner settled as
/// English, Ukrainian, German, Spanish and Portuguese. Russian had a table before that and no longer does: the
/// client carries no Russian catalogue, so a Russian line had nothing around it to be read in,
/// and a phrasing table for a language the product does not offer is a sentence nobody can reach.
/// The Russian forms in <see cref="Database.Entities.EntityNameForm"/> are left where they are —
/// they cost nothing to keep and a table is cheap to write again — but nothing renders them.
/// </para>
///
/// <para>
/// **A language with no table here is answered in English, and the answer says so.**
/// <see cref="Spoken"/> is where that is decided, and it is what <c>descriptor.language</c>
/// carries, so a client never puts one language's grammar around another language's name.
/// </para>
///
/// <para>
/// **The four clauses a place page is made of ask for the locative, and no genitive stands in.**
/// <c>lived-in</c>, <c>buried-in</c>, <c>city-in</c> and <c>mountain-in</c> put their target in it
/// in Ukrainian — <em>жив у Вифлеємі</em>, not <em>жив у Вифлеєма</em> — so each phrasing asks for
/// the case its own phrase puts the name in rather than for the genitive the other fifty-three
/// take. <c>gate-of</c> is the near miss: it names a place and still takes the genitive, because
/// <em>брама Єрусалима</em> says whose the gate is rather than where it stands. <c>lived-in</c> was
/// phrased around the gap once, as <em>мешканець Вифлеєма</em>, while nothing produced a locative;
/// that says something else — an inhabitant rather than someone who lived there — and it is no
/// longer needed.
///
/// A form the generation pass has not produced falls back to the English name and never to another
/// case: <em>жив у Hebron</em> is visibly a gap, and <em>жив у Хеврона</em> would read as Ukrainian
/// and be wrong.
/// </para>
/// </summary>
internal static partial class DescriptorPhrasings
{
    public const string English = "eng";

    public const string Ukrainian = "ukr";

    public const string German = "deu";

    public const string Spanish = "spa";

    public const string Portuguese = "por";

    /// <summary>What separates two clauses of one description, in every language carried.</summary>
    public const string Separator = ", ";

    private const string Nominative = GrammaticalCases.Nominative;

    private const string Genitive = GrammaticalCases.Genitive;

    private const string Locative = GrammaticalCases.Locative;

    /// <summary>
    /// Which language a description is actually rendered in, given the one asked for. Asking for
    /// nothing is not asking for a language, and asking for one the encyclopedia does not speak is
    /// answered in English rather than refused.
    ///
    /// <para>
    /// **This, and not the parameter, is what the answer reports.** A client that is told the
    /// language it asked for and handed the language it got puts Ukrainian grammar around an English
    /// name and prints <em>син Reuel</em> — the sentence the fallback exists to prevent. So the
    /// fallback is decided in one place and travels on the wire.
    /// </para>
    /// </summary>
    public static string Spoken(string? asked)
    {
        var wanted = string.IsNullOrWhiteSpace(asked) ? English : asked.Trim();
        return ByLanguage.ContainsKey(wanted) ? wanted : English;
    }

    public static IReadOnlyDictionary<string, Phrasing>? For(string? language) =>
        language is { Length: > 0 } && ByLanguage.TryGetValue(language, out var phrasings)
            ? phrasings
            : null;

    public static IEnumerable<string> Languages => ByLanguage.Keys;

    /// <summary>
    /// A half-sibling said by the parent the two share, in a language that has a word for each:
    /// Ukrainian <em>єдинокровний брат</em> by the father, <em>єдиноутробний брат</em> by the mother.
    /// Null where the language says it one way whichever parent it is — <em>Halbbruder</em>,
    /// <em>medio hermano</em> — or the relation is not a half-sibling's, and the table's own phrasing
    /// stands; it is the one for a pair whose shared parent is not known.
    /// </summary>
    /// <param name="parent">One of <see cref="SharedParents"/>'s <c>Father</c> or <c>Mother</c>.</param>
    public static Phrasing? ByTheSharedParent(string? language, string relation, string? parent) =>
        language is not null && parent is not null
                             && HalfSiblings.TryGetValue((language, relation, parent), out var phrasing)
            ? phrasing
            : null;

    private static readonly IReadOnlyDictionary<(string Language, string Relation, string Parent), Phrasing> HalfSiblings =
        new Dictionary<(string, string, string), Phrasing>
        {
            [(Ukrainian, DescriptorRelations.HalfBrotherOf, SharedParents.Father)] = new("єдинокровний брат ", Genitive),
            [(Ukrainian, DescriptorRelations.HalfSisterOf, SharedParents.Father)] = new("єдинокровна сестра ", Genitive),
            [(Ukrainian, DescriptorRelations.HalfBrotherOf, SharedParents.Mother)] = new("єдиноутробний брат ", Genitive),
            [(Ukrainian, DescriptorRelations.HalfSisterOf, SharedParents.Mother)] = new("єдиноутробна сестра ", Genitive),
        };

    /// <summary>
    /// A brother- or sister-in-law said by the marriage the tie runs through, in a language that has
    /// a word for each side: Ukrainian <em>шурин</em> for a wife's brother, <em>дівер</em> for a
    /// husband's, <em>зовиця</em> for a husband's sister. Null where the side is not known or the
    /// language says it one way either side — <em>Schwager</em>, <em>cuñado</em>, and Ukrainian
    /// <em>своячка</em> for a wife's sister — and the table's own phrasing stands.
    /// </summary>
    /// <param name="spouse">One of <see cref="InLaws"/>'s <c>Wife</c> or <c>Husband</c>.</param>
    public static Phrasing? ByTheSpouse(string? language, string relation, string? spouse) =>
        language is not null && spouse is not null
                             && SiblingsInLaw.TryGetValue((language, relation, spouse), out var phrasing)
            ? phrasing
            : null;

    private static readonly IReadOnlyDictionary<(string Language, string Relation, string Spouse), Phrasing> SiblingsInLaw =
        new Dictionary<(string, string, string), Phrasing>
        {
            [(Ukrainian, DescriptorRelations.BrotherInLawOf, InLaws.Wife)] = new("шурин ", Genitive),
            [(Ukrainian, DescriptorRelations.BrotherInLawOf, InLaws.Husband)] = new("дівер ", Genitive),
            [(Ukrainian, DescriptorRelations.SisterInLawOf, InLaws.Husband)] = new("зовиця ", Genitive),
        };


    /// <summary>
    /// English, which needs no form but the name as it stands — and, because of that, no possessive
    /// either. <em>father-in-law of Moses</em> rather than <em>Moses' father-in-law</em>: the second
    /// reads better and puts an apostrophe inside the link, which makes the name a thing the client
    /// has to take apart again.
    /// </summary>
    private static IReadOnlyDictionary<string, Phrasing> Eng { get; } =
        new Dictionary<string, Phrasing>(StringComparer.Ordinal)
        {
            [DescriptorRelations.SonOf] = new("son of ", Nominative),
            [DescriptorRelations.DaughterOf] = new("daughter of ", Nominative),
            [DescriptorRelations.FatherOf] = new("father of ", Nominative),
            [DescriptorRelations.MotherOf] = new("mother of ", Nominative),
            [DescriptorRelations.AdoptiveMotherOf] = new("adoptive mother of ", Nominative),
            [DescriptorRelations.BrotherOf] = new("brother of ", Nominative),
            [DescriptorRelations.SisterOf] = new("sister of ", Nominative),
            [DescriptorRelations.HusbandOf] = new("husband of ", Nominative),
            [DescriptorRelations.WifeOf] = new("wife of ", Nominative),
            [DescriptorRelations.HalfBrotherOf] = new("half-brother of ", Nominative),
            [DescriptorRelations.HalfSisterOf] = new("half-sister of ", Nominative),
            [DescriptorRelations.GrandfatherOf] = new("grandfather of ", Nominative),
            [DescriptorRelations.GrandmotherOf] = new("grandmother of ", Nominative),
            [DescriptorRelations.GrandsonOf] = new("grandson of ", Nominative),
            [DescriptorRelations.GranddaughterOf] = new("granddaughter of ", Nominative),
            [DescriptorRelations.UncleOf] = new("uncle of ", Nominative),
            [DescriptorRelations.AuntOf] = new("aunt of ", Nominative),
            [DescriptorRelations.NephewOf] = new("nephew of ", Nominative),
            [DescriptorRelations.NieceOf] = new("niece of ", Nominative),
            [DescriptorRelations.AncestorOf] = new("ancestor of ", Nominative),
            [DescriptorRelations.DescendantOf] = new("descendant of ", Nominative),
            [DescriptorRelations.FatherInLawOf] = new("father-in-law of ", Nominative),
            [DescriptorRelations.MotherInLawOf] = new("mother-in-law of ", Nominative),
            [DescriptorRelations.SonInLawOf] = new("son-in-law of ", Nominative),
            [DescriptorRelations.DaughterInLawOf] = new("daughter-in-law of ", Nominative),
            [DescriptorRelations.BrotherInLawOf] = new("brother-in-law of ", Nominative),
            [DescriptorRelations.SisterInLawOf] = new("sister-in-law of ", Nominative),
            [DescriptorRelations.ConcubineOf] = new("concubine of ", Nominative),
            [DescriptorRelations.CousinOf] = new("cousin of ", Nominative),
            [DescriptorRelations.KingOf] = new("king of ", Nominative),
            [DescriptorRelations.QueenOf] = new("queen of ", Nominative),
            [DescriptorRelations.ProphetTo] = new("prophet to ", Nominative),
            [DescriptorRelations.PriestOf] = new("priest of ", Nominative),
            [DescriptorRelations.JudgeOf] = new("judge of ", Nominative),
            [DescriptorRelations.LeaderOf] = new("leader of ", Nominative),
            [DescriptorRelations.HighPriestOf] = new("high priest of ", Nominative),
            [DescriptorRelations.CommanderOf] = new("commander of ", Nominative),
            [DescriptorRelations.GovernorOf] = new("governor of ", Nominative),
            [DescriptorRelations.TetrarchOf] = new("tetrarch of ", Nominative),
            [DescriptorRelations.ServantOf] = new("servant of ", Nominative),
            [DescriptorRelations.MasterOf] = new("master of ", Nominative),
            [DescriptorRelations.DiscipleOf] = new("disciple of ", Nominative),
            [DescriptorRelations.ApostleOf] = new("apostle of ", Nominative),
            [DescriptorRelations.ScribeOf] = new("scribe of ", Nominative),
            [DescriptorRelations.CompanionOf] = new("companion of ", Nominative),
            [DescriptorRelations.TeacherOf] = new("teacher of ", Nominative),
            [DescriptorRelations.MemberOf] = new("one of ", Nominative),
            [DescriptorRelations.AllyOf] = new("ally of ", Nominative),
            [DescriptorRelations.FounderOf] = new("founder of ", Nominative),
            [DescriptorRelations.KilledBy] = new("killed by ", Nominative),
            [DescriptorRelations.KillerOf] = new("killer of ", Nominative),
            [DescriptorRelations.StruckBy] = new("struck by ", Nominative),
            [DescriptorRelations.RapedBy] = new("raped by ", Nominative),
            [DescriptorRelations.RaperOf] = new("raped ", Nominative),
            [DescriptorRelations.SupporterOf] = new("supporter of ", Nominative),
            [DescriptorRelations.SupportedBy] = new("supported by ", Nominative),
            [DescriptorRelations.CreatorOf] = new("creator of ", Nominative),
            [DescriptorRelations.CreatedBy] = new("created by ", Nominative),
            [DescriptorRelations.HeirOf] = new("heir of ", Nominative),
            [DescriptorRelations.InheritedBy] = new("whose heir was ", Nominative),
            [DescriptorRelations.ExilerOf] = new("carried into exile ", Nominative),
            [DescriptorRelations.ExiledBy] = new("carried into exile by ", Nominative),
            [DescriptorRelations.AngelOf] = new("angel of ", Nominative),
            [DescriptorRelations.BearsTitle] = new(string.Empty, Nominative),
            [DescriptorRelations.GodOf] = new("God of ", Nominative),
            [DescriptorRelations.ChosenInPlaceOf] = new("chosen in place of ", Nominative),
            [DescriptorRelations.OfTribe] = new("of the tribe of ", Nominative),
            [DescriptorRelations.OfPeople] = new("one of the ", Nominative),
            [DescriptorRelations.FromPlace] = new("from ", Nominative),
            [DescriptorRelations.LivedIn] = new("lived in ", Nominative),
            [DescriptorRelations.BuriedIn] = new("buried in ", Nominative),
            [DescriptorRelations.DescendantsOf] = new("descendants of ", Nominative),
            [DescriptorRelations.CityIn] = new("a city in ", Nominative),
            [DescriptorRelations.RegionOf] = new("a region of ", Nominative),
            [DescriptorRelations.RiverOf] = new("a river of ", Nominative),
            [DescriptorRelations.MountainIn] = new("a mountain in ", Nominative),
            [DescriptorRelations.GateOf] = new("a gate of ", Nominative),
            [DescriptorRelations.Near] = new("near ", Nominative),
        };

    /// <summary>
    /// Ukrainian, which is the language this whole layer was asked for in: <em>тесть Мойсея</em>,
    /// not <em>тесть Мойсей</em>, and <em>нащадки Моава</em> with Moab a link.
    /// </summary>
    private static IReadOnlyDictionary<string, Phrasing> Ukr { get; } =
        new Dictionary<string, Phrasing>(StringComparer.Ordinal)
        {
            [DescriptorRelations.SonOf] = new("син ", Genitive),
            [DescriptorRelations.DaughterOf] = new("дочка ", Genitive),
            [DescriptorRelations.FatherOf] = new("батько ", Genitive),
            [DescriptorRelations.MotherOf] = new("мати ", Genitive),
            [DescriptorRelations.AdoptiveMotherOf] = new("названа мати ", Genitive),
            [DescriptorRelations.BrotherOf] = new("брат ", Genitive),
            [DescriptorRelations.SisterOf] = new("сестра ", Genitive),
            [DescriptorRelations.HusbandOf] = new("чоловік ", Genitive),
            [DescriptorRelations.WifeOf] = new("дружина ", Genitive),
            [DescriptorRelations.HalfBrotherOf] = new("неповнорідний брат ", Genitive),
            [DescriptorRelations.HalfSisterOf] = new("неповнорідна сестра ", Genitive),
            [DescriptorRelations.GrandfatherOf] = new("дід ", Genitive),
            [DescriptorRelations.GrandmotherOf] = new("бабуся ", Genitive),
            [DescriptorRelations.GrandsonOf] = new("онук ", Genitive),
            [DescriptorRelations.GranddaughterOf] = new("онука ", Genitive),
            [DescriptorRelations.UncleOf] = new("дядько ", Genitive),
            [DescriptorRelations.AuntOf] = new("тітка ", Genitive),
            [DescriptorRelations.NephewOf] = new("племінник ", Genitive),
            [DescriptorRelations.NieceOf] = new("племінниця ", Genitive),
            [DescriptorRelations.AncestorOf] = new("предок ", Genitive),
            [DescriptorRelations.DescendantOf] = new("нащадок ", Genitive),
            [DescriptorRelations.FatherInLawOf] = new("тесть ", Genitive),
            [DescriptorRelations.MotherInLawOf] = new("теща ", Genitive),
            [DescriptorRelations.SonInLawOf] = new("зять ", Genitive),
            [DescriptorRelations.DaughterInLawOf] = new("невістка ", Genitive),

            // Свояк and своячка are the members of the sibling-in-law set that do not say which
            // side of the marriage the tie runs through; шурин and дівер both do, and are said
            // where the line can tell the side (ByTheSpouse).
            [DescriptorRelations.BrotherInLawOf] = new("свояк ", Genitive),
            [DescriptorRelations.SisterInLawOf] = new("своячка ", Genitive),
            [DescriptorRelations.ConcubineOf] = new("наложниця ", Genitive),
            [DescriptorRelations.CousinOf] = new("двоюрідний родич ", Genitive),
            [DescriptorRelations.KingOf] = new("цар ", Genitive),
            [DescriptorRelations.QueenOf] = new("цариця ", Genitive),
            [DescriptorRelations.ProphetTo] = new("пророк ", Genitive),
            [DescriptorRelations.PriestOf] = new("священник ", Genitive),
            [DescriptorRelations.JudgeOf] = new("суддя ", Genitive),
            [DescriptorRelations.LeaderOf] = new("вождь ", Genitive),
            [DescriptorRelations.HighPriestOf] = new("первосвященник ", Genitive),
            [DescriptorRelations.CommanderOf] = new("воєначальник ", Genitive),
            [DescriptorRelations.GovernorOf] = new("намісник ", Genitive),
            [DescriptorRelations.TetrarchOf] = new("тетрарх ", Genitive),
            [DescriptorRelations.ServantOf] = new("слуга ", Genitive),
            [DescriptorRelations.MasterOf] = new("господар ", Genitive),
            [DescriptorRelations.DiscipleOf] = new("учень ", Genitive),
            [DescriptorRelations.ApostleOf] = new("апостол ", Genitive),
            [DescriptorRelations.ScribeOf] = new("писар ", Genitive),
            [DescriptorRelations.CompanionOf] = new("товариш ", Genitive),
            [DescriptorRelations.TeacherOf] = new("учитель ", Genitive),
            [DescriptorRelations.MemberOf] = new("один із ", Genitive),
            [DescriptorRelations.AllyOf] = new("союзник ", Genitive),
            [DescriptorRelations.FounderOf] = new("засновник ", Genitive),

            // "Загинув від руки X" rather than the instrumental "убитий X" the phrase would
            // otherwise want: the instrumental is a case no pass has produced a form in, and a
            // clause asking for one would render the English name for every entity in the corpus.
            [DescriptorRelations.KilledBy] = new("загинув від руки ", Genitive),
            [DescriptorRelations.KillerOf] = new("вбивця ", Genitive),

            // Said only of a people, so the verb is plural: "постраждали від руки Юди".
            [DescriptorRelations.StruckBy] = new("постраждали від руки ", Genitive),
            [DescriptorRelations.RapedBy] = new("зазнала насильства від ", Genitive),
            [DescriptorRelations.RaperOf] = new("насильник ", Genitive),
            [DescriptorRelations.SupporterOf] = new("покровитель ", Genitive),
            [DescriptorRelations.SupportedBy] = new("мав підтримку від ", Genitive),
            [DescriptorRelations.CreatorOf] = new("творець ", Genitive),
            [DescriptorRelations.CreatedBy] = new("творіння ", Genitive),
            [DescriptorRelations.HeirOf] = new("спадкоємець ", Genitive),

            // "Аврам, чий спадкоємець — Еліезер": a dash and the nominative, because the direct
            // phrasing wants the instrumental, a case no pass has produced a form in.
            [DescriptorRelations.InheritedBy] = new("чий спадкоємець — ", Nominative),
            [DescriptorRelations.ExilerOf] = new("полонитель ", Genitive),
            [DescriptorRelations.ExiledBy] = new("у полоні в ", Genitive),
            [DescriptorRelations.AngelOf] = new("ангел ", Genitive),
            [DescriptorRelations.BearsTitle] = new(string.Empty, Nominative),
            [DescriptorRelations.GodOf] = new("Бог ", Genitive),
            [DescriptorRelations.ChosenInPlaceOf] = new("обраний замість ", Genitive),
            [DescriptorRelations.OfTribe] = new("з коліна ", Genitive),
            [DescriptorRelations.OfPeople] = new("з народу ", Genitive),
            [DescriptorRelations.FromPlace] = new("з ", Genitive),
            [DescriptorRelations.LivedIn] = new("жив у ", Locative),
            [DescriptorRelations.BuriedIn] = new("похований у ", Locative),
            [DescriptorRelations.DescendantsOf] = new("нащадки ", Genitive),
            [DescriptorRelations.CityIn] = new("місто в ", Locative),
            [DescriptorRelations.RegionOf] = new("область ", Genitive),
            [DescriptorRelations.RiverOf] = new("річка ", Genitive),
            [DescriptorRelations.MountainIn] = new("гора в ", Locative),
            [DescriptorRelations.GateOf] = new("брама ", Genitive),
            [DescriptorRelations.Near] = new("біля ", Genitive),
        };

    /// <summary>
    /// German, whose genitive is the one thing about it that is regular here: a Biblical name takes
    /// <em>-s</em> and stands without an article — <em>Sohn Aarons</em>, <em>Knecht Gottes</em> —
    /// which is the form <c>deu</c> already holds beside the nominative.
    ///
    /// <para>
    /// Where the German phrase does not want a genitive it asks for the nominative rather than
    /// bending the sentence to use one. <em>vom Stamm Levi</em> names the tribe plainly and
    /// <em>vom Stamm Levis</em> would be wrong. A place after a preposition is the dative, which
    /// the pass produced as the locative where the name is not bare — <em>im alten Teich</em> — and
    /// which for a proper name is the nominative unchanged, so <em>begraben in Hebron</em> falls
    /// back to it (<see cref="Say"/>). The two homicide clauses lean on that twice more: the agent of a
    /// passive takes <em>von</em> and the dative, and the object of <em>töten</em> takes an
    /// accusative, and a proper name marks neither.
    /// </para>
    /// </summary>
    private static IReadOnlyDictionary<string, Phrasing> Deu { get; } =
        new Dictionary<string, Phrasing>(StringComparer.Ordinal)
        {
            [DescriptorRelations.SonOf] = new("Sohn ", Genitive),
            [DescriptorRelations.DaughterOf] = new("Tochter ", Genitive),
            [DescriptorRelations.FatherOf] = new("Vater ", Genitive),
            [DescriptorRelations.MotherOf] = new("Mutter ", Genitive),
            [DescriptorRelations.AdoptiveMotherOf] = new("Adoptivmutter ", Genitive),
            [DescriptorRelations.BrotherOf] = new("Bruder ", Genitive),
            [DescriptorRelations.SisterOf] = new("Schwester ", Genitive),
            [DescriptorRelations.HusbandOf] = new("Mann ", Genitive),
            [DescriptorRelations.WifeOf] = new("Frau ", Genitive),
            [DescriptorRelations.HalfBrotherOf] = new("Halbbruder ", Genitive),
            [DescriptorRelations.HalfSisterOf] = new("Halbschwester ", Genitive),
            [DescriptorRelations.GrandfatherOf] = new("Großvater ", Genitive),
            [DescriptorRelations.GrandmotherOf] = new("Großmutter ", Genitive),
            [DescriptorRelations.GrandsonOf] = new("Enkel ", Genitive),
            [DescriptorRelations.GranddaughterOf] = new("Enkelin ", Genitive),
            [DescriptorRelations.UncleOf] = new("Onkel ", Genitive),
            [DescriptorRelations.AuntOf] = new("Tante ", Genitive),
            [DescriptorRelations.NephewOf] = new("Neffe ", Genitive),
            [DescriptorRelations.NieceOf] = new("Nichte ", Genitive),
            [DescriptorRelations.AncestorOf] = new("Vorfahr ", Genitive),
            [DescriptorRelations.DescendantOf] = new("Nachkomme ", Genitive),
            [DescriptorRelations.FatherInLawOf] = new("Schwiegervater ", Genitive),
            [DescriptorRelations.MotherInLawOf] = new("Schwiegermutter ", Genitive),
            [DescriptorRelations.SonInLawOf] = new("Schwiegersohn ", Genitive),
            [DescriptorRelations.DaughterInLawOf] = new("Schwiegertochter ", Genitive),

            // Schwager and Schwägerin keep the same silence the Ukrainian pair does: they say a
            // marriage stands between the two and not which side of it the tie runs through, which
            // is all the claim says.
            [DescriptorRelations.BrotherInLawOf] = new("Schwager ", Genitive),
            [DescriptorRelations.SisterInLawOf] = new("Schwägerin ", Genitive),
            [DescriptorRelations.ConcubineOf] = new("Nebenfrau ", Genitive),
            [DescriptorRelations.CousinOf] = new("Vetter ", Genitive),
            [DescriptorRelations.KingOf] = new("König ", Genitive),
            [DescriptorRelations.QueenOf] = new("Königin ", Genitive),
            [DescriptorRelations.ProphetTo] = new("Prophet ", Genitive),
            [DescriptorRelations.PriestOf] = new("Priester ", Genitive),
            [DescriptorRelations.JudgeOf] = new("Richter ", Genitive),
            [DescriptorRelations.LeaderOf] = new("Anführer ", Genitive),
            [DescriptorRelations.HighPriestOf] = new("Hoherpriester ", Genitive),
            [DescriptorRelations.CommanderOf] = new("Feldhauptmann ", Genitive),
            [DescriptorRelations.GovernorOf] = new("Statthalter ", Genitive),
            [DescriptorRelations.TetrarchOf] = new("Tetrarch ", Genitive),
            [DescriptorRelations.ServantOf] = new("Knecht ", Genitive),
            [DescriptorRelations.MasterOf] = new("Herr ", Genitive),
            [DescriptorRelations.DiscipleOf] = new("Jünger ", Genitive),
            [DescriptorRelations.ApostleOf] = new("Apostel ", Genitive),
            [DescriptorRelations.ScribeOf] = new("Schreiber ", Genitive),
            [DescriptorRelations.CompanionOf] = new("Gefährte ", Genitive),
            [DescriptorRelations.TeacherOf] = new("Lehrer ", Genitive),
            [DescriptorRelations.MemberOf] = new("einer ", Genitive),
            [DescriptorRelations.AllyOf] = new("Verbündeter ", Genitive),
            [DescriptorRelations.FounderOf] = new("Gründer ", Genitive),

            // Neither homicide clause calls the killing a crime, because the relation does not:
            // Mörder would convict David of Goliath. The plain verb states what happened and
            // leaves the rest to the verse the clause carries.
            [DescriptorRelations.KilledBy] = new("getötet von ", Nominative),
            [DescriptorRelations.KillerOf] = new("tötete ", Nominative),
            [DescriptorRelations.StruckBy] = new("geschlagen von ", Nominative),
            [DescriptorRelations.RapedBy] = new("vergewaltigt von ", Nominative),
            [DescriptorRelations.RaperOf] = new("vergewaltigte ", Nominative),
            [DescriptorRelations.SupporterOf] = new("Förderer ", Genitive),
            [DescriptorRelations.SupportedBy] = new("unterstützt von ", Nominative),
            [DescriptorRelations.CreatorOf] = new("Schöpfer ", Genitive),
            [DescriptorRelations.CreatedBy] = new("geschaffen von ", Nominative),
            [DescriptorRelations.HeirOf] = new("Erbe ", Genitive),
            [DescriptorRelations.InheritedBy] = new("dessen Erbe war ", Nominative),
            [DescriptorRelations.ExilerOf] = new("führte in die Verbannung ", Nominative),
            [DescriptorRelations.ExiledBy] = new("in die Verbannung geführt von ", Nominative),
            [DescriptorRelations.AngelOf] = new("Engel ", Genitive),
            [DescriptorRelations.BearsTitle] = new(string.Empty, Nominative),
            [DescriptorRelations.GodOf] = new("Gott ", Genitive),
            [DescriptorRelations.ChosenInPlaceOf] = new("erwählt an Stelle von ", Nominative),
            [DescriptorRelations.OfTribe] = new("vom Stamm ", Nominative),
            [DescriptorRelations.OfPeople] = new("aus dem Volk der ", Nominative),
            [DescriptorRelations.FromPlace] = new("aus ", Locative),
            [DescriptorRelations.LivedIn] = new("wohnte in ", Locative),
            [DescriptorRelations.BuriedIn] = new("begraben in ", Locative),
            [DescriptorRelations.DescendantsOf] = new("Nachkommen ", Genitive),
            [DescriptorRelations.CityIn] = new("eine Stadt in ", Locative),
            [DescriptorRelations.RegionOf] = new("eine Landschaft in ", Locative),
            [DescriptorRelations.RiverOf] = new("ein Fluss in ", Locative),
            [DescriptorRelations.MountainIn] = new("ein Berg in ", Locative),
            [DescriptorRelations.GateOf] = new("ein Tor ", Genitive),
            [DescriptorRelations.Near] = new("bei ", Locative),
        };

    /// <summary>
    /// Spanish, which inflects a name for nothing and says <em>de</em>. Every phrasing takes the
    /// nominative, and <c>spa</c> is asked for that one form for the same reason.
    ///
    /// <para>
    /// <c>killer-of</c> is the one clause that does not say <em>de</em>. Spanish has no neutral
    /// agent noun for it — <em>matador</em> belongs to a bullring and <em>asesino</em> convicts —
    /// so it is the verb, and the verb takes the personal <em>a</em>: <em>dio muerte a Goliat</em>.
    /// </para>
    /// </summary>
    private static IReadOnlyDictionary<string, Phrasing> Spa { get; } =
        new Dictionary<string, Phrasing>(StringComparer.Ordinal)
        {
            [DescriptorRelations.SonOf] = new("hijo de ", Nominative),
            [DescriptorRelations.DaughterOf] = new("hija de ", Nominative),
            [DescriptorRelations.FatherOf] = new("padre de ", Nominative),
            [DescriptorRelations.MotherOf] = new("madre de ", Nominative),
            [DescriptorRelations.AdoptiveMotherOf] = new("madre adoptiva de ", Nominative),
            [DescriptorRelations.BrotherOf] = new("hermano de ", Nominative),
            [DescriptorRelations.SisterOf] = new("hermana de ", Nominative),
            [DescriptorRelations.HusbandOf] = new("marido de ", Nominative),
            [DescriptorRelations.WifeOf] = new("mujer de ", Nominative),
            [DescriptorRelations.HalfBrotherOf] = new("medio hermano de ", Nominative),
            [DescriptorRelations.HalfSisterOf] = new("media hermana de ", Nominative),
            [DescriptorRelations.GrandfatherOf] = new("abuelo de ", Nominative),
            [DescriptorRelations.GrandmotherOf] = new("abuela de ", Nominative),
            [DescriptorRelations.GrandsonOf] = new("nieto de ", Nominative),
            [DescriptorRelations.GranddaughterOf] = new("nieta de ", Nominative),
            [DescriptorRelations.UncleOf] = new("tío de ", Nominative),
            [DescriptorRelations.AuntOf] = new("tía de ", Nominative),
            [DescriptorRelations.NephewOf] = new("sobrino de ", Nominative),
            [DescriptorRelations.NieceOf] = new("sobrina de ", Nominative),
            [DescriptorRelations.AncestorOf] = new("antepasado de ", Nominative),
            [DescriptorRelations.DescendantOf] = new("descendiente de ", Nominative),
            [DescriptorRelations.FatherInLawOf] = new("suegro de ", Nominative),
            [DescriptorRelations.MotherInLawOf] = new("suegra de ", Nominative),
            [DescriptorRelations.SonInLawOf] = new("yerno de ", Nominative),
            [DescriptorRelations.DaughterInLawOf] = new("nuera de ", Nominative),
            [DescriptorRelations.BrotherInLawOf] = new("cuñado de ", Nominative),
            [DescriptorRelations.SisterInLawOf] = new("cuñada de ", Nominative),
            [DescriptorRelations.ConcubineOf] = new("concubina de ", Nominative),
            [DescriptorRelations.CousinOf] = new("primo de ", Nominative),
            [DescriptorRelations.KingOf] = new("rey de ", Nominative),
            [DescriptorRelations.QueenOf] = new("reina de ", Nominative),
            [DescriptorRelations.ProphetTo] = new("profeta de ", Nominative),
            [DescriptorRelations.PriestOf] = new("sacerdote de ", Nominative),
            [DescriptorRelations.JudgeOf] = new("juez de ", Nominative),
            [DescriptorRelations.LeaderOf] = new("líder de ", Nominative),
            [DescriptorRelations.HighPriestOf] = new("sumo sacerdote de ", Nominative),
            [DescriptorRelations.CommanderOf] = new("capitán del ejército de ", Nominative),
            [DescriptorRelations.GovernorOf] = new("gobernador de ", Nominative),
            [DescriptorRelations.TetrarchOf] = new("tetrarca de ", Nominative),
            [DescriptorRelations.ServantOf] = new("siervo de ", Nominative),
            [DescriptorRelations.MasterOf] = new("amo de ", Nominative),
            [DescriptorRelations.DiscipleOf] = new("discípulo de ", Nominative),
            [DescriptorRelations.ApostleOf] = new("apóstol de ", Nominative),
            [DescriptorRelations.ScribeOf] = new("escriba de ", Nominative),
            [DescriptorRelations.CompanionOf] = new("compañero de ", Nominative),
            [DescriptorRelations.TeacherOf] = new("maestro de ", Nominative),
            [DescriptorRelations.MemberOf] = new("uno de ", Nominative),
            [DescriptorRelations.AllyOf] = new("aliado de ", Nominative),
            [DescriptorRelations.FounderOf] = new("fundador de ", Nominative),
            [DescriptorRelations.KilledBy] = new("muerto a manos de ", Nominative),
            [DescriptorRelations.KillerOf] = new("dio muerte a ", Nominative),
            [DescriptorRelations.StruckBy] = new("atacados por ", Nominative),
            [DescriptorRelations.RapedBy] = new("violada por ", Nominative),
            [DescriptorRelations.RaperOf] = new("violó a ", Nominative),
            [DescriptorRelations.SupporterOf] = new("benefactor de ", Nominative),
            [DescriptorRelations.SupportedBy] = new("sostenido por ", Nominative),
            [DescriptorRelations.CreatorOf] = new("creador de ", Nominative),
            [DescriptorRelations.CreatedBy] = new("creado por ", Nominative),
            [DescriptorRelations.HeirOf] = new("heredero de ", Nominative),
            [DescriptorRelations.InheritedBy] = new("cuyo heredero era ", Nominative),
            [DescriptorRelations.ExilerOf] = new("llevó al exilio a ", Nominative),
            [DescriptorRelations.ExiledBy] = new("llevado al exilio por ", Nominative),
            [DescriptorRelations.AngelOf] = new("ángel de ", Nominative),
            [DescriptorRelations.BearsTitle] = new(string.Empty, Nominative),
            [DescriptorRelations.GodOf] = new("Dios de ", Nominative),
            [DescriptorRelations.ChosenInPlaceOf] = new("elegido en lugar de ", Nominative),
            [DescriptorRelations.OfTribe] = new("de la tribu de ", Nominative),
            [DescriptorRelations.OfPeople] = new("del pueblo de los ", Nominative),
            [DescriptorRelations.FromPlace] = new("de ", Nominative),
            [DescriptorRelations.LivedIn] = new("habitó en ", Nominative),
            [DescriptorRelations.BuriedIn] = new("sepultado en ", Nominative),
            [DescriptorRelations.DescendantsOf] = new("descendientes de ", Nominative),
            [DescriptorRelations.CityIn] = new("una ciudad en ", Nominative),
            [DescriptorRelations.RegionOf] = new("una región de ", Nominative),
            [DescriptorRelations.RiverOf] = new("un río de ", Nominative),
            [DescriptorRelations.MountainIn] = new("un monte en ", Nominative),
            [DescriptorRelations.GateOf] = new("una puerta de ", Nominative),
            [DescriptorRelations.Near] = new("cerca de ", Nominative),
        };

    /// <summary>
    /// Brazilian Portuguese, which inflects a name for nothing and says <em>de</em>, <em>em</em> and
    /// <em>por</em>, each of which joins the article a name carries (<see cref="SayPortuguese"/>).
    /// Every phrasing takes the nominative. Where Spanish marks the object of a verb with <em>a</em>,
    /// Portuguese does not: <em>matou Golias</em>.
    /// </summary>
    private static IReadOnlyDictionary<string, Phrasing> Por { get; } =
        new Dictionary<string, Phrasing>(StringComparer.Ordinal)
        {
            [DescriptorRelations.SonOf] = new("filho de ", Nominative),
            [DescriptorRelations.DaughterOf] = new("filha de ", Nominative),
            [DescriptorRelations.FatherOf] = new("pai de ", Nominative),
            [DescriptorRelations.MotherOf] = new("mãe de ", Nominative),
            [DescriptorRelations.AdoptiveMotherOf] = new("mãe adotiva de ", Nominative),
            [DescriptorRelations.BrotherOf] = new("irmão de ", Nominative),
            [DescriptorRelations.SisterOf] = new("irmã de ", Nominative),
            [DescriptorRelations.HusbandOf] = new("marido de ", Nominative),
            [DescriptorRelations.WifeOf] = new("mulher de ", Nominative),
            [DescriptorRelations.HalfBrotherOf] = new("meio-irmão de ", Nominative),
            [DescriptorRelations.HalfSisterOf] = new("meia-irmã de ", Nominative),
            [DescriptorRelations.GrandfatherOf] = new("avô de ", Nominative),
            [DescriptorRelations.GrandmotherOf] = new("avó de ", Nominative),
            [DescriptorRelations.GrandsonOf] = new("neto de ", Nominative),
            [DescriptorRelations.GranddaughterOf] = new("neta de ", Nominative),
            [DescriptorRelations.UncleOf] = new("tio de ", Nominative),
            [DescriptorRelations.AuntOf] = new("tia de ", Nominative),
            [DescriptorRelations.NephewOf] = new("sobrinho de ", Nominative),
            [DescriptorRelations.NieceOf] = new("sobrinha de ", Nominative),
            [DescriptorRelations.AncestorOf] = new("antepassado de ", Nominative),
            [DescriptorRelations.DescendantOf] = new("descendente de ", Nominative),
            [DescriptorRelations.FatherInLawOf] = new("sogro de ", Nominative),
            [DescriptorRelations.MotherInLawOf] = new("sogra de ", Nominative),
            [DescriptorRelations.SonInLawOf] = new("genro de ", Nominative),
            [DescriptorRelations.DaughterInLawOf] = new("nora de ", Nominative),
            [DescriptorRelations.BrotherInLawOf] = new("cunhado de ", Nominative),
            [DescriptorRelations.SisterInLawOf] = new("cunhada de ", Nominative),
            [DescriptorRelations.ConcubineOf] = new("concubina de ", Nominative),
            [DescriptorRelations.CousinOf] = new("primo de ", Nominative),
            [DescriptorRelations.KingOf] = new("rei de ", Nominative),
            [DescriptorRelations.QueenOf] = new("rainha de ", Nominative),
            [DescriptorRelations.ProphetTo] = new("profeta de ", Nominative),
            [DescriptorRelations.PriestOf] = new("sacerdote de ", Nominative),
            [DescriptorRelations.JudgeOf] = new("juiz de ", Nominative),
            [DescriptorRelations.LeaderOf] = new("líder de ", Nominative),
            [DescriptorRelations.HighPriestOf] = new("sumo sacerdote de ", Nominative),
            [DescriptorRelations.CommanderOf] = new("comandante do exército de ", Nominative),
            [DescriptorRelations.GovernorOf] = new("governador de ", Nominative),
            [DescriptorRelations.TetrarchOf] = new("tetrarca de ", Nominative),
            [DescriptorRelations.ServantOf] = new("servo de ", Nominative),
            [DescriptorRelations.MasterOf] = new("senhor de ", Nominative),
            [DescriptorRelations.DiscipleOf] = new("discípulo de ", Nominative),
            [DescriptorRelations.ApostleOf] = new("apóstolo de ", Nominative),
            [DescriptorRelations.ScribeOf] = new("escriba de ", Nominative),
            [DescriptorRelations.CompanionOf] = new("companheiro de ", Nominative),
            [DescriptorRelations.TeacherOf] = new("mestre de ", Nominative),
            [DescriptorRelations.MemberOf] = new("um de ", Nominative),
            [DescriptorRelations.AllyOf] = new("aliado de ", Nominative),
            [DescriptorRelations.FounderOf] = new("fundador de ", Nominative),
            [DescriptorRelations.KilledBy] = new("morto por ", Nominative),
            [DescriptorRelations.KillerOf] = new("matou ", Nominative),
            [DescriptorRelations.StruckBy] = new("feridos por ", Nominative),
            [DescriptorRelations.RapedBy] = new("violentada por ", Nominative),
            [DescriptorRelations.RaperOf] = new("violentou ", Nominative),
            [DescriptorRelations.SupporterOf] = new("benfeitor de ", Nominative),
            [DescriptorRelations.SupportedBy] = new("sustentado por ", Nominative),
            [DescriptorRelations.CreatorOf] = new("criador de ", Nominative),
            [DescriptorRelations.CreatedBy] = new("criado por ", Nominative),
            [DescriptorRelations.HeirOf] = new("herdeiro de ", Nominative),
            [DescriptorRelations.InheritedBy] = new("cujo herdeiro era ", Nominative),
            [DescriptorRelations.ExilerOf] = new("deportou ", Nominative),
            [DescriptorRelations.ExiledBy] = new("deportado por ", Nominative),
            [DescriptorRelations.AngelOf] = new("anjo de ", Nominative),
            [DescriptorRelations.BearsTitle] = new("", Nominative),
            [DescriptorRelations.GodOf] = new("Deus de ", Nominative),
            [DescriptorRelations.ChosenInPlaceOf] = new("escolhido em lugar de ", Nominative),
            [DescriptorRelations.OfTribe] = new("da tribo de ", Nominative),
            [DescriptorRelations.OfPeople] = new("do povo de ", Nominative),
            [DescriptorRelations.FromPlace] = new("de ", Nominative),
            [DescriptorRelations.LivedIn] = new("morou em ", Nominative),
            [DescriptorRelations.BuriedIn] = new("sepultado em ", Nominative),
            [DescriptorRelations.DescendantsOf] = new("descendentes de ", Nominative),
            [DescriptorRelations.CityIn] = new("uma cidade em ", Nominative),
            [DescriptorRelations.RegionOf] = new("uma região de ", Nominative),
            [DescriptorRelations.RiverOf] = new("um rio de ", Nominative),
            [DescriptorRelations.MountainIn] = new("um monte em ", Nominative),
            [DescriptorRelations.GateOf] = new("uma porta de ", Nominative),
            [DescriptorRelations.Near] = new("perto de ", Nominative),
        };

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, Phrasing>>
        ByLanguage = new Dictionary<string, IReadOnlyDictionary<string, Phrasing>>(StringComparer.Ordinal)
        {
            [English] = Eng,
            [Ukrainian] = Ukr,
            [German] = Deu,
            [Spanish] = Spa,
            [Portuguese] = Por,
        };
}

/// <summary>
/// What German and Spanish put between a phrase and a name that a Biblical proper name does not
/// need: the article. <em>Sohn Isais</em> takes none, <em>Knecht des HERRN</em>, <em>König der
/// Israeliten</em> and <em>rey de los israelitas</em> do, and leaving it out is <em>Knecht HERRN</em>.
/// </summary>
internal static partial class DescriptorPhrasings
{
    private static readonly string[] GermanArticles = ["der ", "die ", "das ", "des ", "dem ", "den "];

    /// <summary>
    /// A German preposition and the dative article after it as German writes them together:
    /// <em>wohnte im alten Teich</em>, never <em>wohnte in dem alten Teich</em>.
    /// </summary>
    private static readonly Dictionary<(string Preposition, string Article), string> Contracted = new()
    {
        [("in", "dem")] = "im",
        [("an", "dem")] = "am",
        [("bei", "dem")] = "beim",
        [("von", "dem")] = "vom",
        [("zu", "dem")] = "zum",
        [("zu", "der")] = "zur",
    };

    /// <summary>
    /// The words before the name and the name, in the case the phrasing wants, for one target.
    ///
    /// <para>
    /// Every language takes the form of that case the pass produced, and the English name where it
    /// produced none — a gap a reader can see, never an inflection guessed here. German and Spanish
    /// add only what their grammar fixes whatever the name: a people is a plural, so its genitive is
    /// <em>der Israeliten</em> and its Spanish <em>de los israelitas</em> — where the name is a plural;
    /// the Reina Valera's own <em>rey de Israel</em> takes none; a name with no German
    /// genitive is said with <em>von</em> and the name as it stands, which is its dative — <em>Sohn
    /// von Isai</em>; a German place clause takes the dative the pass produced as the locative, or
    /// a bare name unchanged, and joins the preposition to its article. An article the form already
    /// carries — <em>des HERRN</em>, <em>der breiten Mauer</em> — is the form's and is kept.
    /// </para>
    /// </summary>
    public static (string Before, string Name) Say(
        string language,
        Phrasing phrasing,
        EntityKind kind,
        IReadOnlyDictionary<string, string>? cases,
        string englishName)
    {
        var before = phrasing.Before;
        var form = cases?.GetValueOrDefault(phrasing.Case);

        if (language == English)
        {
            var said = form ?? englishName;
            return (kind == EntityKind.People && before.Length > 0 && Plural(said)
                    && !before.EndsWith("the ", StringComparison.Ordinal)
                ? before + "the "
                : before, said);
        }

        if (language == German && form is null && cases is not null)
        {
            if (phrasing.Case == Genitive && cases.GetValueOrDefault(Nominative) is { } nominative)
            {
                return (before + "von ", nominative);
            }

            if (phrasing.Case == Locative)
            {
                form = cases.GetValueOrDefault(Nominative);
            }
        }

        if (form is null)
        {
            return (before, englishName);
        }

        if (language == Portuguese)
        {
            return SayPortuguese(before, kind, form, englishName);
        }

        // A name that carries its own article (the Nephilim's Die Nephilim, Los nefilim) gives it up
        // to the phrase's, or to the one the grammar adds, and keeps it lower-case otherwise.
        if (OwnArticle(language, form) is { } article)
        {
            var rest = form[(article.Length + 1)..];
            form = EndsWithAnArticle(language, before)
                   || (language == German && kind == EntityKind.People && phrasing.Case == Genitive)
                ? rest
                : $"{article.ToLowerInvariant()} {rest}";
            if (EndsWithAnArticle(language, before))
            {
                return (before, form);
            }
        }

        if (language == German && kind == EntityKind.People && phrasing.Case == Genitive && !Articled(form))
        {
            return (before + "der ", form);
        }

        if (language == German && phrasing.Case == Locative)
        {
            var space = form.IndexOf(' ');
            var lead = before.TrimEnd();
            var last = lead.LastIndexOf(' ') + 1;
            if (space > 0 && Contracted.TryGetValue((lead[last..], form[..space]), out var joined))
            {
                return (lead[..last] + joined + " ", form[(space + 1)..]);
            }
        }

        if (language == German && kind == EntityKind.People && before.EndsWith("Stamm ", StringComparison.Ordinal)
            && GermanPlurals.Any(ending => form.EndsWith(ending, StringComparison.Ordinal)))
        {
            return (before + "der ", form);
        }

        if (language == Spanish && kind == EntityKind.People && before.EndsWith(" de ", StringComparison.Ordinal)
            && form.EndsWith('s'))
        {
            return (before + "los ", form);
        }

        return (AgreeWithWhatFollows(before, form), form);
    }

    /// <summary>
    /// The endings of a people's German name that is a plural: <em>vom Stamm der Leviten</em>, where
    /// a tribe called by one name stays bare, <em>vom Stamm Asser</em>.
    /// </summary>

    private static readonly string[] PortugueseArticles = ["o ", "a ", "os ", "as "];

    /// <summary>
    /// A Portuguese preposition and the definite article after it as Portuguese writes them together:
    /// <em>do Egito</em>, <em>na Babilônia</em>, <em>pelos filhos</em>.
    /// </summary>
    private static readonly Dictionary<(string Preposition, string Article), string> PortugueseContracted = new()
    {
        [("de", "o")] = "do", [("de", "a")] = "da", [("de", "os")] = "dos", [("de", "as")] = "das",
        [("em", "o")] = "no", [("em", "a")] = "na", [("em", "os")] = "nos", [("em", "as")] = "nas",
        [("por", "o")] = "pelo", [("por", "a")] = "pela", [("por", "os")] = "pelos", [("por", "as")] = "pelas",
        [("a", "o")] = "ao", [("a", "a")] = "à", [("a", "os")] = "aos", [("a", "as")] = "às",
    };

    /// <summary>
    /// A name in Portuguese: its own article (<em>o Jordão</em>), or <em>os</em> where a people's name is a
    /// plural after <em>de</em> (<em>rei dos israelitas</em>), joined to the preposition before it.
    /// </summary>
    private static (string Before, string Name) SayPortuguese(string before, EntityKind kind, string? form, string englishName)
    {
        if (form is null)
        {
            return (before, englishName);
        }

        var own = PortugueseArticles.FirstOrDefault(article => form.Length > article.Length
            && form.StartsWith(article, StringComparison.OrdinalIgnoreCase));
        var article = own?.ToLowerInvariant().TrimEnd();
        var name = own is null ? form : form[own.Length..];
        if (article is null && kind == EntityKind.People && before.EndsWith(" de ", StringComparison.Ordinal)
            && form.EndsWith('s'))
        {
            article = "os";
        }

        if (article is null)
        {
            return (before, form);
        }

        var lead = before.TrimEnd();
        var start = lead.LastIndexOf(' ') + 1;
        return PortugueseContracted.TryGetValue((lead[start..], article), out var joined)
            ? (lead[..start] + joined + " ", name)
            : (before + article + " ", name);
    }

    private static readonly string[] GermanPlurals = ["iter", "äer", "ten"];

    private static bool Articled(string form) =>
        GermanArticles.Any(article => form.StartsWith(article, StringComparison.Ordinal));

    private static readonly string[] SpanishArticles = ["el ", "la ", "los ", "las "];

    private static string[]? ArticlesOf(string language) =>
        language == German ? GermanArticles : language == Spanish ? SpanishArticles : null;

    /// <summary>The definite article a name begins with, as it is written there, or null.</summary>
    private static string? OwnArticle(string language, string form) =>
        ArticlesOf(language)?.FirstOrDefault(article => form.Length > article.Length
                                                        && form.StartsWith(article, StringComparison.OrdinalIgnoreCase))
            is { } article
            ? form[..(article.Length - 1)]
            : null;

    /// <summary>Whether the words before a name end in an article, or in Spanish in <em>del</em> or <em>al</em>.</summary>
    private static bool EndsWithAnArticle(string language, string before) =>
        ArticlesOf(language) is { } articles
        && (articles.Any(article => before.EndsWith(" " + article, StringComparison.Ordinal) || before == article)
            || (language == Spanish && (before.EndsWith(" del ", StringComparison.Ordinal) || before.EndsWith(" al ", StringComparison.Ordinal))));

    /// <summary>
    /// A people's English name that is a plural and carries no article of its own, which English
    /// says with one: <em>prophet to the Israelites</em>, never <em>prophet to Israelites</em>.
    /// </summary>
    private static bool Plural(string name) =>
        name.EndsWith('s') && !name.StartsWith("The ", StringComparison.OrdinalIgnoreCase);
}
