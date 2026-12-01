using System.Text;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Desk;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Publishing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Essenthos.Core.Tests.Platform;

/// <summary>
/// A release made while texts are withdrawn is made from a copy without them: the text goes with every row that stands on it
/// or names it, the other texts keep every row they had, and the copy is read for the slug before it is dumped.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class PublishedCopyTests : IDisposable
{
    private readonly WitnessDatabase _database;
    private readonly AppDbContext _db;

    public PublishedCopyTests(WitnessDatabase database)
    {
        _database = database;
        _db = database.NewContext();
        _db.Database.ExecuteSqlRaw("DELETE FROM text; DELETE FROM verification_run; DELETE FROM release_fact;");
        Corpus.Add(_db, "KEPT", TextKind.Translation, "eng", (1, 1, ["In", "the", "beginning"]));
        Corpus.Add(_db, "GONE", TextKind.Translation, "deu", (1, 1, ["Im", "Anfang"]));
        Corpus.Add(_db, "ORIG", TextKind.CriticalEdition, "hbo", (1, 1, ["בְּ", "רֵאשִׁית"]));
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Database.ExecuteSqlRaw("DELETE FROM text; DELETE FROM verification_run; DELETE FROM release_fact;");
        _db.Dispose();
    }

    [Fact]
    public void TheWithdrawnTextsAreTheOwnersTwoUnderTheirTicket()
    {
        WithdrawnTexts.All.Select(t => (t.Slug, t.Ticket)).Should().Equal(("CSP2009", "TSK-2136"), ("SCH1951", "TSK-2136"));
        WithdrawnTexts.IsWithdrawn("csp2009").Should().BeTrue();
        WithdrawnTexts.Of("JND2024").Should().BeNull();
        WithdrawnTexts.All.Should().OnlyContain(t => t.Why.Length > 0 && t.Since == new DateOnly(2026, 12, 1));
    }

    [Fact]
    public void TheReaderAndTheConsoleMarkAWithdrawnTextAndNoOther()
    {
        Text Of(string slug) => new() { Slug = slug, Name = slug, Language = "ces" };
        var coverage = new CoverageResponse(1, 66, [1]);
        Texts.Corpus(Of("CSP2009"), coverage, true).Withdrawn.Should().Be("TSK-2136");
        Texts.Corpus(Of("BKR1613"), coverage, true).Withdrawn.Should().BeNull();
        TextBoard.About(Of("SCH1951")).Withdrawn.Should().Be(new TextWithdrawal("TSK-2136", "2026-12-01", WithdrawnTexts.Of("SCH1951")!.Why));
        TextBoard.About(Of("JND2024")).Withdrawn.Should().BeNull();
    }

    [Fact]
    public void AListWithoutItsHeaderOrWithAShortLineIsRefused()
    {
        var withoutHeader = () => WithdrawnTexts.Read(Stream("CSP2009\tTSK-2136\t2026-12-01\twhy\n"));
        withoutHeader.Should().Throw<InvalidDataException>();
        var shortLine = () => WithdrawnTexts.Read(Stream("text\tticket\tsince\twhy\nCSP2009\tTSK-2136\n"));
        shortLine.Should().Throw<InvalidDataException>();
        WithdrawnTexts.Read(Stream("# a comment\ntext\tticket\tsince\twhy\nX\tT-1\t2026-12-01\tbecause\n")).Should().ContainKey("x");
    }

    [Fact]
    public async Task AWithdrawnTextGoesWithItsLinksBothWaysAndItsKeylessRowsAndTheOtherTextsKeepEveryRow()
    {
        var (kept, gone, original) = (await Id("KEPT"), await Id("GONE"), await Id("ORIG"));
        var keptWords = await Words(kept);
        var goneWords = await Words(gone);
        var originalWords = await Words(original);
        await using (var connection = _database.NewConnection())
        {
            await connection.OpenAsync();
            await SeedLinks.Write(connection, null,
            [
                new SeedLink(kept, original, LinkRelation.Renders, LinkMethod.Aligner, 0.9, "aligner", null, [keptWords[1]], [originalWords[1]]),
                new SeedLink(gone, original, LinkRelation.Renders, LinkMethod.Aligner, 0.9, "aligner", null, [goneWords[1]], [originalWords[1]]),
                new SeedLink(original, gone, LinkRelation.Renders, LinkMethod.Aligner, 0.9, "aligner", null, [originalWords[0]], [goneWords[0]]),
                new SeedLink(gone, kept, LinkRelation.Renders, LinkMethod.Aligner, 0.9, "aligner", null, [goneWords[0]], [keptWords[0]]),
            ]);
            await Execute(connection,
                $$"""
                INSERT INTO word_rendered_strong (word_id, verse_id, strong_number)
                SELECT id, verse_id, 'H7225' FROM word WHERE id IN ({{keptWords[1]}}, {{goneWords[1]}});
                INSERT INTO verification_run (ran_at, broken, rendered, measures, rendered_words, words) VALUES (now(), 0, 0.5, '{"texts": ["GONE", "KEPT"]}', 1, 2);
                """);
        }

        var before = await Counts(kept, original);
        var withdrawal = await PublishedCopy.Withdraw(Connection, ["GONE", "NOT-HERE"], NullLogger.Instance, CancellationToken.None);

        withdrawal!.Texts.Should().Equal("GONE");
        withdrawal.Words.Should().Be(2);
        withdrawal.Links.Should().Be(3);
        (await Scalar("SELECT count(*) FROM text WHERE slug = 'GONE'")).Should().Be(0);
        (await Scalar($"SELECT count(*) FROM word WHERE text_id = {gone}")).Should().Be(0);
        (await Scalar($"SELECT count(*) FROM link WHERE {gone} IN (from_text_id, to_text_id)")).Should().Be(0);
        (await Scalar($"SELECT count(*) FROM link_word WHERE word_id IN ({goneWords[0]}, {goneWords[1]})")).Should().Be(0);
        (await Scalar($"SELECT count(*) FROM word_rendered_strong WHERE word_id = {goneWords[1]}")).Should().Be(0);
        (await Scalar("SELECT count(*) FROM verification_run")).Should().Be(0, "every measurement was made with the withdrawn text in");
        (await Counts(kept, original)).Should().Equal(before);
        (await Scalar("SELECT claims FROM provenance WHERE source = 'aligner'")).Should().Be(1, "the claims of the links that went are no longer counted");
        (await PublishedCopy.Survivors(Connection, ["GONE"], NullLogger.Instance, CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task ACopyHoldingNoWithdrawnTextIsLeftAsItIs()
    {
        (await PublishedCopy.Withdraw(Connection, ["NOT-HERE"], NullLogger.Instance, CancellationToken.None)).Should().BeNull();
        (await Scalar("SELECT count(*) FROM text")).Should().Be(3);
    }

    [Fact]
    public async Task TheTargetsCheckNamesATextAFactOrAMeasurementThatHoldsAWithdrawnSlug()
    {
        var query = PublishedCopy.SurvivorsQuery(["GONE"]);
        (await Text(query)).Should().Be("text GONE");

        _db.Database.ExecuteSqlRaw("DELETE FROM text WHERE slug = 'GONE'");
        (await Text(query)).Should().BeEmpty();

        await using (var connection = _database.NewConnection())
        {
            await connection.OpenAsync();
            await Execute(connection,
            """
            INSERT INTO release_fact (key, stamp, body) VALUES ('texts', '1', '{"GONE": {}, "KEPT": {}}'), ('datasets', '1', '{"GONER": 1}');
            INSERT INTO verification_run (ran_at, broken, rendered, measures, rendered_words, words) VALUES (now(), 0, 0.5, '{"reach": [{"from": "GONE"}]}', 1, 2);
            """);
        }

        (await Text(query)).Should().Be("release_fact texts; verification_run 1");
        (await PublishedCopy.Survivors(Connection, ["GONE"], NullLogger.Instance, CancellationToken.None))
            .Should().Equal("release_fact: 1 rows", "verification_run: 1 rows");
    }

    private string Connection => _database.NewConnection().ConnectionString;

    /// <summary>Every row the kept texts hold in the tables a withdrawal reaches, by table.</summary>
    private async Task<List<string>> Counts(int kept, int original) =>
    [
        $"words {await Scalar($"SELECT count(*) FROM word WHERE text_id IN ({kept}, {original})")}",
        $"verses {await Scalar($"SELECT count(*) FROM verse WHERE text_id IN ({kept}, {original})")}",
        $"links {await Scalar($"SELECT count(*) FROM link WHERE from_text_id = {kept} AND to_text_id = {original}")}",
        $"link words {await Scalar($"SELECT count(*) FROM link_word lw JOIN link l ON l.id = lw.link_id WHERE l.from_text_id = {kept} AND l.to_text_id = {original}")}",
        $"claims {await Scalar($"SELECT count(*) FROM link_claim c JOIN link l ON l.id = c.link_id WHERE l.from_text_id = {kept} AND l.to_text_id = {original}")}",
        $"rendered {await Scalar($"SELECT count(*) FROM word_rendered_strong r JOIN word w ON w.id = r.word_id WHERE w.text_id = {kept}")}",
    ];

    private async Task<int> Id(string slug) => await _db.Texts.Where(t => t.Slug == slug).Select(t => t.Id).SingleAsync();

    private async Task<List<long>> Words(int text) =>
        await _db.Words.Where(w => w.TextId == text).OrderBy(w => w.Position).Select(w => w.Id).ToListAsync();

    private async Task<long> Scalar(string sql)
    {
        await using var connection = _database.NewConnection();
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task<string> Text(string sql)
    {
        await using var connection = _database.NewConnection();
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (string?)await command.ExecuteScalarAsync() ?? "";
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static MemoryStream Stream(string text) => new(Encoding.UTF8.GetBytes(text));
}
