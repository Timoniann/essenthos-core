using Essenthos.Core.Loading.Links;
using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// A pair composed through its middle texts, as the corpus's runs of <c>compose</c> last ran it (<see cref="CompositionPipeline"/>).
/// </summary>
/// <param name="Vias">
/// The middle texts, one to three, in the order their routes are numbered. A middle text in the source's own language is reached
/// by the words both write as well as by the model (<see cref="KinHop"/>): Kulish through Ohienko.
/// </param>
/// <param name="Added">
/// The last middle text is added to a composition through the others, whose floors stand for what it does not find: what it finds
/// with only one other family of readings is written only where that composition writes the same (the Elberfelder's New
/// Testament through Luther, PRB-0863; <see cref="Admission.Keeping"/>).
/// </param>
/// <param name="RefuseUnmeasured">
/// Refuse what one family of readings found where nothing measured that combination, instead of writing it from the
/// threshold (<see cref="Admission.RefusingUnmeasured"/>, NOT-0228). Off for every pair until the owner has seen what it
/// removes per text (PRB-1607).
/// </param>
internal sealed record ComposedPair(
    string From,
    IReadOnlyList<string> Vias,
    string To,
    double? Minimum = null,
    double Precision = Admission.DefaultPrecision,
    bool Unmeasured = false,
    bool Daughter = false,
    int Agreeing = 1,
    bool RefuseUnmeasured = false,
    bool Added = false)
{
    public string Name => MappingProducts.Pair(From, To);
}

/// <summary>
/// The <c>composed</c> file of a pair from files alone: the aligner's answers stored for the pair and for each hop to a middle
/// text, the middle texts' finals into the target, and the pair's own final, verse links and words (<see cref="CompositionPipeline"/>).
/// A composition reads its own pair's final, which is made from the file it writes, so no line of the declared graph runs it: the
/// store build draws a declared pair again after its producers when the pair's other inputs moved or its merge lost composed rows
/// (<see cref="Redraws"/>), and <c>forge compose</c> draws any pair by hand; both train the hops they lack.
/// </summary>
internal sealed class ComposedSource : IPairSource
{
    private static readonly string[] English = ["KJV", "BSB"];

