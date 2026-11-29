using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Essenthos.Core.Accounts;
using Essenthos.Core.Configuration;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Endpoints;
using Essenthos.Core.Pages;
using Essenthos.Core.Publishing;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Essenthos.Core.Tests.Platform;

/// <summary>What a draft can hold, how its verses are ordered, and that a release must keep their verses.</summary>
public sealed class DraftsTests
{
    [Fact]
    public void ATitleIsTrimmedANoteIsCleanedAsACommentIsAndABodyIsKeptAsSent()
    {
        var written = DraftEndpoints.Written("  Repentance  ", "  for Sunday\r\nmorning  ", "# Matthew 3\r\n\r\nRepent  ")!;
        written.Title.Should().Be("Repentance");
        written.Note.Should().Be("for Sunday\nmorning");
        written.Body.Should().Be("# Matthew 3\r\n\r\nRepent  ", "the editor's Markdown is its own");

        DraftEndpoints.Written(null, "   ", null)!.Note.Should().BeNull("an empty note is no note");
        DraftEndpoints.Written(null, null, null).Should().Be(new DraftEndpoints.WrittenParts(null, null, null));
    }

    [Fact]
    public void EachPartHasItsLengthAndNoneHoldsANullCharacter()
    {
        DraftEndpoints.Written(new string('t', Limits.DraftTitle), new string('n', Limits.DraftNote), new string('b', Limits.DraftBody))
            .Should().NotBeNull();
        DraftEndpoints.Written(new string('t', Limits.DraftTitle + 1), null, null).Should().BeNull();
        DraftEndpoints.Written(null, new string('n', Limits.DraftNote + 1), null).Should().BeNull();
        DraftEndpoints.Written(null, null, new string('b', Limits.DraftBody + 1)).Should().BeNull();
        DraftEndpoints.Written("a\0b", null, null).Should().BeNull();
        DraftEndpoints.Written(null, null, "text\0").Should().BeNull();
    }

    [Fact]
    public void TheVersesNamedGoFirstInTheirOrderAndTheRestFollowInTheirs()
    {
        var verses = Enumerable.Range(0, 5).Select(i => new DraftVerse { Id = Guid.CreateVersion7(), Book = 40, Chapter = 3, Verse = i + 1, Position = i * 2 }).ToList();

        var ordered = DraftEndpoints.Reorder(verses, [verses[3].Id, verses[0].Id, Guid.NewGuid(), verses[3].Id]);

        ordered.Select(v => v.Verse).Should().Equal(4, 1, 2, 3, 5);
        ordered.Select(v => v.Position).Should().Equal(0, 1, 2, 3, 4);
    }

    [Fact]
    public void AShareSlugIsAHundredAndTwentyEightRandomBitsThatOnlyItsOwnShapeIsAskedFor()
    {
        var slugs = Enumerable.Range(0, 200).Select(_ => DraftEndpoints.NewShareSlug()).ToList();
        slugs.Should().OnlyHaveUniqueItems();
        slugs.Should().AllSatisfy(slug =>
        {
            slug.Should().HaveLength(Limits.DraftShareSlug).And.MatchRegex("^[A-Za-z0-9_-]+$");
            DraftEndpoints.IsShareSlug(slug).Should().BeTrue();
        });

        DraftEndpoints.IsShareSlug("short").Should().BeFalse();
        DraftEndpoints.IsShareSlug(new string('a', Limits.DraftShareSlug - 1) + "/").Should().BeFalse();
        DraftEndpoints.IsShareSlug(Guid.CreateVersion7().ToString()).Should().BeFalse("a draft's id is never its link");
    }

    [Fact]
    public void ADraftsPreviewIsItsWordsWithoutTheMarkdown()
    {
        PageViews.MarkdownPlain(
                "# Repentance\n\n> Repent ye, for the **kingdom** of heaven is at hand.\n> — Мт 3:2 (KJV)\n\n" +
                "- [ ] read [Matthew 3](/read/matthew/3?v=2)\n- <u>pray</u> and ~~fast~~\n\n| a | b |\n| --- | --- |\n| 1 | 2 |\n\n" +
                "[Ark](/objects/ark-of-the-covenant?embed=model)\n\n---\n\n> [!NOTE]\n> mind the \\*stars\\*")
            .Should().Be("Repentance Repent ye, for the kingdom of heaven is at hand. — Мт 3:2 (KJV) read Matthew 3 pray and fast a b 1 2 Ark mind the *stars*");
    }

