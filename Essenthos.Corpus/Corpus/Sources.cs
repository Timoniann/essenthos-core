namespace Essenthos.Core.Corpus;

/// <summary>
/// The few identifiers and provenance strings that the loader writing a row and the surface reading
/// it have to agree on exactly.
///
/// A text's slug is how every other table addresses it, and a source string is what the dataset
/// declaration matches a row's credit against — by prefix, character for character. Declared in one
/// place because the failure when the two sides drift is silent: the rows are written, the
/// declaration finds none of them, and the page says a dataset contributed nothing.
///
/// This is the whole of what the corpus's vocabulary needs from the loaders. Everything else a
/// loader knows is the loader's own.
/// </summary>
internal static class Sources
{
    /// <summary>
    /// Brenton's Septuagint, which GLAUx's lexical table annotates. <c>GRCBRENT</c> is eBible's own
    /// identifier for this Greek text, and <c>BRENTON</c> alone would name his English translation,
    /// which e-Sword and theWord serve under it.
    /// </summary>
    public const string BrentonSeptuagintSlug = "GRCBRENT";

    /// <summary>Nestle 1904, whose words carry the Berean interlinear's English gloss.</summary>
    public const string NestleSlug = "NESTLE1904";

    /// <summary>Swete's Septuagint, Codex Vaticanus as it stands.</summary>
    public const string SweteSlug = "SWETE";

    /// <summary>The Old Greek of Susanna, Daniel and Bel, which Swete prints beside Theodotion's.</summary>
    public const string SweteOldGreekSlug = "SWETEOG";

    /// <summary>Ottley's Isaiah, Codex Alexandrinus as it stands.</summary>
    public const string OttleySlug = "OTTLEY";

    /// <summary>Codex Alexandrinus, both Testaments, as far as its own text exists typed.</summary>
    public const string AlexandrinusSlug = "ALEX";

    /// <summary>Codex Sinaiticus, its New Testament as INTF transcribed it.</summary>
    public const string SinaiticusSlug = "SIN";

    /// <summary>Codex Vaticanus, its New Testament as INTF transcribed it, as far as the codex survives.</summary>
    public const string VaticanusSlug = "VAT";

    /// <summary>The SBL Greek New Testament, as its publishers name it.</summary>
    public const string SblgntSlug = "SBLGNT";

    /// <summary>The Church Slavonic Elizabeth Bible, by the name of the CrossWire module it is read from.</summary>
    public const string ElizabethSlug = "CSLELIZABETH";

    /// <summary>
    /// The Ethiopic Bible in Ge'ez, all eighty-one books. CrossWire's <c>Geez</c> is sixteen of them,
    /// HaCohen's Octateuch and Psalter, and is another text.
    /// </summary>
    public const string GeezSlug = "GEEZ81";

    /// <summary>The Robinson-Pierpont Byzantine Textform, 2018, as its own repository spells it.</summary>
    public const string ByzantineSlug = "RP2018";

    /// <summary>Scrivener's Textus Receptus of 1894, as Bible Gateway spells it.</summary>
    public const string ScrivenerSlug = "TR1894";

    /// <summary>Stephanus's Textus Receptus of 1550, as Bible Gateway spells it.</summary>
    public const string StephanusSlug = "TR1550";

    /// <summary>Tischendorf's eighth edition, as CrossWire, STEP and bolls.life spell it.</summary>
    public const string TischendorfSlug = "TISCH";

    /// <summary>Westcott and Hort's 1881 text, by the siglum an apparatus writes for it.</summary>
    public const string WestcottHortSlug = "WH1881";

    /// <summary>The Kulish Bible, the first complete Ukrainian one.</summary>
    public const string KulishSlug = "UKR1871";

    /// <summary>R. H. Charles's 1 Enoch and Jubilees, translated from the Ethiopic, as printed in 1913.</summary>
    public const string CharlesSlug = "CHARLES1913";

    /// <summary>
    /// What every link drawn from the Synodal's Strong numbering begins with. It names whose
    /// numbering it is and where the copy came from, because the copy carries no credit of its own.
    /// </summary>
    public const string SynodalStrongCredit =
        "the Bob Jones University Strong numbering of the Synodal (1996), read from swmail/RST";