    /// <summary>The pairs composed, as the corpus's <c>compose</c> runs last drew them (the recipe of 2026-10-15).</summary>
    public static readonly IReadOnlyList<ComposedPair> Pairs =
    [
        new("UBIO", ["KJV"], "BHSA"),
        new("UBIO", ["KJV"], "TR1894", Unmeasured: true),
        new("UBIO", ["KJV"], "NESTLE1904"),
        new("LUTH1912", ["KJV"], "BHSA"),
        new("LUTH1912", English, "NESTLE1904"),
        new("ASV", English, "BHSA"),
        new("ASV", English, "NESTLE1904"),
        new("WEB", English, "BHSA"),
        new("WEB", English, "NESTLE1904"),
        new("GNV1599", English, "BHSA"),
        new("GNV1599", English, "NESTLE1904"),
        new("JPS1917", English, "BHSA"),
        new("RV1909", English, "BHSA"),
        new("RV1909", English, "NESTLE1904"),
        new("TYN1534", English, "NESTLE1904"),
        new("NPU2022", English, "NESTLE1904"),
        new("ELB1905", English, "BHSA"),
        new("ELB1905", ["KJV", "BSB", "LUTH1912"], "NESTLE1904", Added: true),

        // The Schlachter through the two German texts whose links a calibrated model reading states (TSK-2086, TSK-2088): its
        // own Strong numbers reach under half of BHSA. Read on blind gold (TSK-2102), what both German texts carry to the same
        // word reads 95-100% right, and what one of them alone carries without the direct alignment 67-83%, which is refused.
        new("SCH1951", ["ELB1905", "LUTH1912"], "BHSA"),
        new("SCH1951", ["ELB1905", "LUTH1912"], "NESTLE1904"),

        // The Douay-Rheims through the Vulgate it was translated from, whose links a calibrated model reading states (TSK-2087),
        // and the King James. Not a daughter: the Vulgate alone carried 89% right on blind gold, and with the King James and the
        // direct alignment agreeing 98-100% (TSK-2102). The route beat those through the Vulgate and the Berean and through the
        // two English texts on precision.
        new("DRA", ["VULGCLEM", "KJV"], "BHSA"),
        new("DRA", ["VULGCLEM", "KJV"], "NESTLE1904"),
        new("BBE", English, "BHSA"),
        new("BBE", English, "NESTLE1904"),
        new("NPU2022", English, "BHSA"),
        new("RUSV", ["KJV"], "NESTLE1904"),
        new("RUSV", ["KJV"], "TR1894"),

        // Kulish also through Ohienko, whose links to the originals a calibrated model reading and the hand review state (TSK-2072).
        new("UKR1871", ["KJV", "BSB", "UBIO"], "BHSA"),
        new("UKR1871", ["KJV", "BSB", "UBIO"], "NESTLE1904"),
        new("ALM1911", ["RV1909", "KJV"], "BHSA", Unmeasured: true),
        new("ALM1911", ["RV1909", "KJV"], "NESTLE1904", Agreeing: 3),
        new("LSG1910", English, "BHSA"),
        new("LSG1910", English, "NESTLE1904"),
        // The Synodal is not composed to BHSA: its calibrated model reading states the Hebrew (TSK-2069, 95.6% of BHSA), the
        // composition added 741 links beside it and its redraw read about 72% right (PRB-2040). Removed on the owner's word
        // 2026-11-27; the file is archived in E:\EssenthosArchive\mapping-RUSV-BHSA-composed-2026-11-27.
        new("GRCBRENT", ["KJV"], "BHSA", Unmeasured: true),
        new("GEEZ81", ["GRCBRENT"], "BHSA", Unmeasured: true, Daughter: true),

        // Ottley's Greek and Brenton's English reach the Hebrew through Swete's calibrated model reading and Brenton's Greek
        // together: only what both middle texts carry to the same Hebrew word stands, from the floor read by hand (TSK-2079:
        // 49 of 50 and 48 of 50 right; either middle text alone read 13 to 36 of 40 or 50). Swete is not composed: its model
        // reading states the Hebrew, and what a composition added on the words the reading leaves bare read 9 of 36 right; left
        // out, it is in no proxy cycle with the texts composed through it, so a new reading of Swete draws them again.
        new("OTTLEY", ["SWETE", "GRCBRENT"], "BHSA", Unmeasured: true, Daughter: true),
        new("BRENTON", ["SWETE", "GRCBRENT"], "BHSA", Unmeasured: true, Daughter: true),

        // The Church Slavonic reaches the originals through the text beside it in each testament: its New Testament through the
        // Synodal, translated like it from the Byzantine Greek with cognate words, and its Old Testament through Swete, since it
        // follows the Septuagint where the Synodal follows the Hebrew. Read by hand (TSK-2090): through the Synodal 77 of 80 right
        // from 0.25; through Swete 58 of 60 from 0.80, and under it the Septuagint's pluses reach the Hebrew word beside them.
        new("CSLELIZABETH", ["RUSV"], "NESTLE1904", Unmeasured: true, Daughter: true),
        new("CSLELIZABETH", ["SWETE"], "BHSA", Unmeasured: true, Daughter: true),
        new("YLT", English, "BHSA"),
        new("YLT", English, "NESTLE1904"),

        // The Slovak, Czech and Polish texts: nothing in their languages states the originals, so every answer is written from
        // the threshold and held to the hand floors of each pair (TSK-1997).
        new("NPK2023", English, "NESTLE1904", Unmeasured: true),
        new("CSP2009", English, "BHSA", Unmeasured: true),
        new("CSP2009", English, "NESTLE1904", Unmeasured: true),
        new("BKR1613", English, "BHSA", Unmeasured: true),
        new("BKR1613", English, "NESTLE1904", Unmeasured: true),
        new("UBG2018", English, "BHSA", Unmeasured: true),
        new("UBG2018", English, "NESTLE1904", Unmeasured: true),
        new("BG1881", English, "BHSA", Unmeasured: true),
        new("BG1881", English, "NESTLE1904", Unmeasured: true),

        // The open texts of TSK-2143: nothing in Portuguese, Czech, Swahili or Tagalog states the originals, so these too are written
        // from the threshold and held to the hand floors of each pair. The Bereia began as a draft from the Berean's English.
        new("BEREIA", English, "BHSA", Unmeasured: true),
        new("BEREIA", English, "NESTLE1904", Unmeasured: true),
        new("NBV2007", English, "BHSA", Unmeasured: true),
        new("NBV2007", English, "NESTLE1904", Unmeasured: true),
        new("SNC2012", English, "NESTLE1904", Unmeasured: true),
        new("NEN2015", English, "BHSA", Unmeasured: true),
        new("NEN2015", English, "NESTLE1904", Unmeasured: true),
        new("ASD2025", English, "BHSA", Unmeasured: true),
        new("ASD2025", English, "NESTLE1904", Unmeasured: true),

        // The texts of TSK-2137: the Elberfelder of bibelkommentare.de, the Textbibel and Biblica's Polish New Testament. Neither
        // German text carries Strong numbers or an alignment, so these too are written from the threshold and held to hand floors.
        new("ELBBK2019", English, "BHSA", Unmeasured: true),
        new("ELBBK2019", English, "NESTLE1904", Unmeasured: true),
        new("TKW1906", English, "BHSA", Unmeasured: true),
        new("TKW1906", English, "NESTLE1904", Unmeasured: true),
        new("SZ2016", English, "NESTLE1904", Unmeasured: true),

        // The Tamil Old Version of 1957 (TSK-2172): it carries no Strong numbers or alignment, and nothing in Tamil states the
        // Old Testament, so it too is written from the threshold and held to hand floors. Its New Testament also goes through
        // IRVTAM, a revision in the same tradition whose translators aligned it to the Greek, reached by the words both write
        // (KinHop, PRB-2174).
        new("TAMOV1957", English, "BHSA", Unmeasured: true),
        new("TAMOV1957", ["KJV", "BSB", "IRVTAM"], "NESTLE1904", Unmeasured: true),
    ];