    [Fact]
    public void ASharedDraftsPageIsAPreviewNobodyIndexes()
    {
        var address = PageAddress.Parse("/uk/drafts/shared/AbCdEfGhIjKlMnOpQrStUv");
        address.Kind.Should().Be(PageKind.SharedDraft);
        address.Slug.Should().Be("AbCdEfGhIjKlMnOpQrStUv", "a slug keeps its letters' case");
        address.Indexed.Should().BeFalse();
        PageAddress.Parse("/drafts/0190a3c4-0000-7000-8000-000000000000").Kind.Should().Be(PageKind.Section, "the author's own draft is still private");
        PageEndpoints.Robots("https://essenthos.org").Should().Contain("Disallow: /uk/drafts\n").And.Contain("Disallow: /drafts\n");

        var page = PageViews.SharedDraft(SiteLanguage.Ukrainian, PageWording.Compiled("uk"), address,
            new SharedDraftPreview("Покаяння", "# Покаяння\n\nПокайтеся, бо наблизилось **Царство** Небесне.", "Рут"));
        var html = PageHtml.Render(
            "<!doctype html><html lang=\"en\"><head><title>Essenthos</title></head><body><div id=\"root\"></div></body></html>",
            page, SiteLanguage.Ukrainian, "https://essenthos.org");
        html.Should().Contain("<meta name=\"robots\" content=\"noindex")
            .And.Contain("<meta property=\"og:title\" content=\"Покаяння\"")
            .And.Contain("og:description\" content=\"Покаяння Покайтеся, бо наблизилось Царство Небесне.\"")
            .And.Contain("Автор: Рут")
            .And.NotContain("rel=\"canonical\"");

        PageViews.SharedDraft(SiteLanguage.English, PageWording.Compiled("en"), address, new SharedDraftPreview(" ", "", "Ruth"))
            .Should().Match<PageContent>(p => p.Heading == "Untitled draft" && p.Description == "A draft by Ruth, shared from Essenthos.");
    }

    [Fact]
    public void AReleaseMustKeepTheVersesOfDraftsWhenTheDatabaseHasThem()
    {
        BookmarkAnchors.Anchors(tombstones: true, drafts: true).Should()
            .Contain("FROM draft_verse").And.Contain("end_chapter, end_verse FROM draft_verse");
        BookmarkAnchors.Anchors(tombstones: true).Should().NotContain("draft_verse", "an accounts database before drafts has no such table");
    }
}

/// <summary>
/// The drafts endpoints against a real accounts database and a corpus of a few verses: whose a draft
/// is, the revision a save names, the versions kept, what an account holds, the verses gathered and the
/// change feed that carries it all to another device.
/// </summary>
[Collection(WitnessDatabaseCollection.Name)]
public sealed class DraftsStoreTests(WitnessDatabase corpus) : IAsyncLifetime
{
    private static readonly string DatabaseName = $"essenthos_app_drafts_test_{Environment.ProcessId}";

    private string _connectionString = string.Empty;

    private TextEntry[] _texts = [];

