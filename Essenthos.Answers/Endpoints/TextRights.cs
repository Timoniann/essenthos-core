using Essenthos.Core.Corpus;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// What a reader may do with each text, beside the licence's name: the <see cref="ReuseTerms"/> word a
/// page turns into a sentence in the reader's language, the rights holder's own site where the copy was
/// read from somebody else's, and a short note in every interface language where the licence's name
/// does not say it all.
///
/// Keyed by slug as <see cref="TextSummaries"/> is. The terms are read from the text's licence and
/// recorded permission unless a text is listed here, and a text is listed only where that reading
/// would tell a reader more than the source allows: a public-domain translation whose digital copy
/// carries its own conditions, a public domain that holds in one country, a book or two under
/// stricter terms than the rest.
/// </summary>
internal static class TextRights
{
    private sealed record Entry(
        string? Terms = null,
        string? HolderUrl = null,
        IReadOnlyDictionary<string, string>? Note = null);

    private const string Bridgeconn = "https://www.bridgeconn.com/";
    private const string OpenBible = "https://open.bible/";

    private static readonly IReadOnlyDictionary<string, string> CopiedUnchanged = Say(
        "The digital copy it is read from may be copied only free of charge and with its biblical text unchanged.",
        "Цифрову копію, з якої взято цей текст, можна поширювати лише безкоштовно й без змін у біблійному тексті.",
        "Die digitale Kopie, aus der dieser Text stammt, darf nur kostenlos und mit unverändertem Bibeltext weitergegeben werden.",
        "La copia digital de la que procede solo puede difundirse gratis y con el texto bíblico sin cambios.",
        "A cópia digital de que provém só pode ser difundida gratuitamente e com o texto bíblico inalterado.");