    /// <summary>
    /// What every link drawn from Wade Maxfield's Strong numbers on the American Standard Version begins with: his
    /// numbering, made for the Cross Word Project, read from the file his own repository ships.
    /// </summary>
    public const string MaxfieldAsvStrongCredit =
        "Wade Maxfield's Strong numbering of the American Standard Version (Cross Word Project), read from CWP-Desktop-QT's ASV.bbl";

    /// <summary>
    /// What every link drawn from the Chinese Union Version's Strong numbers begins with. It names
    /// whose numbers they are and the copy they were read from.
    /// </summary>
    public const string UnionStrongCredit =
        "the Faith Hope Love foundation's Strong numbering of the Chinese Union Version, read from CrossWire's ChiUn and ChiUns";

    /// <summary>
    /// What every link drawn from the Strong numbers on the Reina-Valera 1909 begins with. eBible's copy
    /// carries the numbers without his name, so the credit is where his name is said.
    /// </summary>
    public const string ReinaValeraStrongCredit =
        "Rubén Gómez's Strong numbering of the Reina-Valera 1909, read from eBible's spaRV1909";

    /// <summary>
    /// What every link drawn from the Strong numbers on Louis Segond 1910 begins with. The numbers are
    /// read from a module whose words are another copy of the Segond the corpus loads from eBible.
    /// </summary>
    public const string SegondStrongCredit =
        "the Strong numbering of Louis Segond 1910 by Concordances et Traductions de la Bible, read from CrossWire's FreSegond1910";

    /// <summary>
    /// What every link and claim from the Open Hebrew Bible's mapping of the Chinese Union Version
    /// to BHS begins with.
    /// </summary>
    public const string OpenHebrewCuvCredit =
        "the Open Hebrew Bible's mapping of the Chinese Union Version to BHS (Eliran Wong), 009-BHS-mapping-CUV";

    /// <summary>What every link drawn from the Strong numbers on Darby's French Bible begins with.</summary>
    public const string DarbyFrenchStrongCredit =
        "the Strong numbering of the Darby French Bible by Concordances et Traductions de la Bible, read from CrossWire's FreJND";

    /// <summary>What every link drawn from the Strong numbers on the Schlachter Bible of 1951 begins with.</summary>
    public const string SchlachterStrongCredit =
        "the Strong numbering of the Schlachter Bible 1951, read from CrossWire's GerSch";

    /// <summary>What every link drawn from the Strong numbers on the Revised Literal Translation begins with.</summary>
    public const string RevisedLiteralStrongCredit =
        "the King James Strong numbering of the Revised Literal Translation (Bible Foundation and KJV2003), read from CrossWire's RLT";

    /// <summary>
    /// What every link drawn from Robinson's apparatus carries: the places the Byzantine manuscripts
    /// divide, and where Nestle-Aland and the Editio Critica Maior read otherwise.
    /// </summary>
    public const string ByzantineApparatusCredit =
        "Robinson's apparatus to the Byzantine Textform 2018 (byztxt/byzantine-majority-text, source/CCAT)";

    /// <summary>
    /// What every link drawn from the Received Text positions on the Revised Literal Translation's
    /// New Testament carries.
    /// </summary>
    public const string RevisedLiteralPositionCredit =
        "the places of the Greek words in the KJV2003 project's Received Text, stated on the Revised Literal Translation's New Testament in CrossWire's RLT";

    /// <summary>
    /// What every link drawn from CATSS's parallel Hebrew and Greek begins with (CC BY-NC-SA 3.0: the links derived from it
    /// carry that licence, and this prefix is how an export tells them apart).
    /// </summary>
    public const string CatssCredit =
        "CATSS, the parallel aligned Hebrew and Greek texts (Tov and Kraft), Oxford Text Archive 1111";

    /// <summary>A Greek word CATSS states has no counterpart in the Masoretic text.</summary>
    public const string CatssPlusCredit = CatssCredit + ": a word of the Greek it states the Hebrew lacks";

    /// <summary>A Hebrew word CATSS states the Greek leaves out, where Brenton has nothing there either.</summary>
    public const string CatssMinusCredit = CatssCredit + ": a word of the Hebrew it states the Greek lacks";

