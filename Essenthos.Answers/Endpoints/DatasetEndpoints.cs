using Essenthos.Core.Corpus;
﻿using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// Where everything that is not a text came from, and under what licence.
///
/// The texts have published their provenance since the beginning; the encyclopedia and the
/// chronology have not, and the sources page has been telling readers so — *treat their contents
/// as unattributed*. That was honest and it is no longer necessary: every person, event and period
/// carries the string of its source, and three datasets now sit side by side under three different
/// licences.
///
/// **The licences differ, and that is the whole reason this exists.** CC BY 4.0 for the chronology,
/// CC0 for the world layer, CC BY-NC 4.0 and CC BY-SA 4.0 for the two sources that say which word
/// renders which. A page that printed one licence over all of them would be asserting what none of
/// them says.
///
/// And a licence name is only half of it: what a reader needs before they publish anything is what
/// each source asks of them in return, which <c>Obliges</c> carries in words. Share-alike is not a
/// condition anybody should discover after the fact.
/// </summary>
public static class DatasetEndpoints
{
    public static void MapDatasets(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/datasets", async (DatasetCountsCache counts, SiteSettingsFile settings, CancellationToken cancellationToken) =>
        {
            var tally = await counts.Get(cancellationToken);
            var answers = tally.Counted.Select(counted =>
            {
                var dataset = counted.Dataset;
                var licence = DatasetCredits.Licence(dataset, settings);
                return new DatasetResponse(
                    dataset.Id,
                    dataset.Name,
                    dataset.Author,
                    licence.Item1,
                    licence.Item2,
                    dataset.Url,
                    dataset.Covers,
                    dataset.Citation,
                    dataset.Obliges,
                    counted.Counts,
                    dataset.Contains is null
                        ? []
                        : [.. dataset.Contains.Select(work => new WorkResponse(
                            work.Name, work.Author, work.Licence, work.LicenceUrl, work.Covers))])
                {
                    Terms = ReuseTerms.Of(licence.Item1),
                    RightsHolderUrl = dataset.HolderUrl,
                    Changes = dataset.Changes ?? [],
                };
            }).ToList();

            return Results.Ok(new DatasetListResponse(answers, [.. tally.Undeclared]));
        }).KeptUntilRelease();