    public async Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DatabaseConnection.ConnectionStringKey] = $"{WitnessDatabase.TestServer};Database=postgres",
            })
            .AddUserSecrets(typeof(DraftsStoreTests).Assembly)
            .AddEnvironmentVariables()
            .Build();

        _connectionString = new NpgsqlConnectionStringBuilder(DatabaseConnection.Read(configuration)) { Database = DatabaseName }
            .ConnectionString;

        await using (var db = NewContext())
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }

        // The class's tests share one corpus database, so its few verses are written once.
        _texts = await corpus.Shared(async () =>
        {
            await using var texts = corpus.NewContext();
            var kjv = Essenthos.Core.Tests.Corpus.Add(texts, "KJV", TextKind.Translation, "eng",
                (1, 1, ["In", "the", "beginning"]), (1, 2, ["And", "the", "earth"]), (1, 3, ["And", "God", "said"]),
                (2, 1, ["Thus", "the", "heavens"]));
            var bhs = Essenthos.Core.Tests.Corpus.Add(texts, "BHS", TextKind.CriticalEdition, "heb", (1, 1, ["בראשית"]));
            await texts.SaveChangesAsync();
            return new TextEntry[] { new(kjv.Id, "KJV", [1], true), new(bhs.Id, "BHS", [1], true) };
        });
    }

    public async Task DisposeAsync()
    {
        if (_connectionString.Length == 0)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
    }

    private AccountsDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AccountsDbContext>().UseNpgsql(_connectionString).Options);

    private async Task<Guid> NewAccount(string name = "Reader")
    {
        var account = new Account { Id = Guid.CreateVersion7(), DisplayName = name, CreatedAt = DateTimeOffset.UtcNow };
        await using var db = NewContext();
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private Task<Server> Start() => Server.Start(_connectionString, corpus, _texts);

    private static DraftVerseSent Passage(string book, int chapter, int verse, int? endChapter = null, int? endVerse = null, string? text = null) =>
        new(book, chapter, verse, endChapter, endVerse, text);

    [Fact]
    public async Task AnotherAccountFindsNoneOfAReadersDrafts()
    {
        var reader = await NewAccount();
        var other = await NewAccount("Another");
        await using var server = await Start();
        server.SignInAs(reader);
        var draft = await server.Create(new DraftCreate("Repentance", null, "Repent ye"));
        var version = (await server.Versions(draft.Id)).Single();

        server.SignInAs(other);
        (await server.Http.GetFromJsonAsync<DraftsResponse>("/v1/me/drafts"))!.Items.Should().BeEmpty();
        (await server.Http.GetAsync($"/v1/me/drafts/{draft.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.PatchAsJsonAsync($"/v1/me/drafts/{draft.Id}", new DraftUpdate(1, null, null, "mine now")))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.PostAsJsonAsync($"/v1/me/drafts/{draft.Id}/verses", new DraftVersesAdd([Passage("genesis", 1, 1)], null)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.PutAsJsonAsync($"/v1/me/drafts/{draft.Id}/verses/order", new DraftVerseOrder([])))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.GetAsync($"/v1/me/drafts/{draft.Id}/versions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.GetAsync($"/v1/me/drafts/{draft.Id}/versions/{version.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.PostAsJsonAsync($"/v1/me/drafts/{draft.Id}/versions/{version.Id}/restore", new DraftRestore(1)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.DeleteAsync($"/v1/me/drafts/{draft.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        server.SignInAs(reader);
        (await server.Read(draft.Id)).Body.Should().Be("Repent ye");
    }

    [Fact]
    public async Task OnlyASignedInReaderHasDrafts()
    {
        await using var server = await Start();

        (await server.Http.GetAsync("/v1/me/drafts")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await server.Http.PostAsJsonAsync("/v1/me/drafts", new DraftCreate("x", null, null))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ASaveMadeOnAnOlderRevisionIsRefusedWithTheCurrentOne()
    {
        var reader = await NewAccount();
        await using var server = await Start();
        server.SignInAs(reader);
        var draft = await server.Create(new DraftCreate(null, "for Sunday", null));
        draft.ContentRevision.Should().Be(1);
        draft.Title.Should().BeEmpty();

        var saved = await server.Save(draft.Id, new DraftUpdate(1, "Repentance", null, "Repent ye"));
        saved.ContentRevision.Should().Be(2);
        saved.Title.Should().Be("Repentance");
        saved.BodyLength.Should().Be("Repent ye".Length);

        var late = await server.Http.PatchAsJsonAsync($"/v1/me/drafts/{draft.Id}", new DraftUpdate(1, null, null, "an older window's text"));
        late.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var conflict = (await late.Content.ReadFromJsonAsync<DraftConflictResponse>())!;
        conflict.ContentRevision.Should().Be(2);
        conflict.Message.Should().NotBeNullOrEmpty();
        (await server.Read(draft.Id)).Body.Should().Be("Repent ye", "the refused save wrote nothing");

        (await server.Http.PatchAsJsonAsync($"/v1/me/drafts/{draft.Id}", new DraftUpdate(null, null, null, "x")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a save names the revision it was made on");

        // A verse gathered from another window moves the draft, not its text: the editor's next save still lands.
        await server.AddVerses(draft.Id, new DraftVersesAdd([Passage("genesis", 1, 1)], null));
        (await server.Save(draft.Id, new DraftUpdate(2, null, "", null))).ContentRevision.Should().Be(3);
        (await server.Read(draft.Id)).Note.Should().BeNull("an empty note removes it");

        // Sending what is already there changes nothing.
        (await server.Save(draft.Id, new DraftUpdate(3, "Repentance", null, "Repent ye"))).ContentRevision.Should().Be(3);
    }

    [Fact]
    public async Task ASaveWritesIntoTheNewestVersionUntilItIsTenMinutesOldAndARestoreKeepsWhatItReplaces()
    {
        var reader = await NewAccount();
        await using var server = await Start();
        server.SignInAs(reader);
        var draft = await server.Create(new DraftCreate("Draft", null, "first"));
        (await server.Versions(draft.Id)).Should().ContainSingle();

        await server.Save(draft.Id, new DraftUpdate(1, null, null, "second"));
        var versions = await server.Versions(draft.Id);
        versions.Should().ContainSingle("a save within the stretch writes into the newest version");
        (await server.Version(draft.Id, versions[0].Id)).Body.Should().Be("second");

        await Age(draft.Id, TimeSpan.FromMinutes(Limits.DraftVersionMinutes + 1));
        await server.Save(draft.Id, new DraftUpdate(2, null, null, "third"));
        versions = await server.Versions(draft.Id);
        versions.Should().HaveCount(2);
        (await server.Version(draft.Id, versions[0].Id)).Body.Should().Be("third", "the newest comes first and is the text as saved");
        (await server.Version(draft.Id, versions[1].Id)).Body.Should().Be("second");

        await server.Save(draft.Id, new DraftUpdate(3, null, "only the note", null));
        (await server.Versions(draft.Id)).Should().HaveCount(2, "a version keeps the title and body, not the note");
        (await server.Version(draft.Id, versions[0].Id)).Body.Should().Be("third");

        var restore = await server.Http.PostAsJsonAsync($"/v1/me/drafts/{draft.Id}/versions/{versions[1].Id}/restore", new DraftRestore(4));
        restore.StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = (await restore.Content.ReadFromJsonAsync<DraftResponse>())!;
        restored.Body.Should().Be("second");
        restored.ContentRevision.Should().Be(5);

        var after = await server.Versions(draft.Id);
        after.Should().HaveCount(3, "restoring starts a version of its own");
        (await server.Version(draft.Id, after[0].Id)).Body.Should().Be("second");
        (await server.Version(draft.Id, after[1].Id)).Body.Should().Be("third", "the text the restore replaced is kept");

        (await server.Http.PostAsJsonAsync($"/v1/me/drafts/{draft.Id}/versions/{versions[1].Id}/restore", new DraftRestore(4)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var another = await server.Create(new DraftCreate("Another", null, "elsewhere"));
        (await server.Http.GetAsync($"/v1/me/drafts/{another.Id}/versions/{versions[1].Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "a version is reached only through its own draft");
    }

    [Fact]
    public async Task ADraftKeepsItsFiftyLatestVersions()
    {
        var reader = await NewAccount();
        await using var server = await Start();
        server.SignInAs(reader);
        var draft = await server.Create(new DraftCreate(null, null, null));
        (await server.Versions(draft.Id)).Should().BeEmpty("an empty draft has nothing to keep");

        await using (var db = NewContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO draft_version (id, draft_id, title, body, body_length, started_at, at)
                SELECT gen_random_uuid(), {0}, '', 'old ' || n, 4 + length(n::text), now() - interval '1 day' + n * interval '1 minute',
                       now() - interval '1 day' + n * interval '1 minute'
                FROM generate_series(1, {1}) AS n
                """,
                draft.Id, Limits.DraftVersionsKept);
        }

        await server.Save(draft.Id, new DraftUpdate(1, null, null, "new"));

        var versions = await server.Versions(draft.Id);
        versions.Should().HaveCount(Limits.DraftVersionsKept);
        (await server.Version(draft.Id, versions[0].Id)).Body.Should().Be("new");
        (await server.Version(draft.Id, versions[^1].Id)).Body.Should().Be("old 2", "the oldest went to make room");
    }

    [Fact]
    public async Task ABodyHasItsLengthADraftItsVersesAndAnAccountItsDrafts()
    {
        var reader = await NewAccount();
        await using var server = await Start();
        server.SignInAs(reader);

        (await server.Http.PostAsJsonAsync("/v1/me/drafts", new DraftCreate(null, null, new string('b', Limits.DraftBody + 1))))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var full = await server.Create(new DraftCreate("Long", null, new string('b', Limits.DraftBody)));
        full.BodyLength.Should().Be(Limits.DraftBody);
        (await server.Http.PatchAsJsonAsync($"/v1/me/drafts/{full.Id}", new DraftUpdate(1, null, null, new string('b', Limits.DraftBody + 1))))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var draft = await server.Create(new DraftCreate("Verses", null, null));
        await using (var db = NewContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO draft_verse (id, draft_id, book, chapter, verse, end_chapter, end_verse, position, added_at)
                SELECT gen_random_uuid(), {0}, 1, 1, 1, 1, 1, n, now() FROM generate_series(0, {1} - 2) AS n
                """,
                draft.Id, Limits.DraftVerses);
        }

        (await server.Http.PostAsJsonAsync($"/v1/me/drafts/{draft.Id}/verses", new DraftVersesAdd([Passage("genesis", 1, 2), Passage("genesis", 1, 3)], null)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict, "the second would be one more than a draft gathers");
        (await server.AddVerses(draft.Id, new DraftVersesAdd([Passage("genesis", 1, 2)], null))).Should().HaveCount(Limits.DraftVerses);

        var many = await NewAccount("Prolific");
        await using (var db = NewContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO draft (id, account_id, title, body, body_length, content_revision, created_at, updated_at, revision)
                SELECT gen_random_uuid(), {0}, 'd' || n, '', 0, 1, now() - interval '30 days', now(), n FROM generate_series(1, {1}) AS n
                """,
                many, Limits.DraftsPerAccount);
        }

        server.SignInAs(many);
        (await server.Http.PostAsJsonAsync("/v1/me/drafts", new DraftCreate("one more", null, null)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AnAccountStartsSoManyDraftsADayAndItsBodiesHoldSoManyCharactersBetweenThem()
    {
        var busy = await NewAccount();
        var now = DateTimeOffset.UtcNow;
        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO draft (id, account_id, title, body, body_length, content_revision, created_at, updated_at, revision, deleted_at)
            SELECT gen_random_uuid(), {0}, '', '', 0, 1, now() - interval '1 hour', now(), n, CASE WHEN n % 2 = 0 THEN now() END
            FROM generate_series(1, {1}) AS n
            """,
            busy, Limits.DraftsPerDay);

        (await DraftEndpoints.Refusal(db, busy, null, 0, now, default))!.Status
            .Should().Be(StatusCodes.Status429TooManyRequests, "removing a draft does not give back the day's allowance");
        (await DraftEndpoints.Refusal(db, busy, null, 0, now.AddDays(1), default)).Should().BeNull();

        var writer = await NewAccount("Writer");
        var kept = Guid.CreateVersion7();
        const int each = Limits.DraftBody;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO draft (id, account_id, title, body, body_length, content_revision, created_at, updated_at, revision)
            SELECT CASE WHEN n = 1 THEN {3} ELSE gen_random_uuid() END, {0}, '', '', {1}, 1, now() - interval '30 days', now(), n
            FROM generate_series(1, {2}) AS n
            """,
            writer, each, Limits.DraftCharactersPerAccount / each, kept);

        (await DraftEndpoints.Refusal(db, writer, null, 1, null, default))!.Status.Should().Be(StatusCodes.Status409Conflict);
        (await DraftEndpoints.Refusal(db, writer, kept, each, null, default)).Should().BeNull("the draft being saved is not counted twice");
        (await DraftEndpoints.Refusal(db, writer, kept, each + 1, null, default))!.Status.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task AVerseIsGatheredByItsCanonicalAddressOnceAndInTheOrderTheReaderGives()
    {
        var reader = await NewAccount();
        await using var server = await Start();
        server.SignInAs(reader);
        var draft = await server.Create(new DraftCreate("Creation", null, null));
        var path = $"/v1/me/drafts/{draft.Id}/verses";

        var verses = await server.AddVerses(draft.Id, new DraftVersesAdd([Passage("Gen", 1, 1, 1, 2, "kjv"), Passage("genesis", 2, 1)], null));
        verses.Select(v => (v.Book, v.Chapter, v.Verse, v.EndChapter, v.EndVerse, v.Text)).Should().Equal(
            ("genesis", 1, 1, 1, 2, "KJV"), ("genesis", 2, 1, 2, 1, (string?)null));
        verses.Select(v => v.Position).Should().Equal(0, 1);

        (await server.Http.PostAsJsonAsync(path, new DraftVersesAdd([Passage("genesis", 1, 9)], null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "Genesis 1:9 is not a verse of this corpus");
        (await server.Http.PostAsJsonAsync(path, new DraftVersesAdd([Passage("genesis", 1, 2, text: "BHS")], null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "the text named has no such verse");
        (await server.Http.PostAsJsonAsync(path, new DraftVersesAdd([Passage("genesis", 1, 3, 1, 2)], null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a passage ends where it starts or later");
        (await server.Http.PostAsJsonAsync(path, new DraftVersesAdd([Passage("nowhere", 1, 1)], null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await server.Http.PostAsJsonAsync(path, new DraftVersesAdd([], null))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await server.AddVerses(draft.Id, new DraftVersesAdd([Passage("genesis", 2, 1)], null)))
            .Should().HaveCount(2, "a passage the draft has is not gathered twice");

        verses = await server.AddVerses(draft.Id, new DraftVersesAdd([Passage("genesis", 1, 3)], 1));
        verses.Select(v => (v.Chapter, v.Verse)).Should().Equal((1, 1), (1, 3), (2, 1));

        var reordered = await server.Http.PutAsJsonAsync($"{path}/order", new DraftVerseOrder([verses[2].Id, verses[0].Id]));
        reordered.StatusCode.Should().Be(HttpStatusCode.OK);
        (await reordered.Content.ReadFromJsonAsync<DraftVersesResponse>())!.Items.Select(v => (v.Chapter, v.Verse, v.Position))
            .Should().Equal((2, 1, 0), (1, 1, 1), (1, 3, 2));

        var removed = await server.Http.DeleteAsync($"{path}/{verses[0].Id}");
        removed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await removed.Content.ReadFromJsonAsync<DraftVersesResponse>())!.Items.Select(v => (v.Chapter, v.Verse, v.Position))
            .Should().Equal((2, 1, 0), (1, 3, 1));
        (await server.Http.DeleteAsync($"{path}/{verses[0].Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var read = await server.Read(draft.Id);
        read.Verses.Select(v => (v.Chapter, v.Verse)).Should().Equal((2, 1), (1, 3));
        (await server.Http.GetFromJsonAsync<DraftsResponse>("/v1/me/drafts"))!.Items.Single().VerseCount.Should().Be(2);
    }

    [Fact]
    public async Task APublicDraftIsReadByItsLinkAloneAndNothingCanBeChangedThere()
    {
        var reader = await NewAccount("Ruth");
        var other = await NewAccount("Another");
        await using var server = await Start();
        server.SignInAs(reader);
        var draft = await server.Create(new DraftCreate("Repentance", "only for me", "Repent ye"));
        draft.ShareSlug.Should().BeNull("a draft starts private");

        server.SignInAs(other);
        (await server.Http.PostAsync($"/v1/me/drafts/{draft.Id}/share", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        server.SignInAs(reader);
        var shared = await server.Share(draft.Id);
        var slug = shared.ShareSlug!;
        slug.Should().HaveLength(Limits.DraftShareSlug);
        shared.SharedAt.Should().NotBeNull();
        (await server.Share(draft.Id)).ShareSlug.Should().Be(slug, "sharing a public draft keeps its link");
        (await server.Read(draft.Id)).ShareSlug.Should().Be(slug);
        (await server.Http.GetFromJsonAsync<DraftsResponse>("/v1/me/drafts"))!.Items.Single().ShareSlug.Should().Be(slug);

        server.SignOut();
        var read = await server.Http.GetAsync($"/v1/shared/drafts/{slug}");
        read.StatusCode.Should().Be(HttpStatusCode.OK);
        read.Headers.GetValues("X-Robots-Tag").Single().Should().Contain("noindex");
        var raw = await read.Content.ReadAsStringAsync();
        raw.Should().NotContain(draft.Id.ToString()).And.NotContain(reader.ToString()).And.NotContain("only for me");
        var friend = (await read.Content.ReadFromJsonAsync<SharedDraftResponse>())!;
        (friend.Title, friend.Body, friend.Author).Should().Be(("Repentance", "Repent ye", "Ruth"));

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            var change = await server.Http.SendAsync(new HttpRequestMessage(method, $"/v1/shared/drafts/{slug}")
            {
                Content = JsonContent.Create(new DraftUpdate(1, "taken", null, "changed")),
            });
            change.IsSuccessStatusCode.Should().BeFalse($"{method} changes nothing through a link");
        }

        (await server.Http.GetAsync($"/v1/shared/drafts/{slug}/versions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.PatchAsJsonAsync($"/v1/me/drafts/{draft.Id}", new DraftUpdate(1, null, null, "x")))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await server.Http.GetAsync($"/v1/shared/drafts/{DraftEndpoints.NewShareSlug()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.GetAsync($"/v1/shared/drafts/{draft.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "the id is not a link");

        server.SignInAs(other);
        (await server.Http.GetAsync($"/v1/shared/drafts/{slug}")).StatusCode.Should().Be(HttpStatusCode.OK, "a friend signed in reads it too");
        (await server.Http.GetAsync($"/v1/me/drafts/{draft.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await server.Http.DeleteAsync($"/v1/me/drafts/{draft.Id}/share")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        server.SignInAs(reader);
        await server.Save(draft.Id, new DraftUpdate(1, null, null, "Repent ye, for the kingdom"));
        (await server.Http.GetFromJsonAsync<SharedDraftResponse>($"/v1/shared/drafts/{slug}"))!.Body
            .Should().Be("Repent ye, for the kingdom", "the link shows the draft as it is now");

        var withdrawn = await server.Http.DeleteAsync($"/v1/me/drafts/{draft.Id}/share");
        withdrawn.StatusCode.Should().Be(HttpStatusCode.OK);
        (await withdrawn.Content.ReadFromJsonAsync<DraftShareResponse>())!.ShareSlug.Should().BeNull();
        (await server.Http.GetAsync($"/v1/shared/drafts/{slug}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "a private draft's link is dead");

        var again = (await server.Share(draft.Id)).ShareSlug!;
        again.Should().NotBe(slug, "a draft made public again gets a new link");
        (await server.Http.GetAsync($"/v1/shared/drafts/{slug}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "the withdrawn link stays dead");
        (await server.Http.GetAsync($"/v1/shared/drafts/{again}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var cursor = (await server.Changes(0)).Drafts.Single().Revision;
        (await server.Http.DeleteAsync($"/v1/me/drafts/{draft.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await server.Http.GetAsync($"/v1/shared/drafts/{again}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "a removed draft has no link");
        (await server.Changes(cursor - 1)).Drafts.Single().Draft.Should().BeNull();
    }

    [Fact]
    public async Task SharingIsCarriedByTheChangeFeedToTheAuthorsOtherDevices()
    {
        var reader = await NewAccount();
        await using var server = await Start();
        server.SignInAs(reader);
        var draft = await server.Create(new DraftCreate("Repentance", null, "Repent ye"));
        var cursor = (await server.Changes(0)).Revision;

        var slug = (await server.Share(draft.Id)).ShareSlug;
        var shared = await server.Changes(cursor);
        shared.Drafts.Single().Draft!.ShareSlug.Should().Be(slug);
        shared.Drafts.Single().Draft!.ContentRevision.Should().Be(1, "sharing is not a save of the text");

        (await server.Http.DeleteAsync($"/v1/me/drafts/{draft.Id}/share")).EnsureSuccessStatusCode();
        (await server.Changes(shared.Revision)).Drafts.Single().Draft!.ShareSlug.Should().BeNull();
    }

    [Fact]
    public async Task TheChangeFeedCarriesADraftsSummaryAndItsRemovalWithoutWhatWasWritten()
    {
        var reader = await NewAccount();
        await using var server = await Start();
        server.SignInAs(reader);
        var cursor = (await server.Changes(0)).Revision;

        var draft = await server.Create(new DraftCreate("Repentance", "for Sunday", "Repent ye"));
        var made = await server.Changes(cursor);
        var change = made.Drafts.Single();
        change.Draft!.Title.Should().Be("Repentance");
        change.Draft.ContentRevision.Should().Be(1);
        change.Draft.VerseCount.Should().Be(0);
        cursor = made.Revision;

        await server.AddVerses(draft.Id, new DraftVersesAdd([Passage("genesis", 1, 1)], null));
        var gathered = (await server.Changes(cursor)).Drafts.Single();
        gathered.Revision.Should().BeGreaterThan(change.Revision);
        gathered.Draft!.VerseCount.Should().Be(1);
        gathered.Draft.ContentRevision.Should().Be(1, "a verse is not a save of the text");
        cursor = gathered.Revision;

        await server.Save(draft.Id, new DraftUpdate(1, null, null, "Repent ye, for the kingdom"));
        var saved = (await server.Changes(cursor)).Drafts.Single();
        saved.Draft!.ContentRevision.Should().Be(2);
        cursor = saved.Revision;

        (await server.Http.DeleteAsync($"/v1/me/drafts/{draft.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await server.Http.DeleteAsync($"/v1/me/drafts/{draft.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "a tombstone is not there to be removed");
        (await server.Http.GetFromJsonAsync<DraftsResponse>("/v1/me/drafts"))!.Items.Should().BeEmpty();

        var removed = (await server.Changes(cursor)).Drafts.Single();
        removed.Should().Match<DraftChange>(d => d.Id == draft.Id && d.DeletedAt != null && d.Draft == null);

        await using var db = NewContext();
        var tombstone = await db.Drafts.IgnoreQueryFilters().SingleAsync(d => d.Id == draft.Id);
        (tombstone.Title, tombstone.Note, tombstone.Body).Should().Be((string.Empty, (string?)null, string.Empty));
        (await db.DraftVerses.CountAsync(v => v.DraftId == draft.Id)).Should().Be(0);
        (await db.DraftVersions.CountAsync(v => v.DraftId == draft.Id)).Should().Be(0, "a removed draft's old text is not kept either");
    }

    /// <summary>Moves every version of the draft back by <paramref name="by"/>, as if it had been kept that long ago.</summary>
    private async Task Age(Guid draft, TimeSpan by)
    {
        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE draft_version SET started_at = started_at - {1}, at = at - {1} WHERE draft_id = {0}", draft, by);
    }

    /// <summary>The endpoints on a real server on a free port, against this class's two databases.</summary>
    private sealed class Server(WebApplication app) : IAsyncDisposable
    {
        public HttpClient Http { get; } = new() { BaseAddress = new Uri(app.Urls.First()) };

        public static async Task<Server> Start(string connectionString, WitnessDatabase corpus, TextEntry[] texts)
        {
            var builder = WebApplication.CreateSlimBuilder(["--urls=http://127.0.0.1:0"]);
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonSerializerContext.Default));
            builder.Services.AddDbContext<AccountsDbContext>(options => options.UseNpgsql(connectionString));
            builder.Services.AddScoped(_ => corpus.NewContext());
            builder.Services.AddSingleton<ICanonIndex>(new Canon(texts));
            builder.Services.AddAuthentication(TestAuthentication.Name)
                .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.Name, null);
            builder.Services.AddAuthorization();
            var app = builder.Build();

            app.UseAuthentication();
            app.UseAuthorization();
            var v1 = app.MapGroup("/v1");
            v1.MapDrafts();
            v1.MapChanges();

            await app.StartAsync();
            return new Server(app);
        }

        public void SignInAs(Guid account)
        {
            Http.DefaultRequestHeaders.Remove(TestAuthentication.Header);
            Http.DefaultRequestHeaders.Add(TestAuthentication.Header, account.ToString());
        }

        public void SignOut() => Http.DefaultRequestHeaders.Remove(TestAuthentication.Header);

        public async Task<DraftShareResponse> Share(Guid id)
        {
            var response = await Http.PostAsync($"/v1/me/drafts/{id}/share", null);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<DraftShareResponse>())!;
        }

        public async Task<DraftResponse> Create(DraftCreate create)
        {
            var response = await Http.PostAsJsonAsync("/v1/me/drafts", create);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<DraftResponse>())!;
        }

        public async Task<DraftResponse> Read(Guid id) => (await Http.GetFromJsonAsync<DraftResponse>($"/v1/me/drafts/{id}"))!;

        public async Task<DraftSummaryResponse> Save(Guid id, DraftUpdate update)
        {
            var response = await Http.PatchAsJsonAsync($"/v1/me/drafts/{id}", update);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<DraftSummaryResponse>())!;
        }

        public async Task<IReadOnlyList<DraftVerseResponse>> AddVerses(Guid id, DraftVersesAdd add)
        {
            var response = await Http.PostAsJsonAsync($"/v1/me/drafts/{id}/verses", add);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<DraftVersesResponse>())!.Items;
        }

        public async Task<IReadOnlyList<DraftVersionSummaryResponse>> Versions(Guid id) =>
            (await Http.GetFromJsonAsync<DraftVersionsResponse>($"/v1/me/drafts/{id}/versions"))!.Items;

        public async Task<DraftVersionResponse> Version(Guid id, Guid version) =>
            (await Http.GetFromJsonAsync<DraftVersionResponse>($"/v1/me/drafts/{id}/versions/{version}"))!;

        public async Task<ChangesResponse> Changes(long since)
        {
            var response = await Http.GetAsync($"/v1/me/changes?since={since}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<ChangesResponse>())!;
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class TestAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Name = "Test";

        public const string Header = "X-Test-Account";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers.TryGetValue(Header, out var account)
                ? AuthenticateResult.Success(new AuthenticationTicket(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, account.ToString())], Name)),
                    Name))
                : AuthenticateResult.NoResult());
    }

    private sealed class Canon(TextEntry[] entries) : ICanonIndex
    {
        public Task<TextEntry?> Text(string slug, CancellationToken cancellationToken) =>
            Task.FromResult(entries.FirstOrDefault(e => string.Equals(e.Slug, slug, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<TextEntry>> Texts(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TextEntry>>(entries);

        public Task<int> ChapterCount(int canonicalBook, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> ChapterCountAcross(IEnumerable<int> textIds, int canonicalBook, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<int> ChapterCountIn(int textId, int canonicalBook, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Forget()
        {
        }
    }
}
