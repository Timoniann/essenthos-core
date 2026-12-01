namespace Essenthos.Core.Descriptions;

/// <summary>Whom a counted clause counts: children or siblings, by sex where every one of them has one.</summary>
internal enum Kin
{
    Son,
    Daughter,
    Child,
    Brother,
    Sister,
    Sibling,
    Grandson,
}

/// <summary>
/// A family clause said as a count rather than as a list of names: <em>father of twelve sons and a
/// daughter</em>, <em>батько дванадцяти синів та дочки</em>, <em>Vater von zwölf Söhnen und einer
/// Tochter</em>, <em>padre de doce hijos y una hija</em>.
///
/// <para>
/// Each language puts the count in the case its phrase wants: Ukrainian the genitive the kinship
/// phrases already take, German the dative after <em>von</em>, Spanish and English the plain form.
/// Numbers to twenty are words; above that, figures, with the Ukrainian noun agreeing with the last
/// digit — <em>21 сина</em>, <em>28 синів</em>.
/// </para>
/// </summary>
internal static partial class DescriptorPhrasings
{
    /// <summary>The words after the phrase's own lead: the counted people, joined as a list in the language.</summary>
    /// <param name="named">
    /// The count is of the children the verses name and not of all there were, as a line says where no
    /// verse gives their number: <em>батько семи названих синів</em>.
    /// </param>
    public static string Counted(string language, IReadOnlyList<(Kin Kin, int Count)> counts, bool named = false)
    {
        var said = counts.Where(c => c.Count > 0).Select((c, at) => Count(language, c.Kin, c.Count, named && at == 0)).ToList();
        var list = said.Count <= 1
            ? string.Concat(said)
            : string.Join(Separator, said.Take(said.Count - 1)) + $" {Conjunction(language)} " + said[^1];
        return language == German ? "von " + list : list;
    }

    /// <summary>The word before the last of a list: <em>and</em>, <em>та</em>, <em>und</em>, <em>y</em>.</summary>
    public static string Conjunction(string language) => language switch
    {
        Ukrainian => "та",
        German => "und",
        Spanish => "y",
        Portuguese => "e",
        _ => "and",
    };

    /// <summary>
    /// The relation a line's bynames are handed to a client under, among the words the API says itself:
    /// <em>called Didymus</em>.
    /// </summary>
    public const string CalledRelation = "called";

    /// <summary>
    /// The words before a byname, agreeing with the person it is said of: <em>called Didymus</em>,
    /// <em>званий Близнюк</em>, <em>genannt Zwilling</em>, <em>llamado Dídimo</em>. The byname stands
    /// in the nominative, as the texts print it after these words (<em>Хома, називаний Близнюк</em>).
    /// </summary>
    public static string Called(string language, string? sex) => (language, sex == SharedParents.Female) switch
    {
        (Ukrainian, true) => "звана ",
        (Ukrainian, false) => "званий ",
        (German, _) => "genannt ",
        (Spanish, true) => "llamada ",
        (Spanish, false) => "llamado ",
        (Portuguese, true) => "chamada ",
        (Portuguese, false) => "chamado ",
        _ => "called ",
    };

    private static string Count(string language, Kin kin, int count, bool named) => language switch
    {
        Ukrainian => UkrainianCount(kin, count, named),
        German => GermanCount(kin, count, named),
        Spanish => SpanishCount(kin, count, named),
        Portuguese => PortugueseCount(kin, count, named),
        _ => EnglishCount(kin, count, named),
    };

    private static string EnglishCount(Kin kin, int count, bool named)
    {
        var (one, many) = kin switch
        {
            Kin.Son => ("son", "sons"),
            Kin.Daughter => ("daughter", "daughters"),
            Kin.Child => ("child", "children"),
            Kin.Brother => ("brother", "brothers"),
            Kin.Sister => ("sister", "sisters"),
            Kin.Grandson => ("grandson", "grandsons"),
            _ => ("sibling", "siblings"),
        };
        var adjective = named ? "named " : "";
        return count == 1 ? $"a {adjective}{one}" : $"{Number(EnglishNumbers, count)} {adjective}{many}";
    }

    /// <summary>Genitive throughout, as <em>батько</em>, <em>брат</em> and every other kinship phrase want.</summary>
    private static string UkrainianCount(Kin kin, int count, bool named)
    {
        var (one, many) = kin switch
        {
            Kin.Son => ("сина", "синів"),
            Kin.Daughter => ("дочки", "дочок"),
            Kin.Child => ("дитини", "дітей"),
            Kin.Brother => ("брата", "братів"),
            Kin.Sister => ("сестри", "сестер"),
            Kin.Grandson => ("онука", "онуків"),
            _ => ("брата чи сестри", "братів і сестер"),
        };
        var feminine = kin is Kin.Daughter or Kin.Child or Kin.Sister;
        if (count == 1)
        {
            return named ? (feminine ? "названої " : "названого ") + one : one;
        }

        var adjective = named ? "названих " : "";
        if (count < UkrainianNumbers.Length)
        {
            return $"{UkrainianNumbers[count]} {adjective}{many}";
        }

        var singular = count % 10 == 1 && count % 100 != 11;
        return singular
            ? $"{count} {(named ? (feminine ? "названої " : "названого ") : "")}{one}"
            : $"{count} {adjective}{many}";
    }

