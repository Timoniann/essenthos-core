using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Products;
using Essenthos.Core.Records;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace Essenthos.Core.Tests.Records;

/// <summary>
/// The load guard for a file whose rows are inserted by a single statement: a row whose slug names
/// no record drops out of the INSERT's join, and a file that does not all land fails the load —
/// the guarantee <see cref="RecordFiles.LoadFiles"/>'s docstring makes, pinned here because no
/// test said it before.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class RecordLoadGuardTests : IDisposable
{
    private readonly string _resources = Path.Combine(Path.GetTempPath(), "essenthos-products", Guid.NewGuid().ToString("N"));
    private readonly AppDbContext _db;
    private readonly IDbContextTransaction _transaction;

    public RecordLoadGuardTests(WitnessDatabase database)
    {
        _db = database.NewContext();
        _transaction = _db.Database.BeginTransaction();
        _db.Entities.Add(new Entity { Kind = EntityKind.Person, Slug = "noah", Name = "noah" });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _db.Dispose();
        if (Directory.Exists(_resources))
        {
            Directory.Delete(_resources, recursive: true);
        }
    }

    [Fact]
    public async Task AFileWhoseRowsDoNotAllLandFailsTheLoad()
    {
        var file = RecordFiles.All.Single(f => f.Product == "records/facts/verses");
        var store = new ProductStore(_resources);
        using (var writer = store.Create(file.Product, file.Kind, file.Schema(), "test", []))
        {
            writer.WriteAll(
            [
                ["noah", "1.1:2", null, "false", "false", "false", "a test"],
                ["nobody-such", "1.1:2", null, "false", "false", "false", "a test"],
            ]);
        }

        await FluentActions.Awaiting(() => Load(file)).Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*written*", "the dangling slug drops its row from the INSERT's join, and the load says so");
    }

    private Task Load(RecordFile file) =>
        RecordFiles.LoadFiles(
            (NpgsqlConnection)_db.Database.GetDbConnection(), (NpgsqlTransaction)_transaction.GetDbTransaction(),
            new ProductStore(_resources), [file], CancellationToken.None);
}
