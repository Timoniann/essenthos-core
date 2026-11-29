using System.Text.Json;

namespace Essenthos.Core.Endpoints.River;

/// <summary>
/// The River of eras' own layer, as <c>River.json</c> declares it: the eras and the anchors their boundaries stand on, the
/// landmarks, the periods the text measures, the foreign dominions, the New Testament's dates and the lives the corpus does
/// not date. Every year is a signed historical year (-586 is 586 BC, no year zero) with its source; a value read from one of
/// the site's events names it, and that event's live year wins.
/// </summary>
internal sealed record RiverFile(
    RiverEusebius Eusebius,
    Dictionary<string, string> Scholars,
    List<RiverWork> Works,
    List<RiverWork> Sentences,
    List<RiverWork> Notes,
    List<RiverType> Types,
    Dictionary<string, string> ByKind,
    Dictionary<string, string> BySlug,
    List<string> LifeMarkers,
    List<string> KeepBoundaries,
    List<string> EventLandmarks,
    Dictionary<string, Dictionary<string, string>> EventLabels,
    List<string> DropEvents,
    List<string> FigureLandmarks,
    List<FileEra> Eras,
    List<FileMark> Landmarks,
    List<FileNt> Nt,
    List<FileSpan> NtSpans,
    List<FileNtFigure> NtFigures,
    List<FileSpan> Periods,
    List<FileSpan> Dominions,
    List<FileLife> Lives,
    List<FileJudge> Judges)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<RiverFile> Embedded = new(() =>
    {
        using var stream = typeof(RiverFile).Assembly.GetManifestResourceStream("River.json")
                           ?? throw new InvalidOperationException("River.json is not embedded in Essenthos.Answers.");
        return JsonSerializer.Deserialize<RiverFile>(stream, Options)
               ?? throw new InvalidOperationException("River.json is empty.");
    });

    /// <summary>The file as the assembly carries it, read once.</summary>
    public static RiverFile Read() => Embedded.Value;
}

internal sealed record RiverEusebius(
    string Slug, int Last, Dictionary<string, string> Name, Dictionary<string, string> Note, Dictionary<string, string> Basis);

/// <summary>A work a source note names, by the English its note opens with; or, among the notes, a whole note.</summary>
internal sealed record RiverWork(string En, Dictionary<string, string> Name);

internal sealed record RiverType(string Id, Dictionary<string, string> Name, int Base);

/// <summary>Where a value comes from: the verses that state it, the work, and the site's event it was read from.</summary>
internal sealed record FileSource(List<int[]>? R, string? W, string? E);

/// <summary>A year with its source; <c>U</c> marks it uncertain, <c>Range</c> the years scholars allow.</summary>
internal sealed record FileValue(int Y, FileSource? S, int? U, int[]? Range);

internal sealed record FileSpanValue(FileValue From, FileValue? To);

internal sealed record FileHistorical(FileValue From, FileValue? To);

internal sealed record FileAnchor(
    string? Event, string? Period, string? Edge, int? Year, FileAnchor? Of, int? Plus, Dictionary<string, string>? Why);

internal sealed record FileBoundary(Dictionary<string, string> Why, List<FileAnchor>? Try, List<FileAnchor>? Range, int? Eusebius);

internal sealed record FileVariant(int Years, Dictionary<string, string> Why);

internal sealed record FileInner(Dictionary<string, string> Name, int From, int To, int? ToLate, Dictionary<string, string> Why);

internal sealed record FileEraMark(FileAnchor At, Dictionary<string, string> Name);

internal sealed record FileSplit(int At, Dictionary<string, string> First, Dictionary<string, string> Second);

internal sealed record FileEra(
    string Id,
    Dictionary<string, string> Name,
    List<Dictionary<string, string>>? Alt,
    Dictionary<string, string>? Note,
    FileBoundary Start,
    FileBoundary End,
    bool Fixed,
    FileVariant? Variant,
    List<FileInner>? Inner,
    List<FileEraMark>? Marks,
    FileSplit? Split,
    List<int>? Books);

internal sealed record FileMark(
    string Id,
    Dictionary<string, string> Name,
    Dictionary<string, string> Short,
    int Weight,
    string Type,
    Dictionary<string, FileValue> Years,
    string? Event,
    List<int[]>? Text,
    int? Hist);

/// <summary>A New Testament date; <c>Tells</c> are the chapters, [book, chapter], that narrate it.</summary>
internal sealed record FileNt(
    string Id,
    Dictionary<string, string> Name,
    string Type,
    int Weight,
    Dictionary<string, FileValue> Years,
    string? Event,
    List<int[]>? Text,
    List<int[]>? Tells);

internal sealed record FileSpan(
    string Id,
    Dictionary<string, string> Name,
    Dictionary<string, string>? Short,
    string? Kind,
    string? Power,
    bool Variant,
    bool Nt,
    Dictionary<string, FileSpanValue>? Years,
    Dictionary<string, FileSpanValue>? Columns,
    FileHistorical? Hist,
    List<int[]>? Text,
    List<int[]>? Tells);

internal sealed record FileAge(int Value, FileSource? S);

internal sealed record FilePhase(Dictionary<string, string> Name, int From, int To, FileSource? S);

internal sealed record FileLife(
    string Entity,
    Dictionary<string, FileValue> Birth,
    Dictionary<string, FileValue> Death,
    FileAge? Age,
    Dictionary<string, List<FilePhase>>? Phases);

internal sealed record FileNtEdges(Dictionary<string, FileValue> From, Dictionary<string, FileValue> To);

internal sealed record FileNtAct(string Kind, Dictionary<string, FileValue> From, Dictionary<string, FileValue> To);

internal sealed record FileNtFigure(string Entity, Dictionary<string, string> Name, FileNtEdges? Life, List<FileNtAct> Acts);

/// <summary>
/// One of the people's leaders between Joshua and the kings: a judgeship, or a <c>rule</c> the text never calls judging
/// (Abimelech, made king in Shechem). The name is the person's own unless the period names more than one.
/// </summary>
internal sealed record FileJudge(
    string Period,
    string Entity,
    string? Kind,
    Dictionary<string, string>? Name,
    Dictionary<string, FileSpanValue> Years,
    List<int[]>? Text);