        // The datasets that measured some of the map's points, for the credit line under every map: a few entries
        // where the whole list is every dataset's counts and every undeclared source.
        routes.MapGet("/datasets/points", async (DatasetCountsCache counts, SiteSettingsFile settings, CancellationToken cancellationToken) =>
            Results.Ok(Measuring((await counts.Get(cancellationToken)).Counted, settings))).KeptUntilRelease();
    }

    /// <summary>The datasets among <paramref name="counted"/> that measured points on the map, in the order they are declared.</summary>
    internal static IList<MeasuringDatasetResponse> Measuring(
        IEnumerable<(Datasets.Dataset Dataset, DatasetCounts Counts)> counted, SiteSettingsFile settings) =>
    [
        .. counted.Where(one => one.Counts.Points > 0).Select(one =>
        {
            var (licence, url) = DatasetCredits.Licence(one.Dataset, settings);
            return new MeasuringDatasetResponse(
                one.Dataset.Id, one.Dataset.Name, one.Dataset.Author, licence, url, one.Dataset.Url,
                one.Dataset.Citation, one.Dataset.Obliges, one.Counts.Points);
        }),
    ];

    /// <summary>
    /// Every declared dataset with the rows it accounts for, leaving out those with none, and the rows
    /// no declaration claims. A dozen counts over the corpus, which is why it is kept rather than
    /// asked for each page that credits a source.
    /// </summary>
    internal static async Task<DatasetTally> Count(AppDbContext db, CancellationToken cancellationToken)
    {
        // A record is ours; a dataset is credited with the records it gives an id of its own.
        var identified = await db.RecordExternalIds
            .Where(x => x.Relation == RecordExternalRelations.SameAs)
            .GroupBy(x => x.Dataset)
            .Select(group => new { Dataset = group.Key, Rows = group.Select(x => x.EntityId).Distinct().Count() })
            .ToDictionaryAsync(row => row.Dataset, row => row.Rows, StringComparer.Ordinal, cancellationToken);
        var events = await Counted(db.Events.Select(e => e.Source), cancellationToken);
        var periods = (await Counted(db.Periods.Select(p => p.Source), cancellationToken))
            .Concat(await Counted(db.PeriodDefinitions.Select(p => p.Source), cancellationToken))
            .ToList();

        // Only the links somebody stated. The aligner's millions are this project's own
        // inference and belong to no third party, and sweeping them would cost a second a call
        // to count nothing.
        var links = (await db.Links
                .Where(link => link.Method != LinkMethod.Aligner)
                .GroupBy(link => link.ProvenanceId)
                .Select(group => new { Id = group.Key, Rows = group.Count() })
                .Join(db.Provenances, row => row.Id, p => p.Id, (row, p) => new { p.Source, row.Rows })
                .ToListAsync(cancellationToken))
            .GroupBy(row => row.Source)
            .Select(group => (Source: group.Key, Rows: group.Sum(row => row.Rows)))
            .ToList();

        var parsings = await Counted(db.WordParsings.Select(parsing => parsing.Source), cancellationToken);
        var commandments = await Counted(db.Commandments.Select(c => c.Source), cancellationToken);
        var topics = await Counted(db.Topics.Select(t => t.Source), cancellationToken);
        var crossReferences = await Counted(db.CrossReferences.Select(r => r.Source), cancellationToken);
        var comments = await Counted(db.CommentaryEntries.Select(c => c.Source), cancellationToken);
        var geezGlosses = await Counted(db.GeezWordGlosses.Select(g => g.Source), cancellationToken);
        var articles = await Counted(db.LexiconArticles.Select(a => a.Source), cancellationToken);
        var forms = await Counted(db.FormMeanings.Select(f => f.Source), cancellationToken);
        var texts = await db.Texts.CountAsync(cancellationToken);
        var points = await db.PlaceCandidates
            .Where(c => c.CoordinatesDataset != null && c.Longitude != null)
            .GroupBy(c => c.CoordinatesDataset!)
            .Select(group => new { Dataset = group.Key, Rows = group.Count() })
            .ToDictionaryAsync(row => row.Dataset, row => row.Rows, StringComparer.Ordinal, cancellationToken);

        var counted = new List<(Datasets.Dataset Dataset, DatasetCounts Counts)>();
        foreach (var dataset in Datasets.All)
        {
            if (dataset.Unlisted)
            {
                continue;
            }

            // A dataset that annotates a text rather than contributing rows is counted by the
            // words it annotates. Only GLAUx does this today, and its licence is share-alike,
            // so a dataset that fell out of this list for having no rows would be the one whose
            // attribution matters most.
            var lemmas = dataset.Lemmas is null
                ? 0
                : await db.Words.CountAsync(
                    word => word.Text!.Slug == dataset.Lemmas && word.Lemma != null,
                    cancellationToken);

            // The same shape as the lemmas above: a gloss on a word carries no source of its
            // own, so the text it sits on is what makes the credit countable.
            var wordGlosses = (dataset.WordGlosses is null
                ? 0
                : await db.Words.CountAsync(
                    word => word.Text!.Slug == dataset.WordGlosses && word.Gloss != null,
                    cancellationToken)) + Of(geezGlosses, dataset);

            var lexicon = dataset.Lexicon
                ? await db.StrongEntries.CountAsync(cancellationToken)
                : dataset.Glossary
                    ? await db.LexiconGlosses
                          .Where(gloss => gloss.Source.StartsWith(dataset.Prefix))
                          .Select(gloss => gloss.Entry)
                          .Distinct()
                          .CountAsync(cancellationToken)
                      + await db.GeezLexiconEntries
                          .CountAsync(entry => entry.Source.StartsWith(dataset.Prefix), cancellationToken)
                      + await db.GeezLexiconRenderings
                          .Where(rendering => rendering.Source.StartsWith(dataset.Prefix))
                          .Select(rendering => rendering.Entry)
                          .Distinct()
                          .CountAsync(cancellationToken)
                      + Of(articles, dataset)
                      + Of(forms, dataset)
                    : 0;

            var counts = new DatasetCounts(
                identified.GetValueOrDefault(dataset.Id),
                Of(events, dataset),
                Of(periods, dataset),
                lemmas,
                wordGlosses,
                lexicon,
                dataset.Links ? Of(links, dataset) : 0,
                dataset.Parsings ? Of(parsings, dataset) : 0,
                Of(commandments, dataset),
                Of(topics, dataset),
                Of(crossReferences, dataset))
            {
                Claims = dataset.LinkClaims ? await Claims(db, dataset, cancellationToken) : 0,
                Texts = dataset.Frame ? texts : 0,
                Comments = Of(comments, dataset),
                Points = points.GetValueOrDefault(dataset.Id),
            };

            if (counts is
                {
                    Entities: 0, Events: 0, Periods: 0, Lemmas: 0, Glosses: 0, Lexicon: 0, Links: 0, Parsings: 0,
                    Commandments: 0, Topics: 0, CrossReferences: 0, Claims: 0, Texts: 0, Points: 0, Comments: 0,
                })
            {
                continue;
            }

            counted.Add((dataset, counts));
        }

        // Rows whose source no declaration claims. Reported rather than dropped: a dataset
        // loaded without being declared here is exactly the thing this endpoint exists to
        // catch, and a silent zero would let it be published unattributed.
        var undeclared = Undeclared(events).Concat(Undeclared(periods))
            .Concat(Undeclared(links))
            .Concat(Undeclared(parsings))
            .Concat(Undeclared(commandments))
            .Concat(Undeclared(topics))
            .Concat(Undeclared(crossReferences))
            .Concat(Undeclared(comments))
            .Concat(Undeclared(geezGlosses))
            .Concat(Undeclared(articles))
            .Concat(Undeclared(forms))
            .GroupBy(row => row.Source, StringComparer.Ordinal)
            .Select(group => new UndeclaredResponse(group.Key, group.Sum(row => row.Rows)))
            .OrderByDescending(row => row.Rows)
            .ToList();

        return new DatasetTally(counted, undeclared);
    }

    private static async Task<List<(string Source, int Rows)>> Counted(
        IQueryable<string> sources,
        CancellationToken cancellationToken)
    {
        var rows = await sources
            .GroupBy(source => source)
            .Select(group => new { Source = group.Key, Rows = group.Count() })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => (row.Source, row.Rows))];
    }

    /// <summary>
    /// The claims this dataset makes on links somebody else drew: each source keeps how many claims cite it,
    /// counted where the claims are written, because a served release does not carry the claims themselves.
    /// </summary>
    private static async Task<int> Claims(AppDbContext db, Datasets.Dataset dataset, CancellationToken cancellationToken) =>
        (await db.Provenances
            .Where(p => p.Source.StartsWith(dataset.Prefix))
            .Select(p => new { p.Source, p.Claims })
            .ToListAsync(cancellationToken))
        .Where(p => Datasets.Claims(dataset, p.Source))
        .Sum(p => p.Claims);

    /// <summary>The rows credited to this dataset: each row once, to the dataset with the longest claim on it.</summary>
    internal static int Of(IEnumerable<(string Source, int Rows)> counted, Datasets.Dataset dataset) =>
        counted.Where(row => Datasets.Claims(dataset, row.Source)).Sum(row => row.Rows);

    private static IEnumerable<(string Source, int Rows)> Undeclared(
        IEnumerable<(string Source, int Rows)> counted) =>
        counted.Where(row => Datasets.Match(row.Source) is null);

}

