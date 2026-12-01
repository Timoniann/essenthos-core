using Essenthos.Core.Database;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Pages;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Essenthos.Core.Tests.Platform;

/// <summary>
/// The validator's own invariant: a page's <c>Last-Modified</c> is never earlier than the process's
/// start — not with no picture, not with a picture that cannot be read, and not with a picture the
/// corpus drew long before this process was born.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class PageValidatorTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;
    private readonly ServiceProvider _services;
    private readonly string _folder = Directory.CreateTempSubdirectory("page-validator-").FullName;
    private readonly DateTimeOffset _started;

    public PageValidatorTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();
        _services = new ServiceCollection().AddSingleton(_db).BuildServiceProvider();
        _started = DateTimeOffset.UtcNow;
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _services.Dispose();
        _db.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task ALastModifiedIsNeverEarlierThanTheProcessStart()
    {
        var validator = Validator();

        (await Validity(validator, null)).LastModified.Should().BeOnOrAfter(_started.AddSeconds(-2));
        (await Validity(validator, Unreadable())).LastModified.Should().BeOnOrAfter(_started.AddSeconds(-2),
            "the picture that cannot be read is floored at the process's start, not at DateTimeOffset.MinValue");
        (await Validity(validator, DrawnYearsAgo())).LastModified.Should().BeOnOrAfter(_started.AddSeconds(-2),
            "a picture an older build drew is not taken for this one's change date");
    }

    private PageValidator Validator() => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        new SiteSettingsFile(Path.Combine(_folder, "settings.json"), NullLogger<SiteSettingsFile>.Instance),
        new DownloadsCatalogue(null, null, NullLogger<DownloadsCatalogue>.Instance));

    private static ShellReading Reading() => new("html", new Dictionary<string, PageWording>());

    private static PlacePicture? Unreadable() => new("places/eng/dibon.webp", "abc123def456", 10, 10) { WrittenAt = default };

    private static PlacePicture DrawnYearsAgo() => new("places/eng/dibon.webp", "abc123def456", 10, 10)
    {
        WrittenAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    private static async Task<PageValidity> Validity(PageValidator validator, PlacePicture? picture) =>
        await validator.For(Reading(), picture, default);
}
