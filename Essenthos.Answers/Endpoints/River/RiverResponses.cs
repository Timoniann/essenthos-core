namespace Essenthos.Core.Endpoints.River;

/// <summary>
/// The River of eras' own layer, in one language, laid over the timeline's events and periods (<c>/v1/timeline</c>), which
/// the page holds already. Every year here is a year from the creation in each reckoning's own count, as the timeline's are,
/// with Eusebius beside them as a partial sixth reckoning; signed historical years are named so.
/// </summary>
internal sealed record RiverResponse(
    RiverReckoningResponse Eusebius,
    string Scholars,
    IList<RiverTypeResponse> Types,
    IList<RiverEraResponse> Eras,
    IList<RiverEventResponse> Events,
    IList<RiverPointResponse> Landmarks,
    IList<RiverPointResponse> Nt,
    IList<RiverSpanResponse> Periods,
    IList<RiverSpanResponse> Dominions,
    IList<RiverLifeResponse> Lives,
    IList<RiverSpanResponse> Judges,
    IList<string> FigureLandmarks);

/// <summary>A reckoning the corpus does not hold, dated here for the eras and the landmarks only.</summary>
internal sealed record RiverReckoningResponse(string Slug, string Name, string Note, string Basis, int LastAnnoMundiBeforeTheCommonEra);

internal sealed record RiverTypeResponse(string Id, string Name, int Base);

/// <summary>
/// Where a value comes from: the verses that state it as [book, chapter, verse] or a range [book, chapter, verse, chapter,
/// verse] (verse 0 is the whole chapter), the work in the reader's language, and the site's event it was read from.
/// </summary>
internal sealed record RiverSourceResponse(IList<int[]>? Verses, string? Work, string? Event);

/// <summary>How a boundary was found in one reckoning: the event, the period's edge, a year, or years counted from another.</summary>
internal sealed record RiverAnchorResponse(string Kind, string? Slug, string? Edge, int? Plus, string? Why, bool Fallback);

internal sealed record RiverEraResponse(
    string Id,
    string Name,
    IList<string> Alt,
    string? Note,
    string[] Why,
    bool Fixed,
    IDictionary<string, int[]> Years,
    IDictionary<string, int[]> Late,
    IDictionary<string, RiverAnchorResponse[]> How,
    IDictionary<string, string> Undated)
{
    public RiverVariantResponse? Variant { get; init; }

    public IList<RiverInnerResponse>? Inner { get; init; }

    public IList<RiverEraMarkResponse>? Marks { get; init; }

    public RiverSplitResponse? Split { get; init; }

    /// <summary>The books whose chapters stand in this era where no year places them, by canonical ordinal.</summary>
    public IList<int>? Books { get; init; }
}

internal sealed record RiverVariantResponse(int Years, string Why);

/// <summary>A stretch inside an era, in signed historical years.</summary>
internal sealed record RiverInnerResponse(string Name, int From, int To, int? ToLate, string Why);

internal sealed record RiverEraMarkResponse(string Name, IDictionary<string, int> Years);

/// <summary>Where the era may be cut in two (a signed historical year) and what each half is called.</summary>
internal sealed record RiverSplitResponse(int At, string First, string Second);

/// <summary>
/// One of the timeline's scripture events as the river draws it: its type, its weight (what each zoom shows) and the
/// parts the weight is made of, the verse it is recorded at, and a short label where the river gives one.
/// </summary>
internal sealed record RiverEventResponse(
    string Slug, string Type, double Weight, IDictionary<string, double> Parts, int[]? Verse, int Quoted, string? Label);

/// <summary>A landmark or a New Testament date: its year in each reckoning, each with its source.</summary>
internal sealed record RiverPointResponse(
    string Slug,
    string Name,
    string? Short,
    string Type,
    int Weight,
    IDictionary<string, int> Years,
    IDictionary<string, RiverSourceResponse> Sources,
    IList<int[]> Text)
{
    /// <summary>The site's event it stands for, whose page it opens.</summary>
    public string? Event { get; init; }

    /// <summary>The historians' year, signed, where it is dated outside the Bible.</summary>
    public int? Historical { get; init; }

    /// <summary>For a New Testament date, whose year each reckoning shows: ussher, eusebius or mainstream.</summary>
    public IDictionary<string, string>? By { get; init; }

    /// <summary>For a New Testament date, the years modern scholars allow, signed.</summary>
    public int[]? Range { get; init; }

    /// <summary>For a New Testament date, each school's year, signed, with its source.</summary>
    public IDictionary<string, RiverColumnResponse>? Columns { get; init; }

    /// <summary>For a New Testament date, the chapters that narrate it, as [book, chapter].</summary>
    public IList<int[]>? Tells { get; init; }
}

internal sealed record RiverColumnResponse(int Year, RiverSourceResponse? Source, int[]? Range);

/// <summary>A period the text measures, a foreign dominion or a judgeship: its span in each reckoning, each end with its source.</summary>
internal sealed record RiverSpanResponse(
    string Slug,
    string Name,
    string? Short,
    string? Kind,
    IDictionary<string, int[]> Years,
    IDictionary<string, RiverSourceResponse?[]> Sources,
    IList<int[]> Text)
{
    public string? Power { get; init; }

    public bool Variant { get; init; }

    public bool Nt { get; init; }

    /// <summary>The historians' years, signed; the end is missing where the dominion runs on past the river.</summary>
    public int?[]? Historical { get; init; }

    public string? Entity { get; init; }

    public IDictionary<string, string>? By { get; init; }

    /// <summary>For a New Testament span, the chapters that narrate it, as [book, chapter].</summary>
    public IList<int[]>? Tells { get; init; }
}

/// <summary>
/// A life the corpus does not date, or dates without its source: the life in each reckoning, one end where only one is
/// known, the phases, the ministries, and where each year comes from.
/// </summary>
internal sealed record RiverLifeResponse(
    string Entity,
    string? Name,
    IDictionary<string, int[]> Life,
    IDictionary<string, int?[]> LifePart,
    IDictionary<string, RiverSourceResponse?[]> LifeSources,
    IDictionary<string, bool> Uncertain,
    IList<RiverActResponse> Acts)
{
    public RiverAgeResponse? Age { get; init; }

    public IDictionary<string, IList<RiverPhaseResponse>>? Phases { get; init; }

    public IDictionary<string, string>? By { get; init; }
}

internal sealed record RiverAgeResponse(int Value, RiverSourceResponse? Source);

internal sealed record RiverPhaseResponse(string Name, int From, int To, RiverSourceResponse? Source);

internal sealed record RiverActResponse(string Kind, IDictionary<string, int[]> Years, IDictionary<string, RiverSourceResponse?[]> Sources);