    /// <summary>
    /// What every absence this project settles from evidence of its own begins with: the method file <c>settled</c>, whose
    /// rows only fill words no other link of the pair names.
    /// </summary>
    public const string SettledCredit = "Essenthos, settled as having no counterpart";

    /// <summary>A whole verse the other text does not have at its place in the frame, not one word of it linked.</summary>
    public const string SettledVerseAbsentCredit = SettledCredit + ": a verse the other text does not have";

    /// <summary>The object marker אֵת without a suffix, which a Greek translation does not render (linking conventions L39).</summary>
    public const string SettledObjectMarkerCredit = SettledCredit + ": the object marker without a suffix, by the linking conventions";

    /// <summary>A verse of an addition the other text has nowhere, listed by hand with the reason (mapping/settled-additions).</summary>
    public const string SettledAdditionCredit = SettledCredit + ": an addition the other text has nowhere, listed by hand";

    /// <summary>A Greek article before a Hebrew noun that is not definite (linking conventions L37), read from its noun's link.</summary>
    public const string SettledIndefiniteArticleCredit = SettledCredit + ": the article before an indefinite noun, by the linking conventions";

    /// <summary>
    /// What every link begins with that attaches a function word to the word the linking conventions give it, read from its head
    /// word's link: the method file <c>attached</c>, whose rows stand only beside the link they were read from.
    /// </summary>
    public const string AttachedCredit = "Essenthos, attached by the linking conventions to its head word's link";

    /// <summary>A Greek article on the Hebrew article, on לְ before an infinitive, or with a Hebrew noun definite by itself (L37).</summary>
    public const string AttachedArticleCredit = AttachedCredit + ": the article";

    /// <summary>A Greek personal pronoun on the Hebrew word whose suffix it renders (L11, L13).</summary>
    public const string AttachedPronounCredit = AttachedCredit + ": a pronoun on its suffix";

    /// <summary>A Greek preposition on the Hebrew prefix or preposition of its kind (L19, L37).</summary>
    public const string AttachedPrepositionCredit = AttachedCredit + ": a preposition on its prefix";

    /// <summary>
    /// What every row begins with that a Septuagint takes from another's link to the same Hebrew through the words both print:
    /// the method file <c>inherited</c>, whose rows only fill words no other link of the pair names.
    /// </summary>
    public const string InheritedCredit = "Essenthos, inherited from another edition of the same Greek through the words both print";

    /// <summary>A correspondence of the other edition carried to the words identical or linked to its own.</summary>
    public const string InheritedLinkCredit = InheritedCredit + ": its link";

    /// <summary>A word the other edition's pair says has no counterpart, carried to the word identical to it.</summary>
    public const string InheritedAbsenceCredit = InheritedCredit + ": a word it has with no counterpart";

    /// <summary>A word of the other text the edition's pair says it leaves out, where this edition has no word the other lacks there.</summary>
    public const string InheritedOmissionCredit = InheritedCredit + ": a word it leaves out";

    /// <summary>What every row drawn from CrossWire's King James begins with, so that one dataset claims them all.</summary>
    public const string KingJamesCredit = "CrossWire's KJV v3.1";

    /// <summary>The King James New Testament's links to the Received Text the module states, by the places of the Greek words.</summary>
    public const string KingJamesPositionCredit =
        KingJamesCredit + ": the places of the Greek words in the KJV2003 project's Received Text it states on each King James word";

    /// <summary>The Greek words the module states the King James leaves untranslated (an element that prints no word).</summary>
    public const string KingJamesUnrenderedCredit =
        KingJamesCredit + ": the Greek words it states the King James leaves untranslated";

    /// <summary>The italics the module prints, the translators' own mark that they supplied a word.</summary>
    public const string KingJamesSuppliedCredit =
        KingJamesCredit + ": the italics (transChange added), the King James translators' own mark that they supplied the word";

    /// <summary>The numbers of an element naming a Greek phrase beyond the one its words carry.</summary>
    public const string KingJamesPhraseCredit =
        KingJamesCredit + ": the whole list of Strong numbers an element naming a Greek phrase states";