    private static readonly Dictionary<string, Entry> Listed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KJV"] = new(ReuseTerms.Own, Note: Say(
            "The King James Version is in the public domain outside the United Kingdom. " + CopiedUnchanged["en"],
            "Біблія короля Якова — суспільне надбання за межами Великої Британії. " + CopiedUnchanged["uk"],
            "Die King-James-Bibel ist außerhalb des Vereinigten Königreichs gemeinfrei. " + CopiedUnchanged["de"],
            "La Biblia del rey Jacobo es de dominio público fuera del Reino Unido. " + CopiedUnchanged["es"],
            "A Bíblia do Rei Tiago é de domínio público fora do Reino Unido. " + CopiedUnchanged["pt"])),
        ["RUSV"] = new(ReuseTerms.Own, Note: Say(
            "The Synodal translation is in the public domain. " + CopiedUnchanged["en"],
            "Синодальний переклад — суспільне надбання. " + CopiedUnchanged["uk"],
            "Die Synodalübersetzung ist gemeinfrei. " + CopiedUnchanged["de"],
            "La traducción sinodal es de dominio público. " + CopiedUnchanged["es"],
            "A tradução sinodal é de domínio público. " + CopiedUnchanged["pt"])),
        ["BBE"] = new(ReuseTerms.Own, Note: Say(
            "In the public domain in the United States. Elsewhere it may remain in copyright until 2038.",
            "Суспільне надбання у США. В інших країнах авторське право на нього може діяти до 2038 року.",
            "In den Vereinigten Staaten gemeinfrei. Anderswo kann sie bis 2038 urheberrechtlich geschützt sein.",
            "De dominio público en Estados Unidos. En otros países puede seguir protegida por derechos de autor hasta 2038.",
            "De domínio público nos Estados Unidos. Em outros países pode continuar protegida por direitos autorais até 2038.")),
        ["KRV"] = new(ReuseTerms.Attribution, "https://www.bskorea.or.kr/", Say(
            "Free to use without a fee. The Korean Bible Society asks to be named and that the wording and the title be left unaltered.",
            "Можна використовувати безкоштовно. Корейське біблійне товариство просить називати його й не змінювати ні тексту, ні назви.",
            "Ohne Gebühr frei nutzbar. Die Koreanische Bibelgesellschaft bittet, sie zu nennen und Wortlaut und Titel nicht zu verändern.",
            "Se puede usar sin pagar. La Sociedad Bíblica de Corea pide que se la nombre y que no se alteren ni el texto ni el título.",
            "Pode ser usada sem pagar. A Sociedade Bíblica da Coreia pede que seja citada e que nem o texto nem o título sejam alterados.")),
        ["SCH1951"] = new(ReuseTerms.Own, "https://www.bibelgesellschaft.com/", Say(
            "Copyright 1951, Genfer Bibelgesellschaft. The copy it is read from may be passed on free of charge for non-commercial use.",
            "Авторське право 1951 року належить Женевському біблійному товариству. Копію, з якої її взято, можна безкоштовно поширювати для некомерційного використання.",
            "Copyright 1951, Genfer Bibelgesellschaft. Die Kopie, aus der sie stammt, darf kostenlos für nichtkommerzielle Zwecke weitergegeben werden.",
            "Copyright 1951, Sociedad Bíblica de Ginebra. La copia de la que procede puede difundirse gratis para usos no comerciales.",
            "Copyright 1951, Sociedade Bíblica de Genebra. A cópia de que provém pode ser difundida gratuitamente para usos não comerciais.")),
        ["GEEZ81"] = new(ReuseTerms.NonCommercialShareAlike, "https://betamasaheft.eu/", Say(
            "Shared under CC BY-SA 4.0. Fifteen books — Genesis to Ruth, the four books of Kingdoms, the Psalms, Wisdom and 4 Baruch — are also for non-commercial use only, with the notices of those who digitised them kept.",
            "Поширюється за CC BY-SA 4.0. П'ятнадцять книг — від Буття до Рут, чотири книги Царств, Псалтир, Премудрість і 4 Варуха — крім того, лише для некомерційного використання, зі збереженням застережень тих, хто їх оцифрував.",
            "Unter CC BY-SA 4.0. Fünfzehn Bücher – Genesis bis Rut, die vier Bücher der Königtümer, die Psalmen, Weisheit und 4 Baruch – dürfen außerdem nur nichtkommerziell genutzt werden, mit den Hinweisen derer, die sie digitalisiert haben.",
            "Bajo CC BY-SA 4.0. Quince libros —de Génesis a Rut, los cuatro libros de los Reinos, los Salmos, Sabiduría y 4 Baruc— son además solo para uso no comercial, conservando los avisos de quienes los digitalizaron.",
            "Sob CC BY-SA 4.0. Quinze livros — de Gênesis a Rute, os quatro livros dos Reinos, os Salmos, a Sabedoria e 4 Baruque — são além disso apenas para uso não comercial, mantidos os avisos de quem os digitalizou.")),
        ["CUV"] = new(HolderUrl: "https://bible.fhl.net/"),
        ["CUVS"] = new(HolderUrl: "https://bible.fhl.net/"),
        ["IRV2019"] = new(HolderUrl: Bridgeconn),
        ["IRVASM"] = new(HolderUrl: Bridgeconn),
        ["IRVBEN"] = new(HolderUrl: Bridgeconn),
        ["IRVGUJ"] = new(HolderUrl: Bridgeconn),
        ["IRVKAN"] = new(HolderUrl: Bridgeconn),
        ["IRVMAL"] = new(HolderUrl: Bridgeconn),
        ["IRVMAR"] = new(HolderUrl: Bridgeconn),
        ["IRVTAM"] = new(HolderUrl: Bridgeconn),
        ["IRVTEL"] = new(HolderUrl: Bridgeconn),
        ["IRVURD"] = new(HolderUrl: Bridgeconn),
        ["JND2024"] = new(HolderUrl: "https://open.bible/bibles/bible-jn-darby", Note: Say(
            "Bibles et Publications Chrétiennes, who revised it in 2024, publish it themselves as free of rights, under the Public Domain mark.",
            "Bibles et Publications Chrétiennes, що переглянули його 2024 року, самі поширюють його як вільний від прав, зі знаком суспільного надбання.",
            "Bibles et Publications Chrétiennes, die sie 2024 überarbeitet haben, veröffentlichen sie selbst als rechtefrei, mit dem Zeichen für Gemeinfreiheit.",
            "Bibles et Publications Chrétiennes, que la revisaron en 2024, la publican ellos mismos como libre de derechos, con la marca de dominio público.",
            "A Bibles et Publications Chrétiennes, que a revisou em 2024, a publica ela mesma como livre de direitos, com a marca de domínio público.")),
        ["NPU2022"] = new(HolderUrl: OpenBible),
        ["NPK2023"] = new(HolderUrl: OpenBible),
        ["NBV2007"] = new(HolderUrl: "https://open.bible/bibles/biblica-open-nova-b%C3%ADblia-viva-2007"),
        ["SNC2012"] = new(HolderUrl: "https://open.bible/bibles/biblica-open-slovo-na-cestu-czech-living-new-testament"),
        ["NEN2015"] = new(HolderUrl: OpenBible),
        ["ASD2025"] = new(HolderUrl: "https://open.bible/bibles/biblica-open-tagalog-contemporary-bible-2025"),
        ["SZ2016"] = new(HolderUrl: "https://open.bible/bibles/biblica-open-polish-living-new-testament-2016"),
        ["ELBBK2019"] = new(HolderUrl: "https://www.bibelkommentare.de/bibel/elb_bk/vorwort"),
        ["TAMOV1957"] = new(ReuseTerms.Own, "https://github.com/tfbf/Bible-Tamil-Sathiyavedam-1957", Say(
            "In the public domain in India and the EU. The Free Bible Foundation's typing is shared under the MIT licence.",
            "Суспільне надбання в Індії та ЄС. Набір тексту від The Free Bible Foundation поширюється за ліцензією MIT.",
            "In Indien und der EU gemeinfrei. Die Abschrift der Free Bible Foundation steht unter der MIT-Lizenz.",
            "De dominio público en la India y la UE. La transcripción de The Free Bible Foundation se comparte con licencia MIT.",
            "De domínio público na Índia e na UE. A transcrição da The Free Bible Foundation é compartilhada sob a licença MIT.")),
        ["BEREIA"] = new(HolderUrl: "https://www.bibliabereia.org/baixar"),
        ["CSP2009"] = new(HolderUrl: "https://biblecsp.cz/"),
        ["UBG2018"] = new(HolderUrl: "https://www.wrotanadziei.org/"),
        ["OHCB"] = new(HolderUrl: OpenBible),
        ["SBLGNT"] = new(HolderUrl: "https://sblgnt.com/"),
        ["UBIO"] = new(HolderUrl: "https://www.biblesociety.org.uk/"),
        ["ULT"] = new(HolderUrl: "https://www.unfoldingword.org/ult"),
        ["UST"] = new(HolderUrl: "https://www.unfoldingword.org/ust"),
    };

    /// <summary>What the text's terms let a reader do, as <see cref="ReuseTerms"/> words it.</summary>
    /// <param name="redistribution">The recorded permission, spelled as the API spells it.</param>
    public static string Terms(string slug, string? licence, string? redistribution) =>
        Listed.TryGetValue(slug, out var entry) && entry.Terms is { } terms
            ? terms
            : ReuseTerms.Of(licence, redistribution);

    /// <summary>The rights holder's own site, where one is known and it is not the address the copy came from.</summary>
    public static string? HolderUrl(string slug) => Listed.TryGetValue(slug, out var entry) ? entry.HolderUrl : null;

    /// <summary>What the licence's name leaves unsaid, keyed by interface language; null for most texts.</summary>
    public static IReadOnlyDictionary<string, string>? Note(string slug) =>
        Listed.TryGetValue(slug, out var entry) ? entry.Note : null;

    /// <summary>
    /// The note a reader is shown beside the terms: the listed one, and for a text shared alike, that a
    /// correction made here is part of the text and goes under its licence rather than under ours.
    /// </summary>
    /// <param name="redistribution">The recorded permission, spelled as the API spells it.</param>
    public static IReadOnlyDictionary<string, string>? Served(string slug, string? licence, string? redistribution)
    {
        var note = Note(slug);
        if (Terms(slug, licence, redistribution) is not (ReuseTerms.ShareAlike or ReuseTerms.NonCommercialShareAlike))
        {
            return note;
        }

        return note is null
            ? CorrectionsShareTheLicence
            : CorrectionsShareTheLicence.ToDictionary(line => line.Key, line => $"{note[line.Key]} {line.Value}");
    }

    private static readonly IReadOnlyDictionary<string, string> CorrectionsShareTheLicence = Say(
        "Any corrections Essenthos makes to this text are shared under the text's own licence.",
        "Будь-які виправлення, які Essenthos вносить у цей текст, поширюються за власною ліцензією тексту.",
        "Korrekturen, die Essenthos an diesem Text vornimmt, stehen unter der eigenen Lizenz des Textes.",
        "Las correcciones que Essenthos hace a este texto se comparten con la licencia propia del texto.",
        "As correções que o Essenthos faz a este texto são compartilhadas sob a licença do próprio texto.");

    /// <summary>Every slug listed, for the test that checks each is a text the corpus loads.</summary>
    internal static IEnumerable<string> Slugs => Listed.Keys;

    private static IReadOnlyDictionary<string, string> Say(string en, string uk, string de, string es, string pt) =>
        new Dictionary<string, string> { ["en"] = en, ["uk"] = uk, ["de"] = de, ["es"] = es, ["pt"] = pt };
}
