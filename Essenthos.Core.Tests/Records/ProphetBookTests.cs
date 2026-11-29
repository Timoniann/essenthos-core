using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Descriptions;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Products;
using Essenthos.Core.Records;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace Essenthos.Core.Tests.Records;

/// <summary>
/// The prophets the books are named for, put back from their record file and served beside the kings: one whose book
/// names no king and no year is listed with no statement, so the chart lists him apart. And the words that tell a
/// prophet from another of his name, cut from his line.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class ProphetBookTests : IDisposable
{
    private const string Product = "records/facts/prophet-books";

    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;
    private readonly string _resources = Path.Combine(Path.GetTempPath(), "essenthos-products", Guid.NewGuid().ToString("N"));

    public ProphetBookTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
        if (Directory.Exists(_resources))
        {
            Directory.Delete(_resources, true);
        }
    }

    [Fact]
    public async Task AProphetWhoseBookNamesNoKingIsServedWithHisBookAndNoStatement()
    {
        var joel = Person("joel-11", "Joel");
        var hosea = Person("hosea", "Hosea");
        var jeroboam = Person("jeroboam-2", "Jeroboam");
        _db.RulerReigns.Add(new RulerReign { EntityId = jeroboam.Id, Realm = RulerRealms.Israel, Position = 13, Source = "test" });
        _db.ReignStatements.Add(new ReignStatement
        {
            EntityId = hosea.Id, RulerEntityId = jeroboam.Id, Role = ReignRoles.Prophet, Kind = ReignStatementKinds.Superscription,
            CanonicalBook = 28, CanonicalChapter = 1, CanonicalVerse = 1, Source = "test",
        });
        await _db.SaveChangesAsync();

        var store = new ProductStore(_resources);
        var file = RecordFiles.All.Single(f => f.Product == Product);
        using (var writer = store.Create(Product, file.Kind, file.Schema(), ProductHeader.DescribeProducer(RecordFiles.Producer), []))
        {
            writer.WriteAll([["hosea", "28.1:1", "test"], ["joel-11", "29.1:1", "test"]]);
            writer.Complete();
        }

        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)_transaction.GetDbTransaction();
        (await RecordFiles.LoadFiles(connection, transaction, store, [file], default))
            .Should().Equal((Product, 2L));

        var kings = await KingsEndpoints.Kings(_db, "eng", false, default);

        kings.Books!.Select(b => (b.Prophet, b.Verse.Book, b.Verse.Chapter, b.Verse.Verse))
            .Should().Equal(("hosea", "Hosea", 1, 1), ("joel-11", "Joel", 1, 1));
        kings.People.Select(p => p.Slug).Should().BeEquivalentTo("hosea", "joel-11");
        kings.Statements.Should().ContainSingle().Which.Person.Should().Be("hosea");
        joel.Id.Should().BePositive();
    }

    [Fact]
    public void AProphetIsToldApartByTheFirstClauseThatIsNotWhoseProphetHeWas() =>
        KingsEndpoints.Qualifier(Line(
                [("пророк ", null), ("Ахава", "ahab"), (", ", null), ("син ", null), ("Їмли", "imlah")],
                "prophet-to", "son-of", "son-of"))
            .Should().Be("син Їмли");

    [Fact]
    public void ARunOfOneRelationIsOneClause() =>
        KingsEndpoints.Qualifier(Line(
                [("пророк ", null), ("Баші", "baasha"), (" та ", null), ("Йосафата", "jehoshaphat-3"), (", ", null), ("син ", null), ("Ханані", "hanani")],
                "prophet-to", "prophet-to", "son-of", "son-of"))
            .Should().Be("син Ханані");

    [Fact]
    public void ALineThatSaysOnlyWhoseProphetHeWasTellsNothingApart() =>
        KingsEndpoints.Qualifier(Line([("пророк ", null), ("Єровоама", "jeroboam")], "prophet-to")).Should().BeNull();

    [Fact]
    public void PartsThatDoNotMatchTheClausesAreNotCut() =>
        KingsEndpoints.Qualifier(Line([("пророк ", null), ("Ахава", "ahab")], "prophet-to", "son-of")).Should().BeNull();

    private Entity Person(string slug, string name)
    {
        var entity = new Entity { Kind = EntityKind.Person, Slug = slug, Name = name, Sex = "male" };
        _db.Entities.Add(entity);
        _db.SaveChanges();
        return entity;
    }

    private static EntityDescriptorResponse Line((string Text, string? Slug)[] parts, params string[] relations) =>
        new("ukr",
            [
                .. parts.Select(p => new DescriptorPartResponse(p.Text)
                {
                    Entity = p.Slug is null ? null : new DescriptorTargetResponse("person", p.Slug, p.Text, p.Slug),
                }),
            ],
            [
                .. relations.Select((relation, i) => new DescriptorClaimResponse(
                    i + 1, relation, new DescriptorTargetResponse("person", $"t{i}", "t", "t"), null, "test", null, "test", false)),
            ]);
}