/// <param name="Licence">
/// Its licence's short name. On this project's own entry, the one the owner set for our work, and
/// null while he has not decided.
/// </param>
/// <param name="Counts">
/// How many rows of each kind it accounts for, so a reader can see how much of what they are
/// looking at rests on which licence.
/// </param>
/// <param name="Contains">
/// Further works bound into the same source under their own terms, empty for almost every dataset.
/// A reader who is told only that the lexicon is public domain has been told something false about
/// 6,070 of its entries.
/// </param>
/// <param name="Citation">
/// How the author asked to be cited, where the source publishes a form. Null where none is
/// published — silence, not an assertion that none is owed.
/// </param>
/// <param name="Obliges">
/// What this source requires of anything published from it — share-alike, NonCommercial, a
/// trademark that must not be carried. Null where the terms ask for nothing beyond attribution,
/// which is the common case and is why the ones that are set matter.
/// </param>
public record DatasetResponse(
    string Id,
    string Name,
    string Author,
    string? Licence,
    string? LicenceUrl,
    string Url,
    string Covers,
    string? Citation,
    string? Obliges,
    DatasetCounts Counts,
    IList<WorkResponse> Contains)
{
    /// <summary>
    /// What its licence lets a reader do, in one word: <c>free</c>, <c>by</c>, <c>by-sa</c>,
    /// <c>by-nc</c>, <c>by-nc-sa</c>, <c>by-nd</c>, <c>by-nc-nd</c> or <c>own</c>. See <see cref="ReuseTerms"/>.
    /// </summary>
    public string Terms { get; init; } = ReuseTerms.Own;

    /// <summary>The rights holder's own site, where it is not <see cref="Url"/>; null otherwise.</summary>
    public string? RightsHolderUrl { get; init; }

    /// <summary>
    /// What this project changed in the dataset, one sentence each, where its terms ask for a note of
    /// the changes; empty for the rest.
    /// </summary>
    public IList<string> Changes { get; init; } = [];
}