    /// <summary>The dative after <em>von</em>: <em>zwölf Söhnen</em>, <em>einer Tochter</em>.</summary>
    private static string GermanCount(Kin kin, int count, bool named)
    {
        var (article, one, many) = kin switch
        {
            Kin.Son => ("einem", "Sohn", "Söhnen"),
            Kin.Daughter => ("einer", "Tochter", "Töchtern"),
            Kin.Child => ("einem", "Kind", "Kindern"),
            Kin.Brother => ("einem", "Bruder", "Brüdern"),
            Kin.Sister => ("einer", "Schwester", "Schwestern"),
            Kin.Grandson => ("einem", "Enkel", "Enkeln"),
            _ => ("einem", "Geschwister", "Geschwistern"),
        };
        var adjective = named ? "genannten " : "";
        return count == 1 ? $"{article} {adjective}{one}" : $"{Number(GermanNumbers, count)} {adjective}{many}";
    }

    /// <summary>A child of either sex is <em>hijo</em>, as the plural <em>hijos</em> says sons and daughters alike.</summary>
    private static string SpanishCount(Kin kin, int count, bool named)
    {
        var (one, many) = kin switch
        {
            Kin.Son or Kin.Child => ("un hijo", "hijos"),
            Kin.Daughter => ("una hija", "hijas"),
            Kin.Brother or Kin.Sibling => ("un hermano", "hermanos"),
            Kin.Grandson => ("un nieto", "nietos"),
            _ => ("una hermana", "hermanas"),
        };
        var feminine = kin is Kin.Daughter or Kin.Sister;
        var adjective = !named ? "" : count == 1 ? (feminine ? " nombrada" : " nombrado") : feminine ? " nombradas" : " nombrados";
        return count == 1 ? one + adjective : $"{Number(SpanishNumbers, count)} {many}{adjective}";
    }

    /// <summary>A child of either sex is <em>filho</em>, as the plural <em>filhos</em> says sons and daughters alike.</summary>
    private static string PortugueseCount(Kin kin, int count, bool named)
    {
        var (one, many) = kin switch
        {
            Kin.Son or Kin.Child => ("um filho", "filhos"),
            Kin.Daughter => ("uma filha", "filhas"),
            Kin.Brother or Kin.Sibling => ("um irmão", "irmãos"),
            Kin.Grandson => ("um neto", "netos"),
            _ => ("uma irmã", "irmãs"),
        };
        var feminine = kin is Kin.Daughter or Kin.Sister;
        var adjective = !named ? "" : count == 1 ? (feminine ? " nomeada" : " nomeado") : feminine ? " nomeadas" : " nomeados";
        return count == 1 ? one + adjective : $"{PortugueseNumber(count, feminine)} {many}{adjective}";
    }

    /// <summary>The cardinal in Portuguese, which says <em>dois</em> and <em>duas</em> by the gender of what is counted.</summary>
    private static string PortugueseNumber(int count, bool feminine) => count switch
    {
        1 => feminine ? "uma" : "um",
        2 => feminine ? "duas" : "dois",
        _ => Number(PortugueseNumbers, count),
    };

    private static string Number(string[] words, int count) =>
        count < words.Length ? words[count] : count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static readonly string[] EnglishNumbers =
    [
        "", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
    ];

    /// <summary>The cardinals in the genitive: <em>двох</em>, <em>дванадцяти</em>.</summary>
    private static readonly string[] UkrainianNumbers =
    [
        "", "одного", "двох", "трьох", "чотирьох", "п’яти", "шести", "семи", "восьми", "дев’яти", "десяти",
        "одинадцяти", "дванадцяти", "тринадцяти", "чотирнадцяти", "п’ятнадцяти", "шістнадцяти", "сімнадцяти",
        "вісімнадцяти", "дев’ятнадцяти", "двадцяти",
    ];

    private static readonly string[] GermanNumbers =
    [
        "", "eins", "zwei", "drei", "vier", "fünf", "sechs", "sieben", "acht", "neun", "zehn", "elf", "zwölf",
        "dreizehn", "vierzehn", "fünfzehn", "sechzehn", "siebzehn", "achtzehn", "neunzehn", "zwanzig",
    ];

    private static readonly string[] PortugueseNumbers =
    [
        "", "um", "dois", "três", "quatro", "cinco", "seis", "sete", "oito", "nove", "dez", "onze", "doze",
        "treze", "catorze", "quinze", "dezesseis", "dezessete", "dezoito", "dezenove", "vinte",
    ];

    private static readonly string[] SpanishNumbers =
    [
        "", "uno", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve", "diez", "once", "doce",
        "trece", "catorce", "quince", "dieciséis", "diecisiete", "dieciocho", "diecinueve", "veinte",
    ];
}
