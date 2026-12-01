using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Pages;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Essenthos.Core.Tests.Reader;

/// <summary>
/// A verse that reaches an address without being placed at it: one verse that spans two. Where two
/// spanning verses reach the same address, the same one wins every time — the winner is the edition's
/// earliest (by number, then label, then id), not whatever the database happened to read first.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class SpannedVerseTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;
    private readonly PageCache _cache = new();
    private readonly ServiceProvider _services;
    private readonly string _folder = Directory.CreateTempSubdirectory("spanned-verse-").FullName;

    public SpannedVerseTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();

        // No verse is placed at Genesis 1:1; two verses of the same text reach it without being placed there.
        var english = Corpus.Add(_db, "test-english", TextKind.Translation, "eng",
            (1, 2, ["And", "the", "earth"]),
            (1, 3, ["And", "God", "said"]));
        _db.SaveChanges(); // the verses need ids before the spanning references can name them
        foreach (var verse in _db.Verses.Where(v => v.TextId == english.Id).ToList())
        {
            _db.VerseReferences.Add(new VerseReference
            {
                Verse = verse, CanonicalBook = 1, CanonicalChapter = 1, CanonicalVerse = 1, IsPrimary = false,
            });
        }

        _db.SaveChanges();
        _services = new ServiceCollection().AddScoped(_ => _db).BuildServiceProvider();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _services.Dispose();
        _cache.Dispose();
        _db.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task ASpanningVerseResolvesAtTheAddressItReachesWithoutBeingPlacedThere()
    {
        (await Loader().SpannedVerse(TextId(), Address(), default)).Should().Be("And the earth",
            "the verse is not primary at Genesis 1:1, which is what a spanning verse is");
    }

    [Fact]
    public async Task TheSameVerseWinsAcrossRepeatedLoads()
    {
        var loader = Loader();
        var first = await loader.SpannedVerse(TextId(), Address(), default);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            (await loader.SpannedVerse(TextId(), Address(), default)).Should().Be(first,
                "the winner is the earliest of the spanning verses, not the read's order");
        }
    }

    private PageLoader Loader() => new(_db, new CanonIndex(_services.GetRequiredService<IServiceScopeFactory>()),
        new SiteSettingsFile(Path.Combine(_folder, "settings.json"), NullLogger<SiteSettingsFile>.Instance),
        _cache, new DownloadsCatalogue(null, null, NullLogger<DownloadsCatalogue>.Instance));

    private PageAddress Address() =>
        new(SiteLanguage.English, PageKind.SingleVerse, "/verse/genesis/1/1") { Book = 1, Chapter = 1, Verse = 1 };

    private int TextId() => _db.Texts.Single(t => t.Slug == "test-english").Id;
}