    /// <summary>A stated link to Scrivener carried to another Greek edition over the pairing of the two editions' numbers.</summary>
    public static string KingJamesCarriedCredit(string witness) =>
        $"{KingJamesCredit}: the Greek words it places in the Received Text, carried from Scrivener 1894 to {witness} over the Strong numbers both editions carry";

    /// <summary>
    /// How a translated lexicon row begins. The English of the lexicon is public domain and the
    /// rendering into a reader's language is this project's, so the row names the model, the prompt
    /// version and the day, and the English stays beside it.
    /// </summary>
    public const string StrongTranslationPrefix = "a translation of the Strong lexicon by";

    /// <summary>
    /// How the rule's claim on a link an EVIDENTIA run proposed and a reviewer accepted begins. The
    /// row goes on to name the run, the rules' version and the kind of decision.
    /// </summary>
    public const string EvidentiaRunPrefix = "EVIDENTIA run";

    /// <summary>
    /// How a descriptor read off the text begins. The row names the model and the day it was asked,
    /// so the pass is identifiable and removable.
    /// </summary>
    public const string DescriptorReadingPrefix = "read from Scripture by";

    /// <summary>
    /// How a model's reading of a verse begins, for the names no number settles. The row goes on to
    /// name the model, the prompt version and the date of the run.
    /// </summary>
    public const string VerseReadingPrefix = "a reading of the verse by";

    /// <summary>
    /// What every gloss taken from STEPBible's brief Greek lexicon carries, and what its dataset
    /// declaration claims them by: whose lexicon, which commit of it, and on what terms.
    /// </summary>
    public const string BriefGreekLexicon =
        BriefGreekLexiconPrefix + ", the Translators Brief lexicon of Extended Strongs for Greek, by Tyndale House, "
        + "Cambridge, CC BY 4.0, read from STEPBible/STEPBible-Data at ae39711";

    public const string BriefGreekLexiconPrefix = "STEPBible TBESG";

    /// <summary>What every claim drawn from STEPBible's TAHOT begins with.</summary>
    public const string TahotPrefix = "TAHOT by STEP Bible";

    /// <summary>
    /// What every row of the Ge'ez lexicon carries: whose lexicon, whose digitisation, which commit
    /// of it, and on what terms.
    /// </summary>
    public const string DillmannLexicon =
        DillmannLexiconPrefix + " (August Dillmann, Leipzig 1865), digitised by Beta maṣāḥǝft and the TraCES "
        + "project, Hiob-Ludolf-Zentrum für Äthiopistik, Universität Hamburg, CC BY-NC-SA 4.0, read from "
        + "BetaMasaheft/DillmannData at 44f2da8";

    public const string DillmannLexiconPrefix = "Lexicon Linguae Aethiopicae";

    /// <summary>What every row of Dillmann's senses rendered by a model begins with; the run and model follow.</summary>
    public const string DillmannRenderingPrefix = "Dillmann's Latin rendered by a language model for Essenthos";

    /// <summary>What every row of the Ge'ez words read in context by a model begins with; the run and model follow.</summary>
    public const string GeezGlossPrefix = "Ge'ez words read in context by a language model for Essenthos";

    /// <summary>What every row of the form dictionaries begins with; the model, run, day and the morphology it was keyed by follow.</summary>
    public const string FormMeaningPrefix = "Word forms of the originals rendered by a language model for Essenthos";

    /// <summary>The King James, the Russian Synodal and the Ohienko Ukrainian, as bible4u spells them.</summary>
    public const string KingJamesSlug = "KJV";

    public const string SynodalSlug = "RUSV";

    public const string OhienkoSlug = "UBIO";

    /// <summary>
    /// The commandments, and what their dataset declaration claims them by: whose count, whose
    /// English, and where both were read.
    /// </summary>
    public const string Maimonides =
        MaimonidesPrefix + ", in Moses Hyamson's English of the Mishneh Torah's list (1937-1949), read from Sefaria";

    public const string MaimonidesPrefix = "Maimonides' Sefer HaMitzvot";

    /// <summary>The topics, and what their dataset declaration claims them by.</summary>
    public const string Naves =
        NavesPrefix + ", as Brady Stephenson transcribed it in BibleData, CC BY 4.0";

    public const string NavesPrefix = "Nave's Topical Bible (1896)";
}