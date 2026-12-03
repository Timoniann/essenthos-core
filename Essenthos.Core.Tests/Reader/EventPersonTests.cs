using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace Essenthos.Core.Tests.Reader;

/// <summary>
/// An event's answer carries what its page writes of the person it is tied to — name, kind, the line under it, the verse
/// count — so the page does not fetch the person's whole record (160 KB for the heaviest) to write one line.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class EventPersonTests : IDisposable
{
    private static readonly SiteSettingsFile Settings = new(
        Path.Combine(Path.GetTempPath(), $"no-settings-{Guid.NewGuid():N}.json"),
        Microsoft.Extensions.Logging.Abstractions.NullLogger<SiteSettingsFile>.Instance);

    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;

    public EventPersonTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();
        var noah = new Entity { Kind = EntityKind.Person, Slug = "noahtest", Name = "Noah", Distinguisher = "builder of the ark" };
        _db.Entities.Add(noah);
        _db.SaveChanges();
        foreach (var (verse, source) in new[] { (1, "test"), (2, "test"), (2, "other") })
        {
            _db.EntityVerses.Add(new EntityVerse
            {
                EntityId = noah.Id, CanonicalBook = 1, CanonicalChapter = 6, CanonicalVerse = verse, Label = "Noah", Disputed = false, Source = source,
            });
        }

        _db.Events.AddRange(
            new Event { Slug = "flood-test", Name = "The Flood began", Source = "BibleData", EntityId = noah.Id },
            new Event { Slug = "nobody-test", Name = "Something happened", Source = "BibleData" });
        _db.Periods.Add(new Period { Slug = "noah-life-test", Name = "Noah's life", Source = "BibleData", EntityId = noah.Id });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
    }

    [Fact]
    public async Task TheEventCarriesItsPersonsKindNameLineAndVerseCount()
    {
        var shown = await EncyclopediaEndpoints.EventDetail(_db, Settings, "flood-test", "eng", "eng", default);

        shown!.Person.Should().NotBeNull();
        shown.Person!.Slug.Should().Be("noahtest");
        shown.Person.Kind.Should().Be("person");
        shown.Person.Name.Should().Be("Noah");
        shown.Person.Distinguisher.Should().Be("builder of the ark");
        shown.Person.References.Should().Be(2, "verses are counted, not namings");
    }

    [Fact]
    public async Task AnEventWithNoPersonCarriesNone()
    {
        var shown = await EncyclopediaEndpoints.EventDetail(_db, Settings, "nobody-test", "eng", "eng", default);

        shown!.Person.Should().BeNull();
    }

    [Fact]
    public async Task ThePeriodNamesItsPersonWithTheKindALinkNeeds()
    {
        var shown = await EncyclopediaEndpoints.PeriodDetail(_db, "noah-life-test", default, "eng");

        shown!.Entity!.Kind.Should().Be("person");
        shown.Entity.Name.Should().Be("Noah");
    }
}
