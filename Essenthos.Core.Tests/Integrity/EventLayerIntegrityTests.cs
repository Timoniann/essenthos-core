using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Verification;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Essenthos.Core.Tests.Integrity;

/// <summary>
/// The events layer as the integrity catalog reads it: the shapes no correct load produces — a
/// stated year of the common era that no reckoning has, a period anchored to one event and
/// nothing else, a span that ends before it begins, an event no chronology dates — and the floor
/// that names a layer dropped whole. Each is arranged on a corpus that is otherwise sound.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class EventLayerIntegrityTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;
    private readonly CorpusCheck _check;

    public EventLayerIntegrityTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();

        var chronology = new Chronology { Slug = "test", Name = "The test reckoning", LastYearBeforeTheCommonEra = 4000, IsDefault = true, Position = 1 };
        var openedBy = new Event { Slug = "test-opened", Name = "The test period opened", YearFromCreation = 100, Source = "a test" };
        var closedBy = new Event { Slug = "test-closed", Name = "The test period closed", YearFromCreation = 150, Source = "a test" };
        _db.Chronologies.Add(chronology);
        _db.Events.AddRange(openedBy, closedBy);
        _db.EventDates.AddRange(
            new EventDate { Event = openedBy, Chronology = chronology, Year = 100 },
            new EventDate { Event = closedBy, Chronology = chronology, Year = 150 });
        _db.Periods.Add(new Period { Slug = "test-period", Name = "The test period", StartEvent = openedBy, EndEvent = closedBy, Source = "a test" });
        _db.SaveChanges();

        _check = new CorpusCheck(_db, NullLogger<CorpusCheck>.Instance);
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
    }

    [Fact]
    public async Task ASoundEventLayerBreaksNothing()
    {
        var measures = await _check.Measure();

        measures.Sound.Should().BeTrue(because: string.Join(
            ", ", measures.Integrity.Where(i => i.Found > 0).Select(i => $"{i.Found} {i.Breaks}")));
    }

    [Fact]
    public async Task AStatedYearOfZeroWithNoYearFromCreationIsFound()
    {
        var dated = await _db.EventDates.SingleAsync(d => d.Event!.Slug == "test-opened");
        dated.StatedYear = 0;
        dated.Year = null;
        _db.SaveChanges();

        (await Found(CorpusCheck.EventDatesStatingYearZero)).Should().Be(1);

        dated.Year = 100;
        _db.SaveChanges();
        (await Found(CorpusCheck.EventDatesStatingYearZero)).Should().Be(0,
            "the year from creation beside the stated zero is what saves the row");
    }

    [Fact]
    public async Task APeriodAnchoredToOneEventAndNothingElseIsFound()
    {
        var period = await _db.Periods.SingleAsync(p => p.Slug == "test-period");
        period.EndEventId = null;
        _db.SaveChanges();

        (await Found(CorpusCheck.PeriodsWithOneAnchor)).Should().Be(1);
    }

    [Fact]
    public async Task APeriodWhoseOwnYearsEndBeforeTheyBeginIsFound()
    {
        var period = await _db.Periods.SingleAsync(p => p.Slug == "test-period");
        period.StartYear = 150;
        period.EndYear = 100;
        _db.SaveChanges();

        (await Found(CorpusCheck.PeriodsEndBeforeTheyBegin)).Should().Be(1);
    }

    [Fact]
    public async Task APeriodAnchoredToEventsWhoseYearsRunBackwardsIsFound()
    {
        var period = await _db.Periods.SingleAsync(p => p.Slug == "test-period");
        (period.StartEvent!.YearFromCreation, period.EndEvent!.YearFromCreation) = (150, 100);
        _db.SaveChanges();

        (await Found(CorpusCheck.PeriodsEndBeforeTheyBegin)).Should().Be(1);
    }

    [Fact]
    public async Task AnEventNoChronologyDatesIsFound()
    {
        await _db.Database.ExecuteSqlRawAsync("DELETE FROM event_date WHERE event_id IN (SELECT id FROM event WHERE slug = 'test-opened')");

        (await Found(CorpusCheck.EventsNoChronologyDates)).Should().Be(1);
    }

    [Fact]
    public async Task AnEventLayerDroppedWholeIsFoundByTheFloor()
    {
        await _db.Database.ExecuteSqlRawAsync("DELETE FROM period; DELETE FROM event_date; DELETE FROM event; DELETE FROM chronology");

        (await Found(CorpusCheck.EventLayerEmptied)).Should().Be(1);
    }

    [Fact]
    public void AStatedYearOfZeroCannotBePlacedOnAnyAxis()
    {
        FluentActions.Awaiting(() => Task.Run(() => EncyclopediaEndpoints.Placed(null, 0, 4003)))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*a year of 0 exists in no reckoning*");
    }

    private async Task<int> Found(string breaks) =>
        (await _check.Measure()).Integrity.Single(check => check.Breaks == breaks).Found;
}