/// <param name="Covers">Which part of the dataset is this work's, so the credit lands on the right rows.</param>
public record WorkResponse(
    string Name,
    string Author,
    string Licence,
    string LicenceUrl,
    string Covers);

/// <param name="Glosses">Words this dataset glosses, where the gloss on a word is what it supplies.</param>
/// <param name="Parsings">Words given a second analysis by this dataset, beside the edition's own.</param>
/// <param name="Commandments">Commandments of the Torah, as a count of them numbers them.</param>
/// <param name="Topics">Subjects of a topical index, each with the verses filed under it.</param>
/// <param name="CrossReferences">Verses sent to other verses, or detected parallels between verses.</param>
public record DatasetCounts(
    int Entities,
    int Events,
    int Periods,
    int Lemmas,
    int Glosses,
    int Lexicon,
    int Links,
    int Parsings,
    int Commandments,
    int Topics,
    int CrossReferences)
{
    /// <summary>Claims made on links somebody else drew: a second answer beside the link's own.</summary>
    public int Claims { get; init; }

    /// <summary>Texts placed in the shared verse numbering by this dataset.</summary>
    public int Texts { get; init; }

    /// <summary>Comments of a commentary, each over the passage it was written on.</summary>
    public int Comments { get; init; }

    /// <summary>
    /// Points on the map whose coordinates this dataset measured, where it is not the gazetteer that
    /// identified the place: every answer a place's page shows with a point, its likeliest included.
    /// </summary>
    public int Points { get; init; }
}

/// <param name="Source">
/// The source string as the rows carry it. A dataset that reaches the database without being
/// declared shows up here, which is the point: unattributed rows are worse than absent ones.
/// </param>
public record UndeclaredResponse(string Source, int Rows);

