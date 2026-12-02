using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Corpus;
using Essenthos.Core.Loading.Links;
using Essenthos.Core.Usfm;

namespace Essenthos.Core.Loading;

/// <summary>
/// The German, Spanish, French, Arabic and Hindi Bibles, as eBible publishes them: one reader for
/// all of them because they are one file format, and the same format Brenton and the Kulish Bible
/// already arrive in.
///
/// The German and the Spanish are here because the interface is to speak German and Spanish and the
/// corpus held no text in either; the French, the Arabic and the Hindi because they are the Bibles
/// most read in their languages that anybody may take, and because each has a hand-made word
/// alignment to the Hebrew and the Greek published beside it. What could be taken was decided by
/// reading licences rather than by fame: the Luther everybody names is four different texts with
/// four rights positions, and so is the Reina-Valera. The ones below are those whose terms are stated
/// where the bytes are, in three places that agree: public domain, with translators dead long enough
/// for the arithmetic to say the same, and for the Hindi an open licence its publisher states.
///
/// Two of them arrive carrying more than words. Luther 1912 and the Reina-Valera tag their words
/// with Strong numbers — 365,353 and 390,758 of them — which is the only thing either file says
/// about the Hebrew and the Greek, and the difference between reaching the originals through a
/// claim somebody made and reaching them through this project's own guess. Only Luther's are taken:
/// the Spanish tagging turned out to be a named third party's, republished here without his name on
/// it, and what is refused and why is set out below. Where a tag stands over a phrase rather than a
/// word, every word of the phrase is given the number, which is this reader's rendering of a claim
/// the edition made about a span and is said here because it is not what the file says.
/// </summary>
internal static class EbibleTextSource
{
    /// <summary>
    /// The Lutherbibel in its 1912 revision, which is the last one out of copyright.
    ///
    /// Not the 1545 and not the 1984 or the 2017. Which of them the file holds was established by
    /// reading it: Genesis 1:1 is "Am Anfang schuf Gott Himmel und Erde" where the 1545 prints "AM
    /// ANFANG SCHUFF Gott Himel vnd Erden", and John 3:16 opens "Also hat Gott die Welt geliebt"
    /// with "auf daß alle, die an ihn glauben" where 1984 opens "Denn also" and continues "damit
    /// alle". The spelling is the 1901 reform's and not the 1996 one's — daß, not dass — which is
    /// where a 1912 printing sits and a modern revision does not.
    /// </summary>
    public const string Luther = "LUTH1912";

    /// <summary>
    /// The unrevised Elberfelder of 1905, the German the Darby circle made and the plainest
    /// counterweight to Luther the language has.
    /// </summary>
    public const string Elberfelder = "ELB1905";

    /// <summary>
    /// The Reina-Valera in its 1909 revision.
    ///
    /// Not the 1960, which Sociedades Bíblicas Unidas holds and licenses by the verse. Established
    /// from the text: Genesis 1:1 reads "crió" where 1960 reads "creó", John 3:16 has "ha dado á su
    /// Hijo unigénito" with the accented preposition that 1960 drops, and Psalm 23:1 opens
    /// "JEHOVÁ es mi pastor".
    /// </summary>
    public const string ReinaValera = "RV1909";

    /// <summary>
    /// Louis Segond's French Bible in the revision of 1910, not the Segond 21 or the Nouvelle Segond
    /// Révisée, which are in copyright. Genesis 1:1 reads "Au commencement, Dieu créa les cieux et
    /// la terre", and the divine name is "l'Éternel" throughout.
    /// </summary>
    public const string Segond = "LSG1910";

    /// <summary>
    /// The Arabic Bible of Eli Smith and Cornelius Van Dyck, the Protestant Arabic Bible since 1865.
    /// Not the Jesuit Bible of 1881 and not the modern Ketab El Hayat: Genesis 1:1 reads "فِي
    /// ٱلْبَدْءِ خَلَقَ ٱللهُ ٱلسَّمَاوَاتِ وَٱلْأَرْضَ".
    /// </summary>
    public const string VanDyck = "AVD1865";

    /// <summary>
    /// The Indian Revised Version in Hindi, the only complete Hindi Bible anyone may take. Genesis
    /// 1:1 reads "आदि में परमेश्वर ने आकाश और पृथ्वी की सृष्टि की।"
    /// </summary>
    public const string IrvHindi = "IRV2019";

    /// <summary>
    /// Biblica's Open New Ukrainian Translation of 2022, the New Testament and the Psalms: the only
    /// Ukrainian translation of this century anybody may take. John 1:1 reads "На початку було Слово".
    /// </summary>
    public const string BiblicaUkrainian = "NPU2022";

    /// <summary>
    /// Biblica's Open Slovak Hope for All New Testament (Nádej pre každého) in its open edition of 2023: the
    /// only Slovak text anybody may take. John 1:1 reads "Na počiatku bolo Slovo, to Slovo bolo u Boha".
    /// </summary>
    public const string BiblicaSlovak = "NPK2023";

    /// <summary>
    /// The Bible of Kralice in its last edition of 1613. Genesis 1:1 reads "Na počátku stvořil Bůh nebe a
    /// zemi", and 1 John 5:7 prints the heavenly witnesses.
    /// </summary>
    public const string Kralice = "BKR1613";

    /// <summary>
    /// The Updated Gdańsk Bible (Uwspółcześniona Biblia Gdańska) of 2018, the Gdańsk Bible of 1632 put
    /// into present-day Polish. Genesis 1:1 reads "Na początku Bóg stworzył niebo i ziemię".
    /// </summary>
    public const string UpdatedGdansk = "UBG2018";

    /// <summary>
    /// The Bíblia Bereia, a Brazilian Portuguese translation its makers dedicate to the public domain and
    /// publish as USFM on their own site, still under revision. John 1:1 reads "No princípio era a Palavra".
    /// </summary>
    public const string Bereia = "BEREIA";

    /// <summary>
    /// Biblica's Open Nova Bíblia Viva of 2007, the whole Bible in present-day Brazilian Portuguese. John 3:16
    /// reads "Porque Deus amou tanto o mundo que deu o seu Filho único".
    /// </summary>
    public const string BiblicaPortuguese = "NBV2007";

    /// <summary>
    /// Biblica's Open Slovo na cestu, the Czech Living New Testament of 2012. John 1:1 reads "Kristus existoval
    /// od věčnosti", which is its sense put as a sentence of its own.
    /// </summary>
    public const string BiblicaCzech = "SNC2012";

    /// <summary>
    /// Biblica's Open Kiswahili Contemporary Version (Neno) of 2015, the whole Bible in Swahili. John 1:1 reads
    /// "Hapo mwanzo alikuwako Neno".
    /// </summary>
    public const string BiblicaSwahili = "NEN2015";

    /// <summary>
    /// Biblica's Open Tagalog Contemporary Bible (Ang Salita ng Diyos) of 2025, the whole Bible in Tagalog. John
    /// 1:1 reads "Nang pasimula, naroon na ang Salita".
    /// </summary>
    public const string BiblicaTagalog = "ASD2025";

    /// <summary>
    /// The Elberfelder in bibelkommentare.de's version of 2019: the unrevised Elberfelder of 1932, its outdated words
    /// replaced and its numbering made the German Bibles', with the translators' footnotes. Psalm 23:1 reads "Der HERR
    /// ist mein Hirte" where the 1905 reads "Jehova ist mein Hirte".
    /// </summary>
    public const string ElberfelderBibelkommentare = "ELBBK2019";

    /// <summary>
    /// The Textbibel of Emil Kautzsch and Carl Weizsäcker in its edition of 1906. Psalm 23:1 reads "Jahwe ist mein
    /// Hirte".
    /// </summary>
    public const string Textbibel = "TKW1906";

    /// <summary>
    /// Biblica's Open Polish Living New Testament (Słowo Życia, otwarty dostęp) of 2016. John 1:1 reads "Na początku
    /// było Słowo. Było ono u Boga i było Bogiem".
    /// </summary>
    public const string BiblicaPolish = "SZ2016";

    /// <summary>
    /// The Tamil Sathiyavedam, the Bible Society of India and Ceylon's Old Version as printed at Madras in 1957, typed from
    /// the scanned printing by The Free Bible Foundation. John 1:1 reads "ஆதியிலே வார்த்தை இருந்தது".
    /// </summary>
    public const string TamilOldVersion = "TAMOV1957";