    private readonly IReadOnlyList<ComposedPair> _pairs;

    public ComposedSource(IReadOnlyList<ComposedPair>? pairs = null) => _pairs = pairs ?? Pairs;

    public string Method => MappingMethods.Composed;

    public string Name => "composed";

    public bool States(string pair) => _pairs.Any(p => p.Name == pair);

    public bool Makes(string source) => source.StartsWith(CompositionPipeline.Machine + ",", StringComparison.Ordinal);

    public IEnumerable<string> Inputs(ProductStore store, string pair)
    {
        var composed = Declared(pair);
        var proxies = MappingLinks.Inputs(store, composed.From, composed.Vias, composed.To).ToList();
        var floors = store.Find(MappingProducts.Of(pair, HandFloors.Name));
        var rulings = store.Find(MappingProducts.Of(pair, MappingProducts.Rulings));
        var readers = proxies.Select(final => MappingProducts.Split(final.Split('/')[2]).From).Append(composed.From).Distinct().ToList();
        var hops = readers.SelectMany(reader => new[]
        {
            CompositionPipeline.Workspace(reader, composed.To), CompositionPipeline.Workspace(reader, composed.To, written: true),
        }.Concat(composed.Vias.Select(via => CompositionPipeline.Workspace(reader, via))));
        return
        [
            .. readers.Concat(composed.Vias).Append(composed.To).Distinct()
                .SelectMany(text => ProductText.Products(text).Append(VerseManifestRow.ProductOf(text))).Select(store.Find).OfType<string>(),
            .. proxies,
            .. readers.SelectMany(reader => VerseJoins.Inputs(store, reader, composed.To)),
            .. hops.Distinct().SelectMany(workspace => AlignerFiles.StoredAnswers(store, workspace)),
            .. composed.To == AlignerFiles.Analysed ? AlignerFiles.SyntaxInputs(store) : [],
            .. floors is null ? [] : new[] { floors },
            .. rulings is null ? [] : new[] { rulings },
            FunctionWords.Source,
        ];
    }

    public IEnumerable<MappingRow> Rows(ProductTexts texts, string pair, Action<string> log)
    {
        var composed = Declared(pair);
        var aligner = new AlignerFiles(texts, new AlignmentPipeline(null, new LineLogger<AlignmentPipeline>(log)));
        var composer = new CompositionPipeline(texts, aligner, new LineLogger<CompositionPipeline>(log));
        var (_, rows) = composer.Run(composed.From, composed.Vias, composed.To, composed.Minimum, composed.Precision, composed.Unmeasured,
            composed.Daughter, composed.Agreeing, composed.RefuseUnmeasured, composed.Added).GetAwaiter().GetResult();
        return rows;
    }

    private ComposedPair Declared(string pair) =>
        _pairs.FirstOrDefault(p => p.Name == pair) ?? throw new ArgumentException($"{pair} is not a pair any composition draws.", nameof(pair));
}