public record DatasetListResponse(IList<DatasetResponse> Items, IList<UndeclaredResponse> Undeclared);

/// <summary>
/// A dataset that measured points on the map, as the map's credit names it: the credit, how the author asked to be cited
/// and what the terms ask of a reuser (<see cref="DatasetResponse"/>), and how many points are its.
/// </summary>
internal record MeasuringDatasetResponse(
    string Id,
    string Name,
    string Author,
    string? Licence,
    string? LicenceUrl,
    string Url,
    string? Citation,
    string? Obliges,
    int Points);

/// <summary>A dataset as a credit names it: whose a row is and under what licence, with a link to each.</summary>
internal record DatasetCreditResponse(string Id, string Name, string Author, string? Licence, string? LicenceUrl, string Url);

/// <summary>
/// The credits an answer carries for the datasets its own rows cite, so the page it is written for names them without
/// asking for <c>/v1/datasets</c>, which also carries every dataset's counts and every undeclared source string.
/// </summary>
internal static class DatasetCredits
{
    private static readonly Dictionary<string, Datasets.Dataset> ById = Datasets.All.ToDictionary(d => d.Id, StringComparer.Ordinal);

    /// <summary>A dataset's licence as the site states it: this project's own work under the licence the owner chose.</summary>
    public static (string? Name, string? Url) Licence(Datasets.Dataset dataset, SiteSettingsFile settings) =>
        dataset.OwnWork && settings.OwnWorkLicence is { } own ? (own.Name, own.Url) : (dataset.Licence, dataset.LicenceUrl);

    /// <summary>The declared datasets among <paramref name="cited"/>, each once, by id.</summary>
    public static IList<DatasetCreditResponse> Of(IEnumerable<string?> cited, SiteSettingsFile settings) =>
    [
        .. cited.OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(id => ById.GetValueOrDefault(id)).OfType<Datasets.Dataset>()
            .Select(dataset =>
            {
                var (licence, url) = Licence(dataset, settings);
                return new DatasetCreditResponse(dataset.Id, dataset.Name, dataset.Author, licence, url, dataset.Url);
            }),
    ];

    /// <summary>Every dataset a record's page credits: the record's own, its claims', names', relationships' and events'.</summary>
    public static IList<DatasetCreditResponse> Of(EntityResponse entity, SiteSettingsFile settings) =>
        Of(
        [
            entity.SourceId,
            .. entity.Claims.Select(c => c.Dataset),
            .. entity.Alternatives.Select(a => a.Dataset),
            .. entity.ReferenceSources.Select(r => r.Dataset),
            .. entity.Relationships.SelectMany(r => r.Corroboration.Select(w => w.Dataset).Prepend(r.Dataset)),
            .. entity.Events.Select(e => e.SourceId),
        ], settings);
}

internal sealed record DatasetTally(
    IReadOnlyList<(Datasets.Dataset Dataset, DatasetCounts Counts)> Counted,
    IReadOnlyList<UndeclaredResponse> Undeclared);

/// <summary>
/// The dataset counts, read once from what the build stored (<see cref="ReleaseFacts"/>), or counted where it stored none, and
/// kept for the life of the process: a new corpus is always a restart. Every page that credits a source asks for them, and
/// counting them sweeps the link table: most of a second on a workstation, half a minute on a small server.
/// </summary>
internal sealed class DatasetCountsCache(IServiceScopeFactory scopes)
{
    private readonly PerRelease<DatasetTally> _tally = new(async token =>
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await ReleaseFacts.Read(db, ReleaseFacts.DatasetsKey, token) is { } stored && ReleaseFacts.ReadDatasets(stored) is { } read
            ? read
            : await StatementTimeout.Unhurried(db, () => DatasetEndpoints.Count(db, token), token);
    });

    public Task<DatasetTally> Get(CancellationToken cancellationToken) => _tally.Get(cancellationToken);
}