    /// <summary>
    /// Each text's folder under <c>Resources</c> and the definition it loads with, so the download
    /// and the identifier we publish can differ without either being guessed from the other. The
    /// fetch script names the folder; eBible's own identifier is on the row, in the source URL.
    /// </summary>
    private static readonly Dictionary<string, TextDefinition> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Luther1912"] = Definition(
            Luther, "deu1912", "Luther Bible", "Lutherbibel", "deu", 1534, "Byzantine") with
        {
            Translators = "Martin Luther (1483-1546), with Philipp Melanchthon and the Wittenberg circle",
            Editors =
                "The revision commission of the German evangelical church conferences, whose 1892 "
                + "Probebibel and 1912 revision settled the text served here",
            Edition = "The 1912 revision, in the orthography of the 1901 reform",
            EditionYear = 1912,
            About =
                "Luther translated the New Testament in eleven weeks at the Wartburg in 1522 and "
                + "finished the Old Testament with a team at Wittenberg in 1534, working from the "
                + "Hebrew and from Erasmus's Greek, and the German he wrote it in is the reason the "
                + "language has a standard at all. What is served here is neither his printing nor a "
                + "modern one: the churches revised the text twice, in 1892 and again in 1912, and "
                + "the 1912 revision is the last that is out of copyright. Its base text is the "
                + "Textus Receptus and it shows: Acts 8:37, Matthew 17:21 and 18:11, Luke 17:36, "
                + "John 5:4, the doxology of the Lord's Prayer and the longer ending of Mark are all "
                + "printed as text. The heavenly witnesses of 1 John 5:7 are not, which is Luther's "
                + "own decision surviving the revision. It arrives tagged: 365,350 of its 696,963 "
                + "words carry a Strong number.",
            RightsNote =
                "Luther died in 1546 and the 1912 revisers were a church commission whose "
                + "work is more than a century old, so the text is out of copyright by any "
                + "arithmetic; eBible says Public Domain in its catalogue, on the copyright page and "
                + "in the copy of that page shipped inside the archive.",
            Citation =
                "Die Bibel nach der Übersetzung Martin Luthers, revised text of 1912, in the digital "
                + "edition eBible.org publishes as deu1912.",
        },

        ["Elberfelder1905"] = Definition(
            Elberfelder, "deuelo", "Elberfelder Bible", "Elberfelder Bibel", "deu", 1871, "Mixed") with
        {
            Translators =
                "John Nelson Darby (1800-1882), Carl Brockhaus (1822-1899) and "
                + "Julius Anton von Poseck (1816-1896)",
            Edition = "The unrevised edition of 1905, before the revisions R. Brockhaus made from 1960",
            EditionYear = 1905,
            About =
                "The German the Brethren made, and the one German Bible written to be literal rather "
                + "than to be read aloud: Darby, Brockhaus and von Poseck brought out the New "
                + "Testament in 1855 and the whole Bible in 1871 at Elberfeld, keeping the Hebrew "
                + "and Greek word order wherever German would bear it and printing the divine name "
                + "as Jehova, which Psalm 23:1 shows — \"Jehova ist mein Hirte\" where Luther has "
                + "\"Der HERR\". Its Greek is not Luther's: the doxology of the Lord's Prayer and "
                + "the heavenly witnesses are absent, the longer ending of Mark stands in square "
                + "brackets, and Matthew 23:14 and Acts 8:37 are printed as a line saying the verse "
                + "does not belong to the original text — a note this reader loads as words, because "
                + "the edition put it where a verse goes. Acts 15:34 it prints as a bare dash, which "
                + "has no words to load, so this text holds 31,101 verses rather than 31,102. It "
                + "carries no annotation of any kind, and it states its own numbering in 261 places.",
            RightsNote =
                "Public domain by age and stated so by eBible in all three places, and the arithmetic "
                + "agrees: the latest of the three translators died in 1899. CrossWire distributes "
                + "the same edition marked Public Domain while its own description line reads "
                + "\"Copyright by R. Bockhaus Verlag, Germany\" — one file saying both things, which "
                + "is why the statement taken is eBible's rather than that one. What R. Brockhaus "
                + "does hold is the revised Elberfelder of 1960 and after, which is a different text.",
            Citation =
                "Elberfelder Bibel, unrevidierte Ausgabe von 1905, in the digital edition eBible.org "
                + "publishes as deuelo.",
        },

        ["ReinaValera1909"] = Definition(
            ReinaValera, "spaRV1909", "Reina-Valera Bible", "Santa Biblia Reina-Valera", "spa", 1569,
            "Byzantine") with
        {
            Translators = "Casiodoro de Reina (1520-1594), revised by Cipriano de Valera (1531-1602)",
            Editors = "The revisers the British and Foreign Bible Society engaged for the 1909 edition",
            Edition = "The 1909 revision, the last Reina-Valera that is out of copyright",
            EditionYear = 1909,
            About =
                "Casiodoro de Reina, a Spanish monk who left Seville ahead of the Inquisition, "
                + "printed the whole Bible in Spanish at Basel in 1569 — the Biblia del Oso, from "
                + "the bear on its title page — and Cipriano de Valera revised it in 1602. What "
                + "followed is a chain of revisions, and only the ones before 1909 are free: the "
                + "1960 that most Spanish readers know is held by Sociedades Bíblicas Unidas and "
                + "licensed by the verse. This is the 1909, and its Greek is the Textus Receptus "
                + "throughout — the heavenly witnesses of 1 John 5:7 are printed, and so are Acts "
                + "8:37, Matthew 17:21 and 18:11, Luke 17:36, John 5:4 and the doxology of the "
                + "Lord's Prayer. The 3,501 spans its annotation marks as words the translators "
                + "supplied are kept: they are the italics of a printed Reina-Valera and are the "
                + "edition's own. "
                + "It is the one text here that is not placed in the English numbering. eBible "
                + "renumbered both German files and recorded what each verse is called at home; it "
                + "did neither for this one, so 18 verse slots stand empty where the Spanish's own "
                + "division runs ahead of the English, the chapter after each seam is one to three "
                + "verses late, and its last verse holds two. Nothing is missing. 216 of its 31,102 "
                + "verses are at an address other than the one Luther's German uses for the same "
                + "words, in ten chapters — "
                + "Numbers 13 and 30, 1 Samuel 24, 2 Chronicles 33, Job 39 and 40, Hosea 12, "
                + "Jonah 2, 1 Kings 22 and 1 Chronicles 21.",
            RightsNote =
                "The text is public domain and says so in all three of eBible's places, and Valera "
                + "died in 1602.",
            Citation =
                "Santa Biblia, Antigua versión de Casiodoro de Reina revisada por Cipriano de Valera, "
                + "revisión de 1909, in the digital edition eBible.org publishes as spaRV1909.",
        },

        ["Segond1910"] = Definition(
            Segond, "fraLSG", "Louis Segond Bible", "Louis Segond 1910", "fra", 1880, "Mixed") with
        {
            Versification = Versification.Original,
            Translators = "Louis Segond (1810-1885)",
            Edition = "The revision of 1910",
            EditionYear = 1910,
            About =
                "Louis Segond, a pastor of Geneva, translated the Old Testament from the Hebrew, published "
                + "in 1874, and the New Testament from the Greek in 1880. The text served here is the "
                + "revision of 1910, the Bible French Protestants read for most of the twentieth century "
                + "and the last Segond that is out of copyright; the Segond 21 and the Nouvelle Segond "
                + "Révisée are later and are not. It numbers most of the Old Testament as the Hebrew "
                + "does — a psalm's title is its first verse, and Exodus 8, Leviticus 6 and Numbers 30 "
                + "open where the Hebrew opens them — but gives Joel three chapters and Malachi four as "
                + "the English does, and divides the end of Job and of Ecclesiastes 11 in its own way. "
                + "Its New Testament prints Acts 8:37 and the doxology of the Lord's Prayer, and not the "
                + "heavenly witnesses of 1 John 5:7.",
            RightsNote =
                "The text is public domain and says so in all three of eBible's places, and Segond died in "
                + "1885. The Strong tagging that arrives with it is not loaded. eBible names nobody for "
                + "it, and it is not a claim about words: \"créa les\" both carry H1254 and \"et la "
                + "terre\" all three H8064 in Genesis 1:1. The book introductions and section "
                + "headings of eBible's edition are its editors' and are not loaded either.",
            Citation =
                "La Sainte Bible, traduction de Louis Segond, révision de 1910, in the digital edition "
                + "eBible.org publishes as fraLSG.",
        },

        ["VanDyck1865"] = Definition(
            VanDyck, "arb-vd", "Van Dyck Bible", "الكتاب المقدس، ترجمة فان دايك", "arb", 1865,
            "Byzantine") with
        {
            Direction = TextDirection.RightToLeft,
            Translators =
                "Eli Smith (1801-1857) and Cornelius Van Alen Van Dyck (1818-1895), of the American "
                + "mission in Syria",
            About =
                "The Arabic Bible of the American mission in Beirut. Eli Smith began it in 1847 and died "
                + "in 1857 with part of it drafted; Cornelius Van Dyck revised what he had done and "
                + "finished it, the New Testament in 1860 and the whole Bible in 1865, and the American "
                + "Bible Society has printed it since. It is the Bible of the Arabic-speaking Protestant "
                + "churches, and it is printed fully vowelled.",
            RightsNote =
                "Public domain and stated so by eBible in all three places; Van Dyck died in 1895. "
                + "eBible's edition adds section headings of its own, which are not loaded.",
            Citation =
                "الكتاب المقدس, the Smith-Van Dyck translation, in the digital edition eBible.org "
                + "publishes as arb-vd.",
        },

        ["IrvHindi2019"] = Definition(
            IrvHindi, "hin2017", "Indian Revised Version (Hindi)",
            "इंडियन रिवाइज्ड वर्जन (IRV) हिंदी - 2019", "hin", 2019, "Alexandrian") with
        {
            RightsHolder = "Bridge Connectivity Solutions Pvt. Ltd.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Bridge Connectivity Solutions",
            Edition = "The edition of 2019",
            About =
                "A revision of the Hindi Bible prepared by Bridge Connectivity Solutions between 2017 and "
                + "2019 and released under an open licence, which makes it the only complete Hindi Bible "
                + "that anyone may take. Its Greek is a critical text: the heavenly witnesses of 1 John "
                + "5:7 are absent and the doxology of the Lord's Prayer stands in brackets. It prints "
                + "cross references in brackets in the running text, which are read here as the cross "
                + "references they are.",
            RightsNote =
                "Copyright 2017, 2018, 2019 Bridge Connectivity Solutions, under Creative Commons "
                + "Attribution-ShareAlike 4.0, stated in all three of eBible's places. ShareAlike binds "
                + "an adaptation of this text, such as its searchable form, and not the texts it is read "
                + "beside or the links that say which of its words renders which Hebrew or Greek word. "
                + "The text is served unchanged; the introductions and section headings of this edition "
                + "are its editors' and are not loaded.",
            Citation =
                "इंडियन रिवाइज्ड वर्जन (IRV) हिंदी - 2019, © 2017, 2018, 2019 Bridge Connectivity "
                + "Solutions, CC BY-SA 4.0, in the digital edition eBible.org publishes as hin2017.",
        },

        ["BiblicaUkrainian2022"] = Definition(
            BiblicaUkrainian, "ukronpu", "Biblica® Open New Ukrainian Translation",
            "Бібліка® Відкрита Новий Переклад Українською", "ukr", 2022, "Alexandrian") with
        {
            Versification = Versification.Original,
            RightsHolder = "Biblica, Inc.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Biblica's Ukrainian translation team",
            Edition = "The New Testament and Psalms of 2022",
            About =
                "A new translation into present-day Ukrainian, made by Biblica and published in 2022 as the New "
                + "Testament and the Psalms; the Old Testament apart from the Psalms has not been published. Its "
                + "Greek is a critical text: the heavenly witnesses of 1 John 5:7 appear only in a footnote, and "
                + "Acts 8:37 and the doxology of the Lord's Prayer are printed with a note that early manuscripts "
                + "lack them. Its Psalms are numbered as the Hebrew numbers them, a psalm's title being its first "
                + "verse.",
            RightsNote =
                "Copyright 2022 Biblica, Inc., under Creative Commons Attribution-ShareAlike 4.0, stated in all "
                + "three of eBible's places and on Biblica's own open.bible. ShareAlike binds an adaptation of this "
                + "text, such as its searchable form, and not the texts it is read beside. The text is served "
                + "unchanged and under Biblica's name and mark, as its terms ask of an unmodified copy; the section "
                + "headings of this edition are its editors' and are not loaded. \"Biblica\" is a trademark "
                + "registered in the United States Patent and Trademark Office by Biblica, Inc., used with "
                + "permission.",
            Citation =
                "Новий Завіт і Книга Псалмів, Бібліка® Відкрита Новий Переклад Українською™ © 2022 Biblica, Inc. "
                + "New Testament and Psalms, Biblica® Open New Ukrainian Translation™ Copyright © 2022 by Biblica, "
                + "Inc., CC BY-SA 4.0, in the digital edition eBible.org publishes as ukronpu. The original work by "
                + "Biblica, Inc. is available for free at www.biblica.com and open.bible. «Biblica» (Бібліка) є "
                + "товарною знакою зареєстрованою в бюро патентів та торгових марок США компанією «Biblica, Inc.» "
                + "Використовуються з дозволу.",
        },

        ["BiblicaSlovak2023"] = Definition(
            BiblicaSlovak, "slk", "Biblica® Open Slovak Hope for All New Testament",
            "Biblica® Nádej pre každého, verejne dostupné", "slk", 1993, "Alexandrian") with
        {
            RightsHolder = "Biblica, Inc.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Biblica's Slovak translation team",
            Edition = "The open New Testament of 2023",
            EditionYear = 2023,
            About =
                "A translation of the New Testament into present-day Slovak made by Biblica, first published in 1993 "
                + "and released in 2023 as an open edition; no Old Testament has been published. It renders the "
                + "sense in plain sentences rather than word for word. Its Greek is a critical text: the verses the "
                + "oldest manuscripts lack (Matthew 17:21, 18:11, 23:14, Acts 8:37 and others) are printed in square "
                + "brackets with a note saying so, the doxology of the Lord's Prayer in parentheses, and 1 John 5:7 "
                + "has no heavenly witnesses. Three times it renders two verses as one, 2 Timothy 4:3-4, Philemon "
                + "23-24 and 2 John 2-3, so it holds 7,955 verses.",
            RightsNote =
                "Copyright 1993, 2023 Biblica, Inc., under Creative Commons Attribution-ShareAlike 4.0, stated in all "
                + "three of eBible's places. ShareAlike binds an adaptation of this text, and not the texts it is read "
                + "beside or the links that say which of its words renders which Greek word. The text is served "
                + "unchanged and under Biblica's name and mark, as its terms ask of an unmodified copy; the section "
                + "headings of this edition are its editors' and are not loaded. \"Biblica\" is a trademark registered "
                + "in the United States Patent and Trademark Office by Biblica, Inc., used with permission.",
            Citation =
                "Biblica® Nádej pre každého, verejne dostupné™ Copyright © 1993, 2023 od Biblica, Inc. Biblica® Open "
                + "Slovak Hope for All New Testament™ Copyright © 1993, 2023 by Biblica, Inc., CC BY-SA 4.0, in the "
                + "digital edition eBible.org publishes as slk. The original work by Biblica, Inc. is available for "
                + "free at www.biblica.com and open.bible. „Biblica“ je ochranná známka registrovaná na Úrade pre "
                + "patenty a ochranné známky Spojených štátov amerických spoločnosťou Biblica, Inc. Použité so "
                + "súhlasom spoločnosti.",
        },

        ["Kralice1613"] = Definition(
            Kralice, "ces1613", "Bible of Kralice", "Bible kralická", "ces", 1593, "Byzantine") with
        {
            Versification = Versification.Original,
            Translators =
                "The scholars of the Unity of the Brethren: Jan Blahoslav (1523-1571) for the New Testament, and "
                + "for the Old Testament Mikuláš Albrecht z Kaménka, Lukáš Helic, Jan Eneáš, Izaiáš Cibulka, Jiří "
                + "Strejc, Jan Efraim, Pavel Jessen and Jan Kapita",
            Edition = "The last Kralice edition, of 1613, in one volume",
            EditionYear = 1613,
            About =
                "The Bible the Unity of the Brethren translated from the Hebrew and the Greek and printed at Kralice "
                + "in Moravia: Blahoslav's New Testament of 1564 and an Old Testament made by a council of the "
                + "Unity's scholars, published in six volumes between 1579 and 1593 and in one volume in 1594, 1596 "
                + "and 1613. Its Czech was the model of the written language for three centuries, and Slovak "
                + "Protestants read it too. Its New Testament follows the Received Text: the heavenly witnesses of "
                + "1 John 5:7, Acts 8:37 and the doxology of the Lord's Prayer are printed. It numbers the Psalms as "
                + "the Hebrew does, a psalm's title being its first verse, and divides Joel and Malachi as the King "
                + "James does.",
            RightsNote =
                "Public domain by age, and stated so by eBible in its catalogue, on its copyright page and in the "
                + "copy of that page inside the archive; CrossWire distributes the same edition, from Czech "
                + "Wikisource, as Public Domain too.",
            Citation =
                "Bible svatá aneb všecka svatá Písma Starého i Nového zákona, podle posledního vydání kralického "
                + "z roku 1613, in the digital edition eBible.org publishes as ces1613.",
        },

        ["UpdatedGdansk2018"] = Definition(
            UpdatedGdansk, "polubg", "Updated Gdańsk Bible", "Uwspółcześniona Biblia Gdańska", "pol", 2017,
            "Byzantine") with
        {
            RightsHolder = "Fundacja Wrota Nadziei (Gate of Hope Foundation)",
            Licence = "CC-BY-ND-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-nd/4.0/",
            Redistribution = Redistribution.NonCommercialOnly,
            Translators = "Fundacja Wrota Nadziei, revising the Gdańsk Bible of 1632",
            Edition = "The edition of 2018",
            EditionYear = 2018,
            About =
                "The Gdańsk Bible of 1632, the Bible of Polish Protestants for three centuries, brought into "
                + "present-day Polish by the Gate of Hope Foundation of Toruń, whose founders Brent Riggs and Joe West "
                + "worked with Polish colleagues to update its grammar and vocabulary; the New Testament came first and "
                + "the whole Bible in 2017. Its New Testament follows the Received Text as the 1632 Bible did: the "
                + "heavenly witnesses of 1 John 5:7, Acts 8:37 and the doxology of the Lord's Prayer are printed. "
                + "The words its translators supplied are marked as the edition marks them, and the Psalms' titles "
                + "stand before the first verse.",
            RightsNote =
                "Copyright 2018 Fundacja Wrota Nadziei, under Creative Commons Attribution-NoDerivatives 4.0, stated "
                + "on eBible's copyright page and in the copy of it inside the archive; CrossWire distributes the same "
                + "translation as \"Copyrighted; Free non-commercial distribution\" with the foundation's note that it "
                + "may be copied free of charge and unchanged; the stricter of the two is kept, so it is served for "
                + "non-commercial use. The text is served unchanged, every word and every "
                + "mark of punctuation as the edition prints them; the links beside it say which of its words "
                + "renders which Hebrew or Greek word and change none of them.",
            Citation =
                "Uwspółcześniona Biblia Gdańska, copyright © 2018 Fundacja Wrota Nadziei, CC BY-ND 4.0, in the "
                + "digital edition eBible.org publishes as polubg.",
        },

        ["BibliaBereia"] = Definition(
            Bereia, "-", "Berean Bible in Portuguese", "Bíblia Bereia", "por", 2025, "Alexandrian") with
        {
            SourceUrl = "https://www.bibliabereia.org/baixar",
            Licence = "CC0-1.0",
            LicenceUrl = "https://creativecommons.org/publicdomain/zero/1.0/",
            Translators =
                "Begun as a machine draft from the English of the Berean Standard Bible, then revised against the "
                + "Hebrew, Aramaic and Greek by AI agents whose every change a human editor read and accepted or "
                + "reverted",
            Edition = "The text of 29 November 2026, as its makers published it while the revision goes on",
            EditionYear = 2026,
            About =
                "A translation of the whole Bible into Brazilian Portuguese that began as an AI draft from the English "
                + "of the Berean Standard Bible that BibleHub provided in 2025. Since then it has been brought back "
                + "to the originals in passes over each book: AI agents compare the Portuguese with the Hebrew, Aramaic "
                + "and Greek word by word and propose corrections, each showing the passage of the original that "
                + "justifies it, another agent tries to refute them, and a human editor reads every changed line and "
                + "accepts or reverts it. Its makers say it is still being revised: a book is left alone when a pass "
                + "finds almost nothing to correct, then takes readers' suggestions and a yearly revision for three "
                + "years before it is fixed. This copy is the archive they published on 29 November 2026. Its New "
                + "Testament follows the critical Greek text: the verses the oldest manuscripts lack (Matthew 17:21, "
                + "Acts 8:37, Romans 16:24 and others) stand in square brackets with a note saying so, and the heavenly "
                + "witnesses of 1 John 5:7 are given only in a note. It writes the divine name as YaHWeH, and a psalm's "
                + "title stands before its first verse.",
            RightsNote =
                "Dedicated to the public domain by its makers under Creative Commons CC0 1.0 Universal, stated on "
                + "their download page and in the archive's own LEIA-ME.txt. The text is served as they published it; "
                + "its section headings and the parallel passages printed under them are its editors' and are not "
                + "loaded. Because the text is still revised, the archive is pinned by its SHA-256, and a later "
                + "revision is a new copy to read and load, not a silent change of this one.",
            Citation =
                "Bíblia Bereia, dedicada ao domínio público sob a Creative Commons CC0 1.0 Universal, "
                + "www.bibliabereia.org, the USFM archive of 29 November 2026 (SHA-256 "
                + "258e91596113cda4047a0f8fc9da747575dc91939a2cc6ac93a3afa18762a332).",
        },

        ["BiblicaPortuguese2007"] = Definition(
            BiblicaPortuguese, "poronbv", "Biblica® Open Nova Bíblia Viva 2007", "Biblica® Open Nova Bíblia Viva",
            "por", 2007, "Alexandrian") with
        {
            RightsHolder = "Biblica, Inc.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Biblica's Portuguese translation team",
            Edition = "The open edition of 2007, revised in 2010",
            EditionYear = 2010,
            About =
                "Biblica's translation of the whole Bible into present-day Brazilian Portuguese, published in 2007 and "
                + "revised in 2010, and released under an open licence. It renders the sense in plain, spoken "
                + "sentences rather than word for word: John 1:1 reads \"No princípio era aquele que é a Palavra\". "
                + "Its New Testament leans on the critical Greek text, putting the doxology of the Lord's Prayer in a "
                + "note and printing no heavenly witnesses in 1 John 5:7, though Matthew 17:21, Acts 8:37 and Romans "
                + "16:24 stand in the text. A psalm's title stands before its first verse.",
            RightsNote =
                "Copyright 2007, 2010 Biblica, Inc., under Creative Commons Attribution-ShareAlike 4.0, as Biblica "
                + "states on its own open.bible and as eBible repeats on its copyright page and in the copy of it "
                + "inside the archive. ShareAlike binds an adaptation of this text, and not the texts it is read "
                + "beside or the links that say which of its words renders which Hebrew or Greek word. The text is "
                + "served unchanged and under Biblica's name and mark, as its terms ask of an unmodified copy; the "
                + "section headings and the speakers' names over the Song of Songs are its editors' and are not "
                + "loaded. \"Biblica\" is a trademark registered in the United States Patent and Trademark Office by "
                + "Biblica, Inc., used with permission.",
            Citation =
                "Biblica® Open Nova Bíblia Viva™ Copyright © 2007, 2010 by Biblica, Inc., CC BY-SA 4.0, in the digital "
                + "edition eBible.org publishes as poronbv. The original work by Biblica, Inc. is available for free "
                + "at www.biblica.com and open.bible. “Biblica” é uma marca registrada na Oficina de Patentes e Marcas "
                + "dos Estados Unidos por Biblica, Inc. Usado com permissão.",
        },

        ["BiblicaCzech2012"] = Definition(
            BiblicaCzech, "ceslb", "Biblica® Open Czech Living New Testament", "Biblica® Open Slovo na cestu", "ces",
            1988, "Alexandrian") with
        {
            RightsHolder = "Biblica, Inc.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Biblica's Czech translation team",
            Edition = "The open New Testament of 2012",
            EditionYear = 2012,
            About =
                "Biblica's paraphrase of the New Testament in present-day Czech, Slovo na cestu, first published in "
                + "1988, revised in 2000 and 2012, and released under an open licence; no Old Testament has been "
                + "published. It explains as it goes rather than translating word for word: John 1:1 reads \"Kristus "
                + "existoval od věčnosti, byl stále s Bohem Otcem a byl to Bůh sám\". In 471 places it renders two or "
                + "more verses as one, so it holds 7,301 verses. The doxology of the Lord's Prayer and Acts 8:37 are "
                + "printed, and 1 John 5:7 has no heavenly witnesses.",
            RightsNote =
                "Copyright 1988, 2000, 2012 Biblica, Inc., under Creative Commons Attribution-ShareAlike 4.0, as "
                + "Biblica states on its own open.bible and as eBible repeats on its copyright page and in the copy of "
                + "it inside the archive. ShareAlike binds an adaptation of this text, and not the texts it is read "
                + "beside or the links that say which of its words renders which Greek word. The text is served "
                + "unchanged and under Biblica's name and mark, as its terms ask of an unmodified copy; the section "
                + "headings of this edition are its editors' and are not loaded. \"Biblica\" is a trademark registered "
                + "in the United States Patent and Trademark Office by Biblica, Inc., used with permission.",
            Citation =
                "Biblica® Open Slovo na cestu™ Biblica® Open Czech Living New Testament™ Copyright © 1988, 2000, 2012 "
                + "by Biblica, Inc., CC BY-SA 4.0, in the digital edition eBible.org publishes as ceslb. The original "
                + "work by Biblica, Inc. is available for free at www.biblica.com and open.bible. “Biblica” is a "
                + "trademark registered in the United States Patent and Trademark Office by Biblica, Inc. Used with "
                + "permission.",
        },

        ["BiblicaSwahili2015"] = Definition(
            BiblicaSwahili, "swhonen", "Biblica® Open Kiswahili Contemporary Version (Neno) 2015",
            "Biblica® Toleo Wazi la Neno: Biblia Takatifu", "swh", 1984, "Alexandrian") with
        {
            RightsHolder = "Biblica, Inc.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Biblica's Swahili translation team",
            Edition = "The edition of 2015 (Kenya)",
            EditionYear = 2015,
            About =
                "Biblica's translation of the whole Bible into present-day Swahili, Neno: Biblia Takatifu, first "
                + "published in 1984 and revised in 1989, 2009 and 2015, and released under an open licence. It renders the "
                + "sense in plain sentences. The verses and phrases later manuscripts add are printed in square brackets: the "
                + "doxology of the Lord's Prayer, Matthew 17:21, Acts 8:37, Romans 16:24 and the heavenly witnesses "
                + "of 1 John 5:7. A psalm's title stands before its first verse.",
            RightsNote =
                "Copyright 1984, 1989, 2009, 2015 Biblica, Inc., under Creative Commons Attribution-ShareAlike 4.0, "
                + "as Biblica states on its own open.bible and as eBible repeats on its copyright page and in the copy "
                + "of it inside the archive. ShareAlike binds an adaptation of this text, and not the texts it is read "
                + "beside or the links that say which of its words renders which Hebrew or Greek word. The text is "
                + "served unchanged and under Biblica's name and mark, as its terms ask of an unmodified copy; the "
                + "section headings and the speakers' names over the Song of Songs are its editors' and are not "
                + "loaded. \"Biblica\" is a trademark registered in the United States Patent and Trademark Office by "
                + "Biblica, Inc., used with permission.",
            Citation =
                "Biblica® Toleo Wazi la Neno: Biblia Takatifu™ Hakimiliki © 1984, 1989, 2009, 2015 na Biblica, Inc. "
                + "Biblica® Open Kiswahili Contemporary Version™ Copyright © 1984, 1989, 2009, 2015 by Biblica, Inc., "
                + "CC BY-SA 4.0, in the digital edition eBible.org publishes as swhonen. The original work by Biblica, "
                + "Inc. is available for free at www.biblica.com and open.bible. “Biblica” ni alama ya biashara "
                + "iliyosajiliwa katika Ofisi ya Hataza na Alama za Biashara Marekani (United States Patent and "
                + "Trademark Office) na shirika la Biblica, Inc. Imetumiwa na ruhusa. “Biblica” is a trademark "
                + "registered in the United States Patent and Trademark Office by Biblica, Inc. Used with permission.",
        },

        ["BiblicaTagalog2025"] = Definition(
            BiblicaTagalog, "-", "Biblica® Open Tagalog Contemporary Bible 2025", "Biblica® Open Ang Salita ng Diyos",
            "tgl", 2009, "Alexandrian") with
        {
            SourceUrl = "https://open.bible/bibles/biblica-open-tagalog-contemporary-bible-2025",
            RightsHolder = "Biblica, Inc.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Biblica's Tagalog translation team",
            Edition = "The open edition of 2025, revision 2 of 28 October 2025",
            EditionYear = 2025,
            About =
                "Biblica's translation of the whole Bible into present-day Tagalog, Ang Salita ng Diyos, first published "
                + "in 2009, revised in 2011, 2014 and 2025, and released under an open licence. It renders the sense in "
                + "plain sentences: John 1:1 reads \"Nang pasimula, naroon na ang Salita\". The verses and passages later "
                + "manuscripts add stand in square brackets, each with a note that some manuscripts lack it: the doxology "
                + "of the Lord's Prayer, Matthew 17:21, Acts 8:37, Romans 16:24 and the longer ending of Mark; 1 John 5:7 "
                + "has no heavenly witnesses. The divine name is Panginoon, set in small capitals, and a psalm's title "
                + "stands before its first verse.",
            RightsNote =
                "Copyright 2009, 2011, 2014, 2025 Biblica, Inc., as every file of the edition states, under Creative "
                + "Commons Attribution-ShareAlike 4.0, as Biblica states on its own open.bible, whose page gives the "
                + "years as 2009, 2011, 2014, 2015. ShareAlike binds an adaptation of this text, and not the texts it is "
                + "read beside or the links that say which of its words renders which Hebrew or Greek word. The text is "
                + "served unchanged and under Biblica's name and mark, as its terms ask of an unmodified copy; the "
                + "section headings, the passages printed under them and the speakers' names over the Song of Songs are "
                + "its editors' and are not loaded. \"Biblica\" is a trademark registered in the United States Patent "
                + "and Trademark Office by Biblica, Inc., used with permission.",
            Citation =
                "Biblica® Open Ang Salita ng Diyos™ Biblica® Open Tagalog Contemporary Bible™ Copyright © 2009, 2011, "
                + "2014, 2025 by Biblica, Inc., CC BY-SA 4.0, the USFM of revision 2 (28 October 2025) Biblica publishes "
                + "on open.bible. The original work by Biblica, Inc. is available for free at www.biblica.com and "
                + "open.bible. “Biblica” is a trademark registered in the United States Patent and Trademark Office by "
                + "Biblica, Inc. Used with permission.",
        },

        ["ElberfelderBibelkommentare2019"] = Definition(
            ElberfelderBibelkommentare, "deuelbbk", "Elberfelder Translation (Version of bibelkommentare.de)",
            "Elberfelder Übersetzung (Version von bibelkommentare.de)", "deu", 1871, "Mixed") with
        {
            Versification = Versification.Original,
            RightsHolder = "Verbreitung des christlichen Glaubens e.V.",
            Licence = "CC-BY-NC-ND-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-nc-nd/4.0/",
            Redistribution = Redistribution.NonCommercialOnly,
            Translators =
                "John Nelson Darby (1800-1882), Carl Brockhaus (1822-1899) and Julius Anton von Poseck (1816-1896); "
                + "the words brought up to date by the bibelkommentare.de team",
            Edition = "bibelkommentare.de's text version 1.2 of 18 June 2021, first released in 2019",
            EditionYear = 2021,
            About =
                "The unrevised Elberfelder the Brethren made at Elberfeld (the New Testament in 1855, the whole Bible in "
                + "1871), in the text of 1932, with the words bibelkommentare.de's team replaced where German no longer "
                + "uses them, following the Duden: the divine name is HERR where the older printings have Jehova, so Psalm "
                + "23:1 reads \"Der HERR ist mein Hirte\", and Pfennig and Heller are Cent. The translators' footnotes, "
                + "which give the literal wording and other possible renderings, are loaded beside the verse, and the "
                + "words they supplied are marked. Its numbering is the German Bibles': a psalm's title is its first verse "
                + "and the Old Testament is numbered as the Hebrew is. Its Greek is the Elberfelder's: the doxology of the "
                + "Lord's Prayer, Acts 8:37 and the heavenly witnesses of 1 John 5:7 are absent, and the longer ending of "
                + "Mark stands in square brackets.",
            RightsNote =
                "Copyright 2019 Verbreitung des christlichen Glaubens e.V., under Creative Commons Attribution-"
                + "NonCommercial-NoDerivatives 4.0, as the association states on its own bibelkommentare.de and on "
                + "open.bible, where it publishes this text. It is served for non-commercial use, every word, footnote and "
                + "mark of punctuation as the edition prints them, and no correction is made to it; the links beside it say "
                + "which of its words renders which Hebrew or Greek word and change none of them.",
            Citation =
                "Elberfelder Übersetzung (Version von bibelkommentare.de), © 2019 Verbreitung des christlichen Glaubens "
                + "e.V., www.bibelkommentare.de, CC BY-NC-ND 4.0 (https://creativecommons.org/licenses/by-nc-nd/4.0/), "
                + "text version 1.2, in the digital edition eBible.org publishes as deuelbbk.",
        },

        ["Textbibel1906"] = Definition(
            Textbibel, "deutkw", "Textbibel of Kautzsch and Weizsäcker", "Textbibel von Kautzsch und Weizsäcker", "deu",
            1899, "Alexandrian") with
        {
            Versification = Versification.Original,
            Translators =
                "Emil Kautzsch (1841-1910) and his collaborators for the Old Testament (Friedrich Baethgen, Hermann "
                + "Guthe, Adolf Kamphausen, Rudolf Kittel, Karl Marti, Johann Wilhelm Rothstein, Victor Ryssel, Carl "
                + "Siegfried, Albert Socin); Carl Weizsäcker (1822-1899) for the New Testament",
            Edition = "The edition of 1906 (J. C. B. Mohr, Tübingen), as textbibel.de typed it",
            EditionYear = 1906,
            About =
                "The scholars' German Bible of its day: Kautzsch's Old Testament, translated from the Hebrew with nine "
                + "colleagues and first published in 1894, and Weizsäcker's New Testament of 1875 from Tischendorf's "
                + "Greek, joined as the Textbibel in 1899. It meant to say what the text says rather than to be read "
                + "aloud in church, and it writes the divine name as Jahwe: Psalm 23:1 reads \"Jahwe ist mein Hirte\". "
                + "Its Old Testament is numbered as the Hebrew is, a psalm's title being its first verse. Its spelling is "
                + "the 1901 reform's (daß), with a few later spellings where the typed copy has them. The doxology of the "
                + "Lord's Prayer and the heavenly witnesses of 1 John 5:7 are absent; Matthew 23:14, Luke 17:36 and Acts "
                + "8:37 stand in the text.",
            RightsNote =
                "Public domain by age. Published in 1906; Weizsäcker died in 1899, Kautzsch in 1910, and the last of the "
                + "Old Testament collaborators, Hermann Guthe, in 1936, so seventy years have run for every part. eBible "
                + "states Public Domain in its catalogue, on its copyright page and in the copy of that page inside the "
                + "archive, and names its source, textbibel.de, typed with the help of Hans J. Herbst. The section "
                + "headings of this copy are not loaded.",
            Citation =
                "Textbibel des Alten und Neuen Testaments, herausgegeben von E. Kautzsch und C. Weizsäcker, 1906, as "
                + "textbibel.de typed it, in the digital edition eBible.org publishes as deutkw.",
        },

        ["BiblicaPolish2016"] = Definition(
            BiblicaPolish, "polsz", "Biblica® Open Polish Living New Testament 2016",
            "Biblica® Słowo Życia, otwarty dostęp", "pol", 1991, "Alexandrian") with
        {
            RightsHolder = "Biblica, Inc.",
            Licence = "CC-BY-SA-4.0",
            LicenceUrl = "https://creativecommons.org/licenses/by-sa/4.0/",
            Redistribution = Redistribution.ShareAlike,
            Translators = "Biblica's Polish translation team",
            Edition = "The open New Testament of 2016",
            EditionYear = 2016,
            About =
                "Biblica's translation of the New Testament into present-day Polish, Słowo Życia, first published in "
                + "1991, revised in 2005 and 2016, and released under an open licence; no Old Testament has been published. "
                + "It renders the sense in plain sentences and often says more than the Greek to make it clear: John 1:1 "
                + "reads \"Na początku było Słowo. Było ono u Boga i było Bogiem\". In a few places it renders two verses as "
                + "one. The doxology of the Lord's Prayer and Acts 8:37 are absent, and 1 John 5:7 has no heavenly "
                + "witnesses.",
            RightsNote =
                "Copyright 1991, 2005, 2016 Biblica, Inc., under Creative Commons Attribution-ShareAlike 4.0, as Biblica "
                + "states on its own open.bible and as eBible repeats on its copyright page and in the copy of it inside the "
                + "archive. ShareAlike binds an adaptation of this text, and not the texts it is read beside or the links "
                + "that say which of its words renders which Greek word. The text is served unchanged and under Biblica's "
                + "name and mark, as its terms ask of an unmodified copy; the section headings of this edition are its "
                + "editors' and are not loaded. \"Biblica\" is a trademark registered in the United States Patent and "
                + "Trademark Office by Biblica, Inc., used with permission.",
            Citation =
                "Biblica® Słowo Życia, otwarty dostęp™ Copyright © 1991, 2005, 2016 by Biblica, Inc. Biblica® Open Polish "
                + "Living New Testament™ Copyright © 1991, 2005, 2016 by Biblica, Inc., CC BY-SA 4.0, in the digital "
                + "edition eBible.org publishes as polsz. The original work by Biblica, Inc. is available for free at "
                + "www.biblica.com and open.bible. „Biblica” jest znakiem towarowym zarejestrowanym w Amerykańskim Urzędzie "
                + "ds. Patentów i Znaków Towarowych przez Biblica, Inc. Wykorzystano za zgodą. “Biblica” is a trademark "
                + "registered in the United States Patent and Trademark Office by Biblica, Inc. Used with permission.",
        },

        ["TamilOldVersion1957"] = Definition(
            TamilOldVersion, "-", "Tamil Sathiyavedam, Old Version (1957)", "சத்தியவேதம்", "tam", 1957, "Byzantine") with
        {
            SourceUrl = "https://github.com/tfbf/Bible-Tamil-Sathiyavedam-1957/tree/23abdb4445e54ddc857d5651931292a70baed72a",
            LicenceUrl = "https://archive.org/details/Tamil-Bible-BSI-OV-1957",
            Translators = "The Bible Society of India and Ceylon",
            Edition = "The printing of the Bible Society of India and Ceylon, Madras, 1957, as The Free Bible Foundation typed it",
            About =
                "The Tamil Bible Protestant churches have read for generations, the Old Version, as the Bible Society of India and "
                + "Ceylon printed it at Madras in 1957 under the title Sathiyavedam. Its title page says it was translated into Tamil "
                + "from the original languages and revised with the earlier translations. It is numbered as the English Bibles are "
                + "and follows the Received Text in the New Testament: the doxology of the Lord's Prayer and Acts 8:37 stand in the "
                + "text, and the heavenly witnesses of 1 John 5:7 in parentheses. The typed copy leaves out the psalms' titles and "
                + "the printing's cross references.",
            RightsNote =
                "Public domain in India and the EU (Bible Society of India and Ceylon, 1957); digitization MIT, The Free Bible "
                + "Foundation. A work published in India without its authors' names is protected for sixty years from "
                + "publication, so this printing has been in the public domain there since 2018, and the EU gives a work from "
                + "outside it no longer term than its country of origin. The Free Bible Foundation typed it from the scans it "
                + "published on the Internet Archive and shares its typing under the MIT licence. The text is served as typed, "
                + "but for a slash the typing sets before Genesis 4:1 and two verse numbers it sets in parentheses inside "
                + "1 Samuel 20:42 and Psalm 127:5, which are left out.",
            Citation =
                "சத்தியவேதம் (Sathiyavedam), The Bible Society of India and Ceylon, Madras, 1957; typed by volunteers of The Free "
                + "Bible Foundation (www.tfbf.in), github.com/tfbf/Bible-Tamil-Sathiyavedam-1957 at commit 23abdb4, MIT licence, "
                + "Copyright (c) 2019 The Free Bible Foundation.",
        },
    };

    /// <summary>
    /// Editions whose typing escapes characters as HTML does, as The Free Bible Foundation's Tamil writes a quotation mark
    /// <c>&amp;quot;</c> in twenty verses: the references are read as the characters they stand for.
    /// </summary>
    private static readonly HashSet<string> CharacterReferences = new(["TamilOldVersion1957"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Editions that give a book no <c>\h</c> or <c>\toc1</c> and print its name only in its title, over two lines where the
    /// printing sets it so (<c>\mt1 சாமுவேலின்</c>, <c>\mt2 முதலாம் புஸ்தகம்</c>) and with an English line beside them: the
    /// book is named by the title's lines in the edition's own script, in the order printed.
    /// </summary>
    private static readonly HashSet<string> NamedByTheirTitle = new(["TamilOldVersion1957"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The books an edition holds where it is not a whole Bible, by canonical ordinal. Biblica has
    /// published the Psalms and the New Testament of its Ukrainian and nothing else.
    /// </summary>
    private static readonly Dictionary<string, int[]> Holds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BiblicaUkrainian2022"] = [19, .. Enumerable.Range(40, 27)],
        ["BiblicaSlovak2023"] = [.. Enumerable.Range(40, 27)],
        ["BiblicaCzech2012"] = [.. Enumerable.Range(40, 27)],
        ["BiblicaPolish2016"] = [.. Enumerable.Range(40, 27)],
    };

    /// <summary>
    /// Misprints in the names eBible's files give their books, which every page naming the book would
    /// repeat. Both German editions spell Chronicles <c>Chonik</c> in all four of its headings.
    /// </summary>
    private static readonly (string Misprint, string Correction)[] BookNameMisprints = [("Chonik", "Chronik")];

    /// <summary>
    /// Editions whose section headings, book introductions and outlines are their publishers',
    /// printed over the text; they are dropped rather than read as words of the verse beside them.
    /// </summary>
    private static readonly HashSet<string> HeadingsAreTheEditors =
        new(["Segond1910", "VanDyck1865", "IrvHindi2019", "BiblicaUkrainian2022", "BiblicaSlovak2023", "BibliaBereia",
            "BiblicaPortuguese2007", "BiblicaCzech2012", "BiblicaSwahili2015", "BiblicaTagalog2025", "BiblicaPolish2016",
            "Textbibel1906"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Editions whose <c>\id</c> names the book in their own language's abbreviation (the Bíblia Bereia writes
    /// <c>Gn</c>, <c>Êx</c>, <c>Jo</c>) rather than by a USFM code; each file's name begins with the book's
    /// canonical ordinal, 01 for Genesis to 66 for Revelation, and that number says which book it is.
    /// </summary>
    private static readonly HashSet<string> BooksNumberedByFileName = new(["BibliaBereia"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Every text this reader knows, by the folder its files are fetched into.</summary>
    public static IReadOnlyDictionary<string, TextDefinition> Definitions => Known;

    /// <summary>
    /// Editions eBible numbered as the English Bibles are, with a psalm's title printed inside its
    /// first verse and no title marker: Luther's of 1912. That first verse opens with the title's own
    /// sentence, which names what the psalm is — <em>Ein Psalm Davids</em>, <em>vorzusingen</em>, <em>Eine
    /// Unterweisung</em>, <em>Ein gülden Kleinod</em> — and the file tags those words with the Hebrew
    /// title's own numbers; either says the verse holds a title.
    /// </summary>
    private static readonly HashSet<string> TitleInsideTheFirstVerse =
        new(["Luther1912"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The Strong numbers of the words a psalm's title names its kind by: mizmor, lamnatseach, maskil, miktam, shir, tefillah, shiggaion, tehillah.</summary>
    private static readonly HashSet<string> TitleNumbers =
        new(["H4210", "H5329", "H4905", "H4387", "H7892", "H8605", "H7692", "H8416"], StringComparer.Ordinal);

    /// <summary>Luther's words for the same.</summary>
    private static readonly HashSet<string> TitleWords =
        new(["Psalm", "Psalmlied", "vorzusingen", "Vorzusingen", "Unterweisung", "Lied", "Gebet", "Kleinod", "Unschuld"],
            StringComparer.Ordinal);

    /// <summary>
    /// How far into the verse the title names the psalm's kind. A title says it at once — <em>Ein
    /// Brautlied und Unterweisung</em> is the latest — and a psalm's own first line that sings a new
    /// song (96:1) or praise (33:1) says it later or not before its first full stop.
    /// </summary>
    private const int TitleNamesItsKindWithin = 5;

    private const string Psalms = "PSA";

    /// <summary>
    /// Whether a psalm's first verse opens with its title: one of its first words, before the first
    /// sentence ends, names a psalm's kind. Which psalms the Hebrew numbers a title apart is the
    /// frame's to say, and the verse is placed at the title's row only there.
    /// </summary>
    internal static bool OpensWithATitle(IReadOnlyList<UsfmWord> words)
    {
        foreach (var word in words.Take(TitleNamesItsKindWithin))
        {
            if (TitleWords.Contains(word.Surface) || (word.StrongNumber is { } number && TitleNumbers.Contains(number)))
            {
                return true;
            }

            if (word.Trailer.Contains('.', StringComparison.Ordinal))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Texts whose Strong tagging is somebody else's work, republished by eBible without their
    /// name on it. The words are loaded and the numbers are not.
    ///
    /// The Reina-Valera's tagging is Rubén Gómez's. It was established rather than suspected: eBible
    /// tags 3 John 1:12 as <c>Todos|G5259,G3956</c> and <c>misma|G5259,G0846</c>, and bibliaparalela
    /// publishes the identical numbers on the identical phrases under the line "Reina-Valera 1909
    /// con números de Strong. Cortesía de Rubén Gómez. Utilizado con permiso." The G5259 standing on
    /// both of those words is an error, and a shared error is a copy. His own terms, published in
    /// 2012, are that he gives the layer to software publishers and not to individuals and that the
    /// module must be locked so only he can change it; CrossWire carries it as "Copyrighted;
    /// Permission to distribute granted to CrossWire", encrypted.
    ///
    /// eBible's Public Domain line is over the package and the 1909 text under it really is public
    /// domain. It is not a grant over a layer eBible names nobody for, and the most restrictive
    /// statement attached to these bytes is Gómez's. The text loses nothing that matters: the one
    /// hand-made Spanish word alignment that exists is published separately under CC BY 4.0 and is
    /// keyed to this very file.
    ///
    /// <para>
    /// The owner decided on 2026-09-20 that the numbers may be read as an input to the mapping and
    /// never shown — the position the Synodal's numbering is already loaded under
    /// (<see cref="Links.SynodalStrongLinks"/>). This set is what keeps them off the word:
    /// nothing here stores a Spanish Strong number, so nothing serves one. The pass that reads them
    /// in memory to draw links is <see cref="Links.ReinaValeraStrongLinkLoader"/>, through <see cref="Numbers"/>.
    /// </para>
    ///
    /// <para>
    /// The Segond's is nobody's that eBible will name. It arrived with eBible's revision of 2026-08-08
    /// and is not word-level — Genesis 1:1 gives <c>et</c>, <c>la</c> and <c>terre</c> all H8064 —
    /// and the one Strong-numbered Segond that says whose its numbers are, CrossWire's, credits them
    /// to Concordances et Traductions de la Bible in 2026 and is distributed as "Copyrighted;
    /// Permission to distribute granted to CrossWire". The French reaches the originals through Clear
    /// Bible's hand-made alignment instead.
    /// </para>
    /// </summary>
    private static readonly HashSet<string> TaggingIsNotOursToTake =
        new(["ReinaValera1909", "Segond1910"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The 66 books in canonical order, by the code each file states in its <c>\id</c> line. Their
    /// order here is the order they are loaded in, so a book's place in this list is its ordinal
    /// and its position alike — which was checked for each of the three rather than assumed, since
    /// the file names carry eBible's own numbering and that is neither.
    /// </summary>
    private static readonly string[] Canon =
    [
        "GEN", "EXO", "LEV", "NUM", "DEU", "JOS", "JDG", "RUT", "1SA", "2SA", "1KI", "2KI", "1CH",
        "2CH", "EZR", "NEH", "EST", "JOB", "PSA", "PRO", "ECC", "SNG", "ISA", "JER", "LAM", "EZK",
        "DAN", "HOS", "JOL", "AMO", "OBA", "JON", "MIC", "NAM", "HAB", "ZEP", "HAG", "ZEC", "MAL",
        "MAT", "MRK", "LUK", "JHN", "ACT", "ROM", "1CO", "2CO", "GAL", "EPH", "PHP", "COL", "1TH",
        "2TH", "1TI", "2TI", "TIT", "PHM", "HEB", "JAS", "1PE", "2PE", "1JN", "2JN", "3JN", "JUD",
        "REV",
    ];

    /// <param name="folder">
    /// The folder the fetch script wrote, which is also the key of the definition: one text per
    /// folder, so a reader cannot be pointed at Luther and told to load the Spanish.
    /// </param>
    public static TextSource Read(string folder)
    {
        var name = new DirectoryInfo(folder).Name;
        if (!Known.TryGetValue(name, out var definition))
        {
            throw new ArgumentException(
                $"There is no text definition for the folder \"{name}\". A translation cannot be loaded " +
                "without one: its licence and provenance are part of the definition, not something filled " +
                "in afterwards.",
                nameof(folder));
        }

        var books = Books(folder, name);

        // Whose the numbers are is one question and whether they are word-level another; a layer
        // has to pass both.
        var tagged = !TaggingIsNotOursToTake.Contains(name) && StrongTagging.IsWordLevel(books.Values);
        var holds = Holds.GetValueOrDefault(name) ?? [.. Enumerable.Range(1, Canon.Length)];
        var drafts = new List<BookDraft>(holds.Length);

        foreach (var ordinal in holds)
        {
            var code = Canon[ordinal - 1];
            if (!books.TryGetValue(code, out var book))
            {
                throw new InvalidOperationException(
                    $"{definition.Slug} is missing {code}, and this edition holds {holds.Length} books: the fetch "
                    + "was partial, or the folder holds a different edition. Run scripts/fetch-ebible.ps1 rather "
                    + "than loading part of a text as though it were the whole of one.");
            }

            drafts.Add(new BookDraft(
                CanonicalOrdinal: ordinal,
                Position: drafts.Count + 1,
                Name: BookReferences.Name(ordinal),
                Slug: BookReferences.Slug(ordinal),
                Chapters: [.. book.Chapters.Select(chapter => Chapter(chapter, tagged,
                    code == Psalms && TitleInsideTheFirstVerse.Contains(name)))],
                NameNative: Corrected(book.Name),
                Abbreviation: BookReferences.Abbreviation(ordinal))
            {
                Notes = BookNoteDraft.From(book),
            });
        }

        return new TextSource(definition, drafts);
    }

    /// <summary>More <c>\w</c> elements than any book has, so a book's own count names its tags apart from every other book's.</summary>
    private const int TagsPerBook = 1_000_000;

    /// <summary>
    /// The Strong numbers an edition writes on its words, at the address <see cref="Read"/> stores each
    /// verse under, for a pass that lays them onto the loaded words for the length of one run and
    /// stores none — the only use made of a tagging that is not ours to take. A tag naming several
    /// numbers at once gives the word none, as on the load.
    /// </summary>
    public static Dictionary<(int Book, int Chapter, int Verse), List<EditionWord>> Numbers(string folder)
    {
        var name = new DirectoryInfo(folder).Name;
        if (!Known.ContainsKey(name))
        {
            throw new ArgumentException(
                $"There is no text definition for the folder \"{name}\", so there is no text its numbers could be laid on.",
                nameof(folder));
        }

        var books = Books(folder, name);
        var numbers = new Dictionary<(int, int, int), List<EditionWord>>(32_000);
        var untagged = 0;
        foreach (var ordinal in Holds.GetValueOrDefault(name) ?? [.. Enumerable.Range(1, Canon.Length)])
        {
            if (!books.TryGetValue(Canon[ordinal - 1], out var book))
            {
                continue;
            }

            foreach (var chapter in book.Chapters)
            {
                foreach (var verse in chapter.Verses)
                {
                    if (!numbers.TryGetValue((ordinal, chapter.Number, verse.Number), out var words))
                    {
                        numbers[(ordinal, chapter.Number, verse.Number)] = words = [];
                    }

                    words.AddRange(verse.Words.Select(word => new EditionWord(
                        word.Surface,
                        word.StrongNumber is { } number ? [number] : [],
                        word.TagUnit is { } unit ? ordinal * TagsPerBook + unit : -++untagged)));
                }
            }
        }

        return numbers;
    }

    /// <summary>The edition's books by the USFM code of each, read with the edition's own rules.</summary>
    private static Dictionary<string, UsfmBook> Books(string folder, string name) =>
        Directory.GetFiles(folder, "*.usfm")
            .Select(path => (Path: path, Book: Read(File.ReadAllText(path), name)))
            .ToDictionary(read => BooksNumberedByFileName.Contains(name) ? CodeOfFile(read.Path) : read.Book.Book,
                read => read.Book, StringComparer.Ordinal);

    private static UsfmBook Read(string content, string name)
    {
        if (CharacterReferences.Contains(name))
        {
            content = System.Net.WebUtility.HtmlDecode(content);
        }

        var book = UsfmReader.Read(content, HeadingsAreTheEditors.Contains(name));
        return NamedByTheirTitle.Contains(name) && book.Name.Length == 0 ? book with { Name = Title(content) } : book;
    }

    /// <summary>The lines of a book's title that are in the edition's own script, joined in the order printed.</summary>
    internal static string Title(string content) =>
        string.Join(' ', content.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("\\mt", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf(' ') is var space and > 0 ? space + 1 : line.Length)..].Trim())
            .Where(text => text.Length > 0 && !text.Any(char.IsAsciiLetter)));

    private static string CodeOfFile(string path)
    {
        var file = System.IO.Path.GetFileName(path);
        var digits = new string([.. file.TakeWhile(char.IsAsciiDigit)]);
        return int.TryParse(digits, out var ordinal) && ordinal is >= 1 and <= 66
            ? Canon[ordinal - 1]
            : throw new InvalidOperationException(
                $"\"{file}\" does not begin with the canonical number of a book (01 to 66), which is how this "
                + "edition names its books; its \\id is in its own language's abbreviations.");
    }

    internal static string? Corrected(string? name) =>
        name is null
            ? null
            : BookNameMisprints.Aggregate(name, (named, misprint) => named.Replace(misprint.Misprint, misprint.Correction, StringComparison.Ordinal));

    /// <param name="titled">A psalm whose first verse, where it opens with a title, holds one.</param>
    internal static ChapterDraft Chapter(UsfmChapter chapter, bool tagged, bool titled = false) => new(
        chapter.Number,
        [.. chapter.Verses.Select(verse => new VerseDraft(
            verse.Number,
            [.. verse.Words.Select(word => new WordDraft(
                word.Surface,
                word.Trailer,
                StrongNumber: tagged ? word.StrongNumber : null,
                SuppliedSpan: word.SuppliedSpan,
                Break: word.Break) { Superscription = word.Superscription })],
            verse.Label)
        {
            Notes = [.. verse.Notes.Select(note => new VerseNoteDraft(
                note.Kind == UsfmNoteKind.Footnote ? VerseNoteKind.Footnote : VerseNoteKind.CrossReference,
                note.Content,
                note.AnchorWordPosition))],
            Stated = [.. verse.Stated.Select(address => new StatedNumberDraft(address.Chapter, address.Number))],
            OpensBeforeItsStatedAddress = verse.OpensBeforeItsStatedAddress,
            MarksASuperscription = verse.MarksASuperscription
                                   || (titled && verse.Number == 1 && verse.Label.Length == 0 && OpensWithATitle(verse.Words)),
        })])
    {
        Notes = ChapterNoteDraft.From(chapter),
    };

    /// <param name="translation">
    /// eBible's identifier, which is what the download and both statements of the licence are keyed
    /// by. It is not the slug: the field spells these editions LUTH1912, ELB1905 and RV1909, and an
    /// identifier nobody else uses is one nobody types.
    /// </param>
    private static TextDefinition Definition(
        string slug,
        string translation,
        string name,
        string nameNative,
        string language,
        int publishedYear,
        string textualFamily) => new(
        Slug: slug,
        Name: name,
        NameNative: nameNative,
        Kind: TextKind.Translation,
        Language: language,
        Direction: TextDirection.LeftToRight,
        Versification: Versification.English,
        PublishedYear: publishedYear,
        SourceUrl: $"https://ebible.org/find/details.php?id={translation}",
        RightsHolder: null,
        Licence: "Public Domain",
        LicenceUrl: $"https://ebible.org/{translation}/copyright.htm",
        Redistribution: Redistribution.PublicDomain,
        TextualFamily: textualFamily);
}
