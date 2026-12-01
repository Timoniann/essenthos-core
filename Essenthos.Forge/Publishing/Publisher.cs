using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Essenthos.Core.Configuration;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Loading.Encyclopedia;
using Essenthos.Core.Loading.Links.Evidentia;
using Essenthos.Core.Products;
using Essenthos.Core.Verification;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Essenthos.Core.Publishing;

/// <summary>
/// The corpus as an artefact: built here, dumped once, and restored whole on a server.
///
/// A release is a <c>pg_dump</c> of this machine's corpus with a <see cref="CorpusRelease"/> row inside
/// it. Publishing restores it into a database nothing reads — <c>&lt;name&gt;_incoming</c> — runs the
/// same gate <c>forge verify</c> runs, against that copy, on that machine, and only then renames it
/// into place. Where the target has room, the previous release stays beside it as the rollback, which is
/// a rename and a restart; where it has room for one copy (<see cref="ReleaseTarget.Copies"/>), the live
/// corpus is dropped behind a maintenance page and the release restored in its place, and a rollback is
/// publishing the earlier release again.
///
/// A target with <see cref="ReleaseTarget.ByDifference"/> is sent only the rows that changed since the
/// release held by the copy it keeps beside the live one (<see cref="ReleaseDifference"/>): the copy is
/// patched inside one transaction that sums every table it changed against the release before it commits,
/// checked like a restored one, and swapped in. Since the corpus is built from files with stable keys a
/// day's difference is a small part of the 22 GB a restore writes; where there is no such copy, no
/// difference can be made or applying it fails, the release is restored whole.
///
/// Nothing here builds anything on a target, opens a writable corpus connection as the API's role,
/// or dumps a second time for production: production is only offered a release its <c>After</c>
/// target has already accepted, byte for byte, which the SHA-256 in the release's record checks.
/// </summary>
internal sealed class Publisher(
    AppDbContext db,
    CorpusCheck check,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILoggerFactory loggers,
    ILogger<Publisher> logger)
{
    private static readonly JsonSerializerOptions RecordJson = new() { WriteIndented = true };

    /// <summary>
    /// What the build keeps and a release leaves out, because no reader asks it: <c>link_claim</c>, whose answers the
    /// readers get from each link's set of methods and each source's count of claims, and the unique constraint that
    /// refuses a second link over the same words, which guards the build's writes and is never read. A served copy is
    /// checked without them (<see cref="CorpusCheck"/>, <c>served</c>).
    /// </summary>
    public static readonly (IReadOnlyList<string> Tables, IReadOnlyList<string> Constraints) LeftOut =
        (["link_claim"], ["ix_link_from_text_id_to_text_id_fingerprint"]);

    private string Releases => configuration["Publish:ReleasesPath"] is { Length: > 0 } configured
        ? configured
        : Path.Combine(Repository, ".releases");

    /// <summary>
    /// What the owner decided that a rebuild of the corpus would not find: his files not committed,
    /// his changes waiting on a step that has not run since, and EVIDENTIA verdicts the ledger does
    /// not hold. Each is a sentence saying what to do.
    /// </summary>
    internal async Task<IReadOnlyList<string>> Unrecorded(CancellationToken cancellationToken)
    {
        var unrecorded = new List<string>();
        if (Directory.Exists(Path.Combine(Repository, ".git")) || File.Exists(Path.Combine(Repository, ".git")))
        {
            var changed = await Shell.Run("git",
                ["-C", Repository, "status", "--porcelain", "--untracked-files=all", "--", .. OwnerChanges.Tracked], cancellationToken);
            if (changed.Length > 0)
            {
                // Two status letters and the path; the output comes trimmed, so the first line may have lost a leading space.
                var files = changed.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[2..].Trim()).ToList();
                unrecorded.Add($"{files.Count} of the owner's files are not committed ({string.Join(", ", files.Take(5))}"
                               + (files.Count > 5 ? ", …" : string.Empty) + "); commit them in the checkout at " + Repository);
            }
        }
        else
        {
            logger.LogWarning("{Repository} is not a git checkout, so whether the owner's files are committed cannot be told", Repository);
        }

        foreach (var (step, count) in OwnerChanges.Waiting(Path.Combine(Resources, OwnerChanges.DefaultPath)).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            unrecorded.Add($"{count} of the owner's changes wait on {step}; run it, then append an {OwnerChanges.Apply} line for {step} to {OwnerChanges.FileName}");
        }

        unrecorded.AddRange(await EvidentiaLedger.Unrecorded(db, Resources, cancellationToken));
        return unrecorded;
    }

    private string Resources => ResourcePaths.Read(configuration, environment.ContentRootPath);

    /// <summary>The checkout root: the folder that holds Resources/.</summary>
    private string Repository => Path.GetDirectoryName(Resources)!;

    private string SourceContainer => configuration["Publish:SourceContainer"] is { Length: > 0 } container
        ? container
        : "essenthos-core-db-1";

    /// <summary>
    /// Verifies this machine's corpus, labels it, dumps it, and removes the label again, so the label
    /// travels in the dump and the working database stays a working database.
    /// </summary>
    /// <param name="dryRun">Check what can be checked without measuring or dumping, say what would follow, and change nothing.</param>
    /// <param name="allowUnrecorded">Release although some of the owner's decisions are not yet committed, applied or in the ledger.</param>
    /// <param name="keepCopy">Keep the published copy a release with withdrawn texts is made from, for reading, rather than drop it.</param>
    public async Task<int> Release(
        bool allowDirty, CancellationToken cancellationToken, bool dryRun = false, bool allowUnrecorded = false, bool keepCopy = false)
    {
        var version = ForgeVersion();
        if (version.EndsWith("-dirty", StringComparison.Ordinal) && !allowDirty)
        {
            logger.LogError(
                "This Forge was built from a tree with uncommitted changes ({Version}), so the release could " +
                "not name the code that made it. Commit first, or pass --allow-dirty and accept the label " +
                "saying so", version);
            return 1;
        }

        if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList() is { Count: > 0 } pending)
        {
            logger.LogError(
                "The corpus is missing {Count} migrations ({First} first). A release carries its schema, so it " +
                "would carry the wrong one", pending.Count, pending[0]);
            return 1;
        }

        if ((await Unreleasable(db, cancellationToken)).Except(WithdrawnTexts.Slugs).ToList() is { Count: > 0 } withheld)
        {
            logger.LogError(
                "The corpus holds {Texts}, which may not be redistributed or say nothing about it, and a release " +
                "copies every text to a public server. Remove them from this database, or record the licence " +
                "that permits it, and release again", string.Join(", ", withheld));
            return 1;
        }

        if (await Unrecorded(cancellationToken) is { Count: > 0 } unrecorded)
        {
            if (!allowUnrecorded)
            {
                logger.LogError(
                    "A release carries every decision the owner has made, and these are not yet where a rebuild finds them: {Unrecorded}. " +
                    "Do what each says and release again, or pass --allow-unrecorded and accept a release without them",
                    string.Join("; ", unrecorded));
                return 1;
            }

            logger.LogWarning("Released although the owner's decisions are not all recorded: {Unrecorded}", string.Join("; ", unrecorded));
        }

        var withdrawn = await Withdrawn(db, cancellationToken);
        var source = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Database!;
        if (dryRun)
        {
            if (withdrawn.Count > 0)
            {
                logger.LogInformation(
                    "Dry run: the corpus holds {Withdrawn}, withdrawn from publication, so the release would be made from {Copy}: {Source} copied " +
                    "into it, those texts removed with everything that names them, the records' spellings, cards, context, the release's facts " +
                    "and every page document made again without them, and every table read for their slugs",
                    string.Join(", ", withdrawn), PublishedCopy.NameFor(source), source);
            }

            logger.LogInformation(
                "Dry run: would measure the corpus against the gate (about two minutes), then dump {Database} as release " +
                "{Name} into {Folder} with the label of {Version}. Nothing was measured, labelled or dumped",
                withdrawn.Count > 0 ? PublishedCopy.NameFor(source) : source,
                Directory.Exists(Releases) ? NextName() : $"{DateTimeOffset.UtcNow:yyyyMMdd}a", Releases, version);
            return 0;
        }

        if (withdrawn.Count == 0)
        {
            return await Released(db, check, version, cancellationToken);
        }

        await using var copy = new PublishedCopy(db.Database.GetConnectionString()!, SourceContainer, configuration, environment, loggers);
        try
        {
            await copy.Make(cancellationToken);
            logger.LogInformation("{Withdrawal}", await copy.Withdraw(withdrawn, cancellationToken));
            await copy.Recount(new ProductStore(Resources), cancellationToken);
            using var scope = copy.Services.CreateScope();
            return await Released(
                scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<CorpusCheck>(), version,
                cancellationToken, () => copy.Survivors(WithdrawnTexts.Slugs, cancellationToken));
        }
        finally
        {
            if (keepCopy)
            {
                logger.LogWarning("{Copy} is kept for reading (--keep-copy); drop it when done", copy.Name);
            }
            else
            {
                await copy.Drop(CancellationToken.None);
            }
        }
    }

    /// <summary>The texts this corpus holds that are withdrawn from publication (<see cref="WithdrawnTexts"/>), in order.</summary>
    internal static async Task<List<string>> Withdrawn(AppDbContext db, CancellationToken cancellationToken)
    {
        var slugs = WithdrawnTexts.Slugs.ToArray();
        return await db.Texts.Where(t => slugs.Contains(t.Slug)).OrderBy(t => t.Slug).Select(t => t.Slug).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The release itself, of the corpus <paramref name="released"/> reads: measured against the gate, the measurement stored,
    /// labelled, dumped, the label taken out again. <paramref name="clean"/>, where given, says where the corpus still names
    /// a withdrawn text, and anything it names stops the release before the dump.
    /// </summary>
    private async Task<int> Released(
        AppDbContext released, CorpusCheck measuring, string version, CancellationToken cancellationToken,
        Func<Task<IReadOnlyList<string>>>? clean = null)
    {
        var connection = new NpgsqlConnectionStringBuilder(released.Database.GetConnectionString());
        logger.LogInformation("Measuring {Database} before anything is dumped", connection.Database);
        var measures = await measuring.Measure(cancellationToken);
        if (!CorpusGate.Pass(measures, CorpusCheck.RenderedFloor, logger))
        {
            logger.LogError("Nothing was released: a corpus that fails the gate here fails it everywhere");
            return 1;
        }

        // Stored, so the dump carries the measurement it was released on and the server's /v1/health
        // reports it without measuring anything.
        await measuring.Record(measures, cancellationToken);

        if (clean is not null && await clean() is { Count: > 0 } survivors)
        {
            logger.LogError("Nothing was released: {Database} still names a withdrawn text in {Survivors}", connection.Database, string.Join("; ", survivors));
            return 1;
        }

        Directory.CreateDirectory(Releases);
        var name = NextName();

        var release = new CorpusRelease
        {
            Name = name,
            BuiltAt = DateTimeOffset.UtcNow,
            ManifestSha = ManifestSha(),
            MigrationHead = (await released.Database.GetAppliedMigrationsAsync(cancellationToken)).Last(),
            ForgeVersion = version,
            OriginalWords = await released.Words.CountAsync(w => w.Text!.Kind != TextKind.Translation, cancellationToken),
            Translations = await released.Texts.CountAsync(t => t.Kind == TextKind.Translation, cancellationToken),
            StrongEntries = await released.StrongEntries.CountAsync(cancellationToken),
            People = await released.Entities.CountAsync(e => e.Kind == EntityKind.Person, cancellationToken),
            Places = await released.Entities.CountAsync(e => e.Kind == EntityKind.Place, cancellationToken),
            Peoples = await released.Entities.CountAsync(e => e.Kind == EntityKind.People, cancellationToken),
        };

        var dump = Path.Combine(Releases, $"{name}.dump");
        var dumped = $"{dump}.whole";
        var inContainer = $"/tmp/{name}.dump";
        released.CorpusReleases.Add(release);
        await released.SaveChangesAsync(cancellationToken);
        try
        {
            logger.LogInformation("Dumping {Database} as release {Name}", connection.Database, name);
            var started = DateTimeOffset.UtcNow;
            // EVIDENTIA's ledger stays here, where the load replays it: the tables go, empty, and nothing served reads them.
            await Shell.Run("docker",
                ["exec", SourceContainer, "pg_dump", "-U", connection.Username!, "-Fc", "-Z6",
                 "--exclude-table-data=evidentia_*", .. LeftOut.Tables.Select(table => $"--exclude-table=public.{table}"),
                 "-f", inContainer, connection.Database!], cancellationToken);
            await Shell.Run("docker", ["cp", $"{SourceContainer}:{inContainer}", dumped], cancellationToken);
            logger.LogInformation("Dumped in {Seconds:F0} s", (DateTimeOffset.UtcNow - started).TotalSeconds);
        }
        finally
        {
            await released.CorpusReleases.Where(r => r.Id == release.Id).ExecuteDeleteAsync(CancellationToken.None);
            await Shell.Run("docker", ["exec", SourceContainer, "rm", "-f", inContainer], CancellationToken.None);
        }

        // pg_dump can leave out a table but not one constraint of a table it dumps, so the archive is written again without it.
        var omitted = DumpArchive.Omit(dumped, dump, entry => entry.Kind == "CONSTRAINT" && entry.Schema == "public"
            && LeftOut.Constraints.Any(constraint => entry.Name.EndsWith($" {constraint}", StringComparison.Ordinal)));
        File.Delete(dumped);
        if (omitted.Count != LeftOut.Constraints.Count)
        {
            logger.LogError("Release {Name} was to leave out {Expected} but its dump held {Found}; nothing was released",
                name, string.Join(", ", LeftOut.Constraints), omitted.Count == 0 ? "none of them" : string.Join(", ", omitted));
            File.Delete(dump);
            return 1;
        }

        logger.LogInformation("Left out of the release: the table {Tables} and the constraint {Constraints}",
            string.Join(", ", LeftOut.Tables), string.Join(", ", omitted));

        var record = new ReleaseRecord(
            name, release.BuiltAt, release.ForgeVersion, release.ManifestSha, release.MigrationHead,
            await Sha256(dump, cancellationToken), new FileInfo(dump).Length,
            measures.Rendered, measures.Broken);
        await File.WriteAllTextAsync(
            Path.Combine(Releases, $"{name}.json"), JsonSerializer.Serialize(record, RecordJson), cancellationToken);

        logger.LogInformation(
            "Release {Name}: {Bytes:N0} bytes, sha256 {Sha}, from {Version}. Publish it with `forge publish --to <target>`",
            name, record.Bytes, record.Sha256[..16], version);
        return 0;
    }

    /// <param name="dryRun">
    /// Read the target and the release, apply the same refusals a publication would, say every step that
    /// would follow, and touch nothing — no ssh, no upload, no database.
    /// </param>
    /// <param name="everyTable">Applying a difference, sum every table against the release, not only the ones it changes.</param>
    /// <param name="copyServed">
    /// Publishing by difference to a target that keeps no copy beside its live corpus, make one from the live corpus
    /// (a template copy, for which the API is stopped while it lasts) rather than restore the release whole.
    /// </param>
    public async Task<int> Publish(
        string targetName, string? releaseName, bool withoutRehearsal, CancellationToken cancellationToken, bool dryRun = false,
        bool everyTable = false, bool copyServed = false)
    {
        var target = ReleaseTarget.Read(configuration, targetName, Repository);
        var host = new TargetHost(target);
        var record = ReadRecord(releaseName);
        var dump = Path.Combine(Releases, $"{record.Name}.dump");

        if (dryRun)
        {
            return DescribePublication(target, record, dump, withoutRehearsal);
        }

        if (await Sha256(dump, cancellationToken) != record.Sha256)
        {
            logger.LogError("{Dump} is not the file release {Name} recorded. Nothing was published", dump, record.Name);
            return 1;
        }

        if (Unaccepted(target, record.Name) is { } after)
        {
            if (!withoutRehearsal)
            {
                logger.LogError(
                    "Release {Name} has not been published to {After}, and {Target} only takes releases {After} " +
                    "has accepted. {Rehearse}, or pass --without-rehearsal and own that",
                    record.Name, after, target.Name, after, HowToAccept(after, record.Name));
                return 1;
            }

            logger.LogWarning("Publishing {Name} to {Target} without it having been to {After}", record.Name, target.Name, after);
        }

        var started = DateTimeOffset.UtcNow;
        var inContainer = $"/releases/{record.Name}.dump";

        var difference = target.ByDifference ? await DifferenceFor(host, record, copyServed, cancellationToken) : null;
        if (difference?.Record is { } patch)
        {
            if (!await Send(host, Path.Combine(Releases, patch.File), patch.Sha256, patch.Bytes, cancellationToken))
            {
                return 1;
            }
        }
        else if (difference is null && !await Send(host, dump, record.Sha256, record.Bytes, cancellationToken))
        {
            return 1;
        }

        var sending = DateTimeOffset.UtcNow;
        var pictures = await SendImages(host, cancellationToken);

        if (!await SendDownloads(host, null, cancellationToken))
        {
            return 1;
        }

        if (await host.Sql("postgres", $"SELECT 1 FROM pg_roles WHERE rolname = {TargetHost.Literal(target.Reader)}", cancellationToken) != "1")
        {
            logger.LogError("{Target} has no role {Reader}; the server's database was not initialised", target.Name, target.Reader);
            return 1;
        }

        logger.LogInformation("Pictures and downloads sent in {Seconds:F0} s", (DateTimeOffset.UtcNow - sending).TotalSeconds);
        var served = Ledger(target.Name).LastOrDefault().Release;
        // The owner's choice (2026-10-30): a release the target's rehearsal already took has been through the
        // gate on these same bytes there, so the target does not measure it again behind its updating page.
        rehearsedOn = target.After is { } rehearsal && PublishedTo(record.Name).Contains(rehearsal) ? rehearsal : null;
        var uploaded = $"{record.Name}{ReleaseUploads.Extension}";
        bool placed;
        var outcome = difference is null
            ? Patched.Unapplied
            : await PlaceByDifference(host, record, difference, pictures, everyTable, cancellationToken);
        if (outcome == Patched.Placed)
        {
            placed = true;
            uploaded = difference!.Record?.File ?? uploaded;
        }
        else if (outcome == Patched.Refused)
        {
            return 1;
        }
        else
        {
            if (difference is not null)
            {
                logger.LogWarning("Publishing {Name} to {Target} whole instead", record.Name, target.Name);
                if (!await Send(host, dump, record.Sha256, record.Bytes, cancellationToken))
                {
                    return 1;
                }
            }

            placed = target.Copies == 1
                ? await ReplaceInPlace(host, record, inContainer, pictures, served, cancellationToken)
                : await SwapBeside(host, record, inContainer, pictures, DateTimeOffset.UtcNow, cancellationToken);
        }

        if (!placed)
        {
            return 1;
        }

        await File.AppendAllTextAsync(
            Path.Combine(Releases, $"{record.Name}.published"),
            $"{target.Name}\t{DateTimeOffset.UtcNow:O}\n", cancellationToken);

        await RemoveOldUploads(host, record.Name, uploaded, cancellationToken);

        if (target.ByDifference && !target.KeepsPrevious
            && await ReleaseName(host, target.Previous, cancellationToken) is { } kept)
        {
            logger.LogInformation(
                "{Target} serves release {Name}; {Previous} keeps {Kept} for the next difference, and publishing {Kept} again " +
                "(`forge rollback --to {Target}`) is only a swap. {Seconds:F0} s in all",
                target.Name, record.Name, target.Previous, kept, kept, target.Name, (DateTimeOffset.UtcNow - started).TotalSeconds);
        }
        else if (target.KeepsPrevious)
        {
            logger.LogInformation(
                "{Target} serves release {Name}; the one before it is {Previous}, and `forge rollback --to {Target}` " +
                "puts it back. {Seconds:F0} s in all",
                target.Name, record.Name, target.Previous, target.Name, (DateTimeOffset.UtcNow - started).TotalSeconds);
        }
        else
        {
            logger.LogInformation(
                "{Target} serves release {Name} and keeps no copy of the one before it{Served}; `forge rollback --to {Target}` " +
                "publishes that again from this machine. {Seconds:F0} s in all",
                target.Name, record.Name, served is null || served == record.Name ? string.Empty : $" ({served})", target.Name,
                (DateTimeOffset.UtcNow - started).TotalSeconds);
        }

        return 0;
    }

    /// <summary>
    /// Puts a file into the target's releases folder unless it is there already with the same SHA-256,
    /// which is what makes an interrupted publication resumable, and checks what arrived.
    /// </summary>
    private async Task<bool> Send(TargetHost host, string file, string sha, long bytes, CancellationToken cancellationToken)
    {
        var inContainer = $"/releases/{Path.GetFileName(file)}";
        if (await RemoteSha(host, inContainer, cancellationToken) == sha)
        {
            logger.LogInformation("{File} is on {Target} already", Path.GetFileName(file), host.Target.Name);
            return true;
        }

        logger.LogInformation("Uploading {File}, {Bytes:N0} bytes, to {Target}", Path.GetFileName(file), bytes, host.Target.Name);
        var started = DateTimeOffset.UtcNow;
        await host.Upload(file, cancellationToken);
        if (await RemoteSha(host, inContainer, cancellationToken) is var arrived && arrived != sha)
        {
            logger.LogError("The upload arrived as {Arrived}, not {Expected}. Nothing was restored", arrived, sha);
            return false;
        }

        logger.LogInformation("Uploaded in {Seconds:F0} s", (DateTimeOffset.UtcNow - started).TotalSeconds);
        return true;
    }

    /// <summary>
    /// What publishing by difference needs, or null, said why, when the release is to be restored whole:
    /// the copy kept beside the live corpus, the release it holds, and the difference from that release to
    /// this one, found among the releases here or made from their two dumps. A copy that already holds the
    /// release needs no difference at all, which is what a rollback finds.
    /// </summary>
    private async Task<DifferencePlan?> DifferenceFor(TargetHost host, ReleaseRecord record, bool copyServed, CancellationToken cancellationToken)
    {
        var target = host.Target;
        var kept = await host.DatabaseExists(target.Previous, cancellationToken);
        if (!kept && copyServed && await ReleaseName(host, target.Database, cancellationToken) is { } served && served != record.Name)
        {
            if (await Usable(served, record, cancellationToken) is not { } fromServed)
            {
                return null;
            }

            logger.LogInformation(
                "{Target} keeps no copy beside its live corpus, so one is copied from it ({Served}) with the API stopped, and the difference to {Name} " +
                "applied to the copy: {Bytes:N0} bytes ({Share:P1} of the dump), {Changed} tables changed",
                target.Name, served, record.Name, fromServed.Bytes, (double)fromServed.Bytes / record.Bytes, fromServed.Changed.Count);
            return new DifferencePlan(served, fromServed, CopyServed: true);
        }

        if (!kept)
        {
            logger.LogInformation(
                "{Target} keeps no copy beside its live corpus ({Previous}) for a difference to be applied to, so {Name} is restored whole; " +
                "the copy it replaces is kept for the next publication", target.Name, target.Previous, record.Name);
            return null;
        }

        var held = await ReleaseName(host, target.Previous, cancellationToken);
        if (held is null)
        {
            logger.LogInformation("{Previous} on {Target} says it is no release, so {Name} is restored whole", target.Previous, target.Name, record.Name);
            return null;
        }

        if (held == record.Name)
        {
            logger.LogInformation("{Previous} on {Target} holds {Name} already: nothing to send but the swap", target.Previous, target.Name, record.Name);
            return new DifferencePlan(held, null);
        }

        if (await Usable(held, record, cancellationToken) is not { } difference)
        {
            return null;
        }

        logger.LogInformation(
            "{Previous} on {Target} holds {Base}: sending the difference to {Name}, {Bytes:N0} bytes ({Share:P1} of the dump), {Changed} tables changed",
            target.Previous, target.Name, held, record.Name, difference.Bytes, (double)difference.Bytes / record.Bytes, difference.Changed.Count);
        return new DifferencePlan(held, difference);
    }

    /// <summary>The difference from <paramref name="from"/> to the release, unless there is none or restoring the dump costs less.</summary>
    private async Task<DifferenceRecord?> Usable(string from, ReleaseRecord record, CancellationToken cancellationToken)
    {
        var difference = await Difference(from, record.Name, cancellationToken);
        if (difference is not null && difference.Bytes > record.Bytes * ReleaseDifference.LargestShare)
        {
            logger.LogInformation(
                "The difference from {Base} to {Name} is {Bytes:N0} bytes, {Share:P0} of the release's dump, so restoring the dump costs less",
                from, record.Name, difference.Bytes, (double)difference.Bytes / record.Bytes);
            return null;
        }

        return difference;
    }

    /// <summary>
    /// The difference from <paramref name="from"/> to <paramref name="release"/>: the one already made here
    /// when its file is whole, otherwise made now from the two dumps. Null, said why, when neither can be.
    /// </summary>
    private async Task<DifferenceRecord?> Difference(string from, string release, CancellationToken cancellationToken)
    {
        if (ReleaseDifference.Read(Releases, release, from) is { } made
            && File.Exists(Path.Combine(Releases, made.File))
            && new FileInfo(Path.Combine(Releases, made.File)).Length == made.Bytes
            && await Sha256(Path.Combine(Releases, made.File), cancellationToken) == made.Sha256)
        {
            return made;
        }

        foreach (var name in new[] { from, release })
        {
            if (!File.Exists(Path.Combine(Releases, $"{name}.dump")))
            {
                logger.LogInformation("{Folder} has no dump of {Name}, so no difference from {From} to {Release} can be made", Releases, name, from, release);
                return null;
            }
        }

        try
        {
            return await new ReleaseDifference(loggers.CreateLogger<ReleaseDifference>())
                .Make(Releases, from, release, DifferenceParallelism, cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            logger.LogWarning("No difference from {From} to {Release} could be made, so it is published whole: {Message}", from, release, exception.Message);
            return null;
        }
    }

    /// <summary>How many tables a difference compares at once; each runs two pg_restore and holds both sides' hashes.</summary>
    private int DifferenceParallelism => configuration.GetValue("Publish:DifferenceParallel", 6);

    /// <summary>
    /// <c>forge difference</c>: makes the difference from one release to another here, ahead of a publication
    /// that would otherwise make it as it starts.
    /// </summary>
    public async Task<int> MakeDifference(string from, string? releaseName, CancellationToken cancellationToken)
    {
        var record = ReadRecord(releaseName);
        if (from == record.Name)
        {
            logger.LogError("A release has no difference from itself");
            return 1;
        }

        return await Difference(from, record.Name, cancellationToken) is null ? 1 : 0;
    }

    /// <summary>
    /// The copy kept beside the live corpus becomes the incoming one, the difference is applied to it in its
    /// one transaction, the tables it changed are vacuumed and analysed, and the copy is checked as a restored
    /// one would be and swapped in, the live one taking its place as the copy kept for next time.
    /// <see cref="Patched.Unapplied"/> when the difference did not apply, which leaves the copy as it was and
    /// the live corpus untouched, so the caller restores the release whole; <see cref="Patched.Refused"/> when
    /// the release itself fails a check, which a whole restore would fail the same way.
    /// </summary>
    private async Task<Patched> PlaceByDifference(
        TargetHost host, ReleaseRecord record, DifferencePlan plan, IReadOnlyDictionary<string, string> pictures, bool everyTable,
        CancellationToken cancellationToken)
    {
        var target = host.Target;
        await Drop(host, [target.Incoming, target.Retired], cancellationToken);
        var started = DateTimeOffset.UtcNow;
        if (plan.CopyServed)
        {
            await WithApiStopped(host, async () =>
            {
                await Disconnect(host, target.Database, cancellationToken);
                try
                {
                    await host.Sql("postgres",
                        $"CREATE DATABASE {TargetHost.Identifier(target.Incoming)} TEMPLATE {TargetHost.Identifier(target.Database)} STRATEGY FILE_COPY",
                        cancellationToken);
                }
                finally
                {
                    await host.Sql("postgres", $"ALTER DATABASE {TargetHost.Identifier(target.Database)} WITH ALLOW_CONNECTIONS true", CancellationToken.None);
                }
            }, cancellationToken);
            logger.LogInformation("{Database} copied into {Incoming} in {Seconds:F0} s", target.Database, target.Incoming, (DateTimeOffset.UtcNow - started).TotalSeconds);
            started = DateTimeOffset.UtcNow;
        }
        else
        {
            await Rename(host, target.Previous, target.Incoming, cancellationToken);
        }

        if (plan.Record is { } difference)
        {
            logger.LogInformation("Applying the difference from {Base} to {Name} to {Incoming}, which nothing reads{Every}",
                plan.Base, record.Name, target.Incoming, everyTable ? ", summing every table" : "");
            bool applied;
            try
            {
                applied = await host.ApplyDifference(difference.File, target.Incoming, everyTable, cancellationToken);
            }
            catch (InvalidOperationException exception)
            {
                logger.LogWarning("The difference did not apply, and {Incoming} is still {Base}: {Message}",
                    target.Incoming, plan.Base, exception.Message.Split('\n', 2).Last().Trim());
                applied = false;
            }

            var holds = await ReleaseName(host, target.Incoming, cancellationToken);
            if (!applied || holds != record.Name)
            {
                if (applied)
                {
                    logger.LogWarning("The difference ran but {Incoming} says it is {Holds}, not {Name}", target.Incoming, holds ?? "no release", record.Name);
                }

                await Rename(host, target.Incoming, target.Previous, cancellationToken);
                return Patched.Unapplied;
            }

            logger.LogInformation("Applied in {Seconds:F0} s; every changed table sums to the release's", (DateTimeOffset.UtcNow - started).TotalSeconds);
            var tables = string.Join(", ", difference.Changed.Select(table => $"public.{TargetHost.Identifier(table.Table)}"));
            if (tables.Length > 0)
            {
                var vacuuming = DateTimeOffset.UtcNow;
                await host.Sql(target.Incoming, $"VACUUM (ANALYZE) {tables}", cancellationToken);
                logger.LogInformation("The {Count} changed tables vacuumed and analysed in {Seconds:F0} s",
                    difference.Changed.Count, (DateTimeOffset.UtcNow - vacuuming).TotalSeconds);
            }
        }

        if (!await Check(host, record, pictures, cancellationToken))
        {
            await Rename(host, target.Incoming, target.Previous, cancellationToken);
            logger.LogError("The live corpus of {Target} is untouched; {Previous} now holds {Name}", target.Name, target.Previous, record.Name);
            return Patched.Refused;
        }

        await Grant(host, cancellationToken);
        await WithApiStopped(host, () => Swap(host, cancellationToken), cancellationToken);
        logger.LogInformation("{Target} serves {Name}, patched from {Base} in {Seconds:F0} s; {Previous} keeps the release it replaced for the next difference",
            target.Name, record.Name, plan.Base, (DateTimeOffset.UtcNow - started).TotalSeconds, target.Previous);
        return Patched.Placed;
    }

    /// <summary>A database renamed, with whoever is connected to it put out first.</summary>
    private static async Task Rename(TargetHost host, string from, string to, CancellationToken cancellationToken)
    {
        await Disconnect(host, from, cancellationToken);
        await host.Sql("postgres",
            [$"ALTER DATABASE {TargetHost.Identifier(from)} RENAME TO {TargetHost.Identifier(to)}",
             $"ALTER DATABASE {TargetHost.Identifier(to)} WITH ALLOW_CONNECTIONS true"],
            cancellationToken);
    }

    /// <summary>How a publication by difference ended.</summary>
    private enum Patched
    {
        Placed,
        Refused,
        Unapplied,
    }

    /// <param name="Base">The release the copy beside the live corpus holds.</param>
    /// <param name="Record">The difference from it, or null when the copy holds the release already.</param>
    /// <param name="CopyServed">There is no such copy yet: it is made from the live corpus, which holds <paramref name="Base"/>.</param>
    private sealed record DifferencePlan(string Base, DifferenceRecord? Record, bool CopyServed = false);

    /// <summary>
    /// Once <paramref name="published"/> is live, the dumps in the target's releases folder that neither
    /// it nor a rollback needs are deleted, by the rule in <see cref="ReleaseUploads"/>, and every file is
    /// named with what happened to it. The publication has succeeded by then, so a failure here is said
    /// and leaves the folder as it was found, but does not fail it.
    /// </summary>
    private async Task RemoveOldUploads(TargetHost host, string published, string uploaded, CancellationToken cancellationToken)
    {
        var target = host.Target;
        try
        {
            var files = await host.Releases(cancellationToken);
            var serving = await ReleaseName(host, target.Database, cancellationToken);
            var previous = ReleaseUploads.Previous(Ledger(target.Name), published);
            var previousOnTarget = target.KeepsPrevious ? await ReleaseName(host, target.Previous, cancellationToken) : null;
            var plan = ReleaseUploads.Choose(files.Keys, published, serving, previous, target.KeepsPrevious, previousOnTarget, uploaded);
            if (plan.Refusal is { } refusal)
            {
                logger.LogWarning("Nothing was removed from {Folder} on {Target}, which holds {Count} files, {Bytes:N0} bytes: {Refusal}",
                    host.ReleasesFolder, target.Name, files.Count, files.Values.Sum(), refusal);
                return;
            }

            foreach (var kept in plan.Keep)
            {
                logger.LogInformation("Kept {File} ({Bytes:N0} bytes) in {Folder} on {Target}: {Why}",
                    kept.File, files[kept.File], host.ReleasesFolder, target.Name, kept.Why);
            }

            foreach (var file in plan.Untouched)
            {
                logger.LogInformation("Left {File} in {Folder} on {Target} as it is: not a release dump", file, host.ReleasesFolder, target.Name);
            }

            if (!files.ContainsKey(plan.Previous + ReleaseUploads.Extension))
            {
                logger.LogInformation("{Folder} on {Target} has no dump of {Previous}, served before; a rollback uploads it again",
                    host.ReleasesFolder, target.Name, plan.Previous);
            }

            if (plan.Remove.Count == 0)
            {
                logger.LogInformation("No older upload to remove from {Folder} on {Target}", host.ReleasesFolder, target.Name);
                return;
            }

            await host.RemoveReleases(plan.Remove, cancellationToken);
            logger.LogInformation("Removed {Count} older uploads, {Bytes:N0} bytes, from {Folder} on {Target}: {Files}",
                plan.Remove.Count, plan.Remove.Sum(file => files[file]), host.ReleasesFolder, target.Name, string.Join(", ", plan.Remove));
        }
        catch (InvalidOperationException exception)
        {
            logger.LogWarning("The older uploads in {Folder} on {Target} were not removed, and the publication stands: {Message}",
                host.ReleasesFolder, target.Name, exception.Message);
        }
    }

    /// <summary>The release a corpus database says it is; null where it is absent or says none.</summary>
    private static async Task<string?> ReleaseName(TargetHost host, string database, CancellationToken cancellationToken) =>
        await host.DatabaseExists(database, cancellationToken)
        && await host.Sql(database, "SELECT name FROM corpus_release", cancellationToken) is { Length: > 0 } name
            ? name
            : null;

    /// <summary>
    /// A target with room for an incoming copy beside the live one: restored and checked there, then
    /// renamed into place in the second or two the API is stopped. A target that keeps two copies drops
    /// the one it replaced afterwards, and any previous one before it restores.
    /// </summary>
    /// <summary>The rehearsal that already took the release being published, when there is one.</summary>
    private string? rehearsedOn;

    private async Task<bool> SwapBeside(
        TargetHost host, ReleaseRecord record, string inContainer, IReadOnlyDictionary<string, string> pictures,
        DateTimeOffset started, CancellationToken cancellationToken)
    {
        var target = host.Target;
        if (!target.KeepsPrevious)
        {
            await Drop(host, [target.Previous, target.Retired], cancellationToken);
        }

        if (!await RestoreAndCheck(host, record, inContainer, pictures, started, cancellationToken))
        {
            logger.LogError("The live corpus of {Target} is untouched", target.Name);
            return false;
        }

        await Grant(host, cancellationToken);
        await WithApiStopped(host, () => Swap(host, cancellationToken), cancellationToken);
        if (!target.KeepsPrevious && !target.ByDifference)
        {
            await Drop(host, [target.Previous], cancellationToken);
        }

        return true;
    }

    /// <summary>
    /// A target with room for one corpus: the release is already uploaded while the site still serves;
    /// then the maintenance page goes up, the API stops, the live corpus is dropped, and the release is
    /// restored, checked as on any target, and renamed into place, and only then does the API start
    /// and the page come down. A failure before the drop puts the site back as it was. A failure after
    /// it leaves the page up and the API stopped, because there is no corpus to serve, and says which
    /// publication brings it back.
    /// </summary>
    /// <param name="served">The release this machine last published to the target, which is what it is serving now.</param>
    private async Task<bool> ReplaceInPlace(
        TargetHost host, ReleaseRecord record, string inContainer, IReadOnlyDictionary<string, string> pictures,
        string? served, CancellationToken cancellationToken)
    {
        var target = host.Target;
        logger.LogInformation(
            "{Target} keeps one corpus copy: its maintenance page goes up now and comes down once {Name} is in place",
            target.Name, record.Name);
        await host.Maintenance(true, cancellationToken);
        var down = DateTimeOffset.UtcNow;
        var stopped = await StopApi(host, cancellationToken);
        var dropped = false;
        var placed = false;
        try
        {
            await Drop(host, [target.Incoming, target.Previous, target.Retired], cancellationToken);
            dropped = true;
            logger.LogInformation("Dropping {Database} to make room for {Name}", target.Database, record.Name);
            await Drop(host, [target.Database], cancellationToken);

            if (!await RestoreAndCheck(host, record, inContainer, pictures, down, cancellationToken))
            {
                return false;
            }

            await Grant(host, cancellationToken);
            await host.Sql("postgres",
                $"ALTER DATABASE {TargetHost.Identifier(target.Incoming)} RENAME TO {TargetHost.Identifier(target.Database)}",
                cancellationToken);
            placed = true;
        }
        finally
        {
            if (placed || !dropped)
            {
                if (stopped)
                {
                    await host.Docker(["start", target.ApiContainer], CancellationToken.None, quiet: true);
                    if (placed)
                    {
                        await WaitForApi(host, CancellationToken.None);
                    }
                }

                await host.Maintenance(false, CancellationToken.None);
                logger.LogInformation("The maintenance page of {Target} was up for {Seconds:F0} s", target.Name, (DateTimeOffset.UtcNow - down).TotalSeconds);
            }
            else
            {
                var earlier = served is not null && served != record.Name
                    ? $"`forge publish --to {target.Name} --release {served}` for the release it served before"
                    : $"`forge publish --to {target.Name} --release <name>` for an earlier release (`forge releases` lists them)";
                logger.LogError(
                    "{Target} has no corpus: {Database} was dropped and {Name} did not take its place. Its maintenance page " +
                    "stays up and {Api} stays stopped. To recover, publish again from this machine: " +
                    "`forge publish --to {Target} --release {Name}` once the cause above is fixed, or {Earlier}. " +
                    "Either puts the corpus in place, starts {Api} and takes the page down",
                    target.Name, target.Database, record.Name, target.ApiContainer, target.Name, record.Name, earlier, target.ApiContainer);
            }
        }

        return true;
    }

    /// <summary>
    /// Restores the release into <c>&lt;name&gt;_incoming</c> and checks it there: its label, its
    /// pictures, the gate, and every reader's bookmark. False, said why, when any of them fails.
    /// </summary>
    private async Task<bool> RestoreAndCheck(
        TargetHost host, ReleaseRecord record, string inContainer, IReadOnlyDictionary<string, string> pictures,
        DateTimeOffset started, CancellationToken cancellationToken)
    {
        var target = host.Target;
        var incoming = TargetHost.Identifier(target.Incoming);
        logger.LogInformation("Restoring into {Incoming}, which nothing reads", target.Incoming);
        await host.Sql("postgres", $"DROP DATABASE IF EXISTS {incoming} WITH (FORCE)", cancellationToken);
        await host.Sql("postgres", $"CREATE DATABASE {incoming}", cancellationToken);
        await host.Docker(
            ["exec", target.Container, "pg_restore", "-U", target.Superuser, "-d", target.Incoming,
             "-j", target.RestoreJobs.ToString(System.Globalization.CultureInfo.InvariantCulture),
             "--no-owner", "--no-privileges", "--exit-on-error", inContainer],
            cancellationToken);

        // A restore carries no planner statistics, and without them the first reader after the swap
        // gets the plans of an empty database.
        await host.Sql(target.Incoming, "VACUUM ANALYZE", cancellationToken);
        logger.LogInformation("Restored in {Seconds:F0} s", (DateTimeOffset.UtcNow - started).TotalSeconds);
        return await Check(host, record, pictures, cancellationToken);
    }

    /// <summary>
    /// The checks a copy passes before it is swapped in, however it came to hold the release: its label,
    /// its pictures, the gate unless the rehearsal ran it on these bytes, and every reader's bookmark.
    /// </summary>
    private async Task<bool> Check(
        TargetHost host, ReleaseRecord record, IReadOnlyDictionary<string, string> pictures, CancellationToken cancellationToken)
    {
        var target = host.Target;
        var restored = await host.Sql(target.Incoming, "SELECT name FROM corpus_release", cancellationToken);
        if (restored != record.Name)
        {
            logger.LogError("{Incoming} says it is release \"{Restored}\", not {Name}. It was not put in place",
                target.Incoming, restored, record.Name);
            return false;
        }

        if (WithdrawnTexts.Slugs.Count > 0
            && await host.Sql(target.Incoming, PublishedCopy.SurvivorsQuery(WithdrawnTexts.Slugs), cancellationToken) is { Length: > 0 } survivors)
        {
            logger.LogError("{Incoming} holds texts withdrawn from publication ({Survivors}); it was not put in place", target.Incoming, survivors);
            return false;
        }

        if (!await PicturesArePresent(host, pictures, cancellationToken))
        {
            return false;
        }

        if (rehearsedOn is { } rehearsal)
        {
            logger.LogInformation(
                "{Name} passed the gate on {Rehearsal}, and {Incoming} restored the same bytes; the gate is not run again on {Target}",
                record.Name, rehearsal, target.Incoming, target.Name);
        }
        else
        {
            // The gate, on the target, against the copy about to be served.
            logger.LogInformation("Verifying {Incoming} on {Target}", target.Incoming, target.Name);
            var (connectionString, lease) = await host.Connect(target.Incoming, cancellationToken);
            await using (lease)
            {
                await using var restoredDb = new AppDbContext(
                    new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
                var measures = await new CorpusCheck(restoredDb, loggers.CreateLogger<CorpusCheck>(), served: true).Measure(cancellationToken);
                if (!CorpusGate.Pass(measures, CorpusCheck.RenderedFloor, logger))
                {
                    logger.LogError("{Incoming} failed the gate on {Target}; it was not put in place", target.Incoming, target.Name);
                    return false;
                }

                if (Math.Abs(measures.Rendered - record.Rendered) > 1e-9)
                {
                    logger.LogError(
                        "{Incoming} measures {Rendered:P3} where the release measured {Expected:P3} when it was made. " +
                        "The same bytes should measure the same; it was not put in place",
                        target.Incoming, measures.Rendered, record.Rendered);
                    return false;
                }
            }
        }

        // Readers' bookmarks and the verses of their drafts are addressed canonically and cannot move, but a
        // release can lose the verse under one. That is somebody's mark losing its place, so it stops the publication.
        if (await BookmarkAnchors.Unresolved(host, target, cancellationToken) is { } lost)
        {
            if (lost.Count > 0)
            {
                foreach (var point in lost.Take(20))
                {
                    logger.LogError("No verse at {Book} {Chapter}:{Verse}{Text} in {Name}, and a reader's bookmark or draft is anchored there",
                        BookReferences.Name(point.Book), point.Chapter, point.Verse,
                        point.Text.Length == 0 ? "" : $" in {point.Text}", record.Name);
                }

                logger.LogError("{Count} bookmark addresses do not resolve in {Name}; it was not put in place", lost.Count, record.Name);
                return false;
            }

            logger.LogInformation("Every bookmark in {App} finds its verse in {Name}", target.AppDatabase, record.Name);
        }

        return true;
    }

    /// <summary>
    /// The target a release still has to reach before this one takes it, or null when it needs none: it
    /// has been there, or this target has served it before, which is what a rollback publishes.
    /// </summary>
    private string? Unaccepted(ReleaseTarget target, string release)
    {
        var published = PublishedTo(release);
        return target.After is { } after && !published.Contains(after) && !published.Contains(target.Name) ? after : null;
    }

    /// <summary>What to run so that <paramref name="after"/> accepts the release.</summary>
    private string HowToAccept(string after, string release) =>
        configuration.GetValue<bool>($"Publish:Targets:{after}:Local")
            ? $"{after} is the server's stack on this machine: start it in essenthos-core/deploy with " +
              "`docker compose --env-file .env.rehearsal -f compose.yaml -f compose.rehearsal.yaml up -d` " +
              $"(deploy/README.md says how to make .env.rehearsal), then run `forge publish --to {after} --release {release}`"
            : $"Publish it there first with `forge publish --to {after} --release {release}`";

    private int DescribePublication(ReleaseTarget target, ReleaseRecord record, string dump, bool withoutRehearsal)
    {
        if (!File.Exists(dump) || new FileInfo(dump).Length != record.Bytes)
        {
            logger.LogError("Dry run: {Dump} is missing or is not the size release {Name} recorded", dump, record.Name);
            return 1;
        }

        if (Unaccepted(target, record.Name) is { } after && !withoutRehearsal)
        {
            logger.LogError("Dry run: release {Name} has not been published to {After}, and {Target} only takes releases {After} has accepted. {Rehearse}",
                record.Name, after, target.Name, after, HowToAccept(after, record.Name));
            return 1;
        }

        var gate = target.After is { } rehearsal && PublishedTo(record.Name).Contains(rehearsal)
            ? $"skip the gate ({rehearsal} ran it on these bytes)"
            : "run the gate against it there";

        var host = new TargetHost(target);
        var pictures = Path.Combine(ResourcePaths.Read(configuration, environment.ContentRootPath), EntityImageLoader.Folder);
        var count = Directory.Exists(pictures) ? Directory.EnumerateFiles(pictures, "*", SearchOption.AllDirectories).Count() : 0;
        var where = target.IsRemote ? target.Ssh : "this machine";
        logger.LogInformation("Dry run: publishing release {Name} ({Bytes:N0} bytes, built {BuiltAt:u}) to {Target} on {Where}, which keeps {Copies} corpus {Noun}, would",
            record.Name, record.Bytes, record.BuiltAt, target.Name, where, target.Copies, target.Copies == 1 ? "copy" : "copies");
        logger.LogInformation("  1. check the dump's SHA-256 against its record, and upload it unless {Target} already has it", target.Name);
        logger.LogInformation("  2. send whichever of the {Count:N0} pictures here {Target} lacks or has with other bytes, into {Folder}", count, target.Name, host.ImagesFolder);
        logger.LogInformation("  2b. check the export in {Export} against its manifest and send what {Target} lacks into {Downloads}, put the manifest in place, and only then take away the files no manifest names", ExportFolder, target.Name, host.DownloadsFolder);
        if (target.Copies == 1)
        {
            logger.LogInformation("  3. put the maintenance page up ({Flag}) and stop {Api}; until step 6 the site shows that page", host.MaintenanceFlag, target.ApiContainer);
            logger.LogInformation("  4. drop {Database}, and any {Incoming}, {Previous} or {Retired} left by an earlier publication",
                target.Database, target.Incoming, target.Previous, target.Retired);
            logger.LogInformation("  5. restore it into {Incoming} in {Container} with {Jobs} jobs, check its label and that every picture it names is on {Target}, {Gate}, and check every bookmark finds its verse",
                target.Incoming, target.Container, target.RestoreJobs, target.Name, gate);
            logger.LogInformation("  6. grant {Reader} reading and nothing else, rename {Incoming} to {Database}, start {Api}, wait for it to reach {Database}, and take the maintenance page down",
                target.Reader, target.Incoming, target.Database, target.ApiContainer, target.Database);
            logger.LogInformation("If step 3 or 4 fails before {Database} is dropped, {Api} starts again and the page comes down. If anything fails after, the page stays up and {Api} stopped until a publication succeeds: this one again, or the release served before",
                target.Database, target.ApiContainer, target.ApiContainer);
        }
        else
        {
            if (target.ByDifference)
            {
                logger.LogInformation(
                    "  2a. if {Previous} on {Target} holds a release whose dump is here, send the difference from it instead of the dump (made here first if it is not), " +
                    "rename it {Incoming}, apply the difference in one transaction that sums every table it changes against {Name}, vacuum and analyse those tables, " +
                    "check it as in step 4, and swap it in, keeping the copy it replaces as {Previous}; otherwise, or if the difference does not apply, upload the dump and go on",
                    target.Previous, target.Name, target.Incoming, record.Name, target.Previous);
            }

            if (!target.KeepsPrevious)
            {
                logger.LogInformation("  2c. drop any {Previous} left by an earlier publication", target.Previous);
            }

            logger.LogInformation("  3. restore it into {Incoming} in {Container} with {Jobs} jobs, which nothing reads, and check its label",
                target.Incoming, target.Container, target.RestoreJobs);
            logger.LogInformation("  4. check every picture it names is on {Target}, {Gate}, and check every bookmark finds its verse", target.Name, gate);
            logger.LogInformation(target.KeepsPrevious
                    ? "  5. grant {Reader} reading and nothing else, stop {Api}, rename {Incoming} to {Database} and {Database} to {Previous}, start {Api}"
                    : "  5. grant {Reader} reading and nothing else, stop {Api}, rename {Incoming} to {Database} and {Database} to {Previous}, start {Api}, and drop {Previous}",
                target.Reader, target.ApiContainer, target.Incoming, target.Database, target.Database, target.Previous, target.ApiContainer, target.Previous);
        }

        var previous = ReleaseUploads.Previous(Ledger(target.Name), record.Name);
        if (previous is null)
        {
            logger.LogInformation("Then: remove nothing from {Folder}, because no release served on {Target} before {Name} is recorded here",
                host.ReleasesFolder, target.Name, record.Name);
        }
        else
        {
            logger.LogInformation(
                "Then: check {Target}'s live corpus says {Name}, keep its dump and {Previous}'s (served before) in {Folder}, and any newer upload, and remove the other release dumps there",
                target.Name, record.Name, previous, host.ReleasesFolder);
        }

        logger.LogInformation("Nothing was uploaded, restored or swapped");
        return 0;
    }

    /// <summary>
    /// This machine's pictures, sent where the target's API reads them: only those the target lacks or
    /// has with other bytes, and nothing taken away. Returns what the target has afterwards.
    /// </summary>
    private async Task<Dictionary<string, string>> SendImages(TargetHost host, CancellationToken cancellationToken)
    {
        var source = Path.Combine(ResourcePaths.Read(configuration, environment.ContentRootPath), EntityImageLoader.Folder);
        var here = ImageManifest.Read(source);
        var there = await host.Images(cancellationToken);
        var send = ImageManifest.ToSend(here, there);
        if (send.Count == 0)
        {
            logger.LogInformation("The {Count:N0} pictures in {Folder} on {Target} are current", there.Count, host.ImagesFolder, host.Target.Name);
            return there;
        }

        var bytes = send.Sum(file => new FileInfo(Path.Combine(source, file)).Length);
        logger.LogInformation("Sending {Count:N0} pictures, {Bytes:N0} bytes, to {Folder} on {Target}",
            send.Count, bytes, host.ImagesFolder, host.Target.Name);
        await host.SendImages(source, send, cancellationToken);
        foreach (var file in send)
        {
            there[file] = here[file];
        }

        return there;
    }

    /// <summary>Where <c>forge export</c> writes when it is not told: <c>Export:Path</c>, otherwise <c>.exports</c> in the checkout.</summary>
    private string ExportFolder => configuration["Export:Path"] is { Length: > 0 } configured
        ? Path.GetFullPath(configured)
        : Path.Combine(Repository, ".exports");

    /// <summary>
    /// The export, sent where the target's proxy serves it and its API lists it. Only what the target lacks
    /// travels; the manifest goes in place after every file it names is there, and files no manifest names
    /// any more are taken away last. An export that does not match its own manifest is refused before
    /// anything is sent. Where there is no export at all and none was asked for, the target's downloads
    /// are left as they are.
    /// </summary>
    /// <param name="from">The export to send, or null for the one <c>forge export</c> writes by default.</param>
    public async Task<bool> SendDownloads(TargetHost host, string? from, CancellationToken cancellationToken, bool dryRun = false)
    {
        var source = from is { Length: > 0 } ? Path.GetFullPath(from) : ExportFolder;
        var target = host.Target;
        if (from is null && !File.Exists(Path.Combine(source, DownloadsManifest.FileName)))
        {
            logger.LogInformation(
                "No export in {Folder} (`forge export` writes one), so the downloads on {Target} are left as they are", source, target.Name);
            return true;
        }

        var (manifest, problems) = DownloadsPublication.Check(source);
        if (manifest is null)
        {
            foreach (var problem in problems.Take(20))
            {
                logger.LogError("The export cannot be published: {Problem}", problem);
            }

            logger.LogError("Nothing was sent to {Target}'s downloads", target.Name);
            return false;
        }

        var files = DownloadsPublication.Files(manifest);
        if (dryRun)
        {
            logger.LogInformation(
                "Dry run: the export in {Folder} is whole ({Files} files, fingerprint {Fingerprint}); it would go to {Downloads} on {Target}",
                source, files.Count, manifest.Fingerprint[..16], host.DownloadsFolder, target.Name);
            return true;
        }

        var there = await host.Downloads(cancellationToken);
        var plan = DownloadsPublication.Plan(manifest, there);
        var manifestHere = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(source, DownloadsManifest.FileName), cancellationToken)));
        var manifestCurrent = there.TryGetValue(DownloadsManifest.FileName, out var manifestThere) && manifestThere == manifestHere;
        if (plan.Send.Count == 0 && plan.Remove.Count == 0 && manifestCurrent)
        {
            logger.LogInformation("The {Count} downloads in {Folder} on {Target} are current", files.Count, host.DownloadsFolder, target.Name);
            return true;
        }

        var bytes = plan.Send.Sum(file => new FileInfo(Path.Combine(source, file)).Length);
        logger.LogInformation(
            "Sending {Count:N0} downloads, {Bytes:N0} bytes, to {Folder} on {Target}", plan.Send.Count, bytes, host.DownloadsFolder, target.Name);
        await host.SendDownloads(source, plan.Send, cancellationToken);

        // The manifest is only put in place over files that arrived as the manifest says.
        var arrived = await host.Downloads(cancellationToken);
        var wrong = files.Where(file => !arrived.TryGetValue(file.Path, out var hash) || !string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase)).ToList();
        if (wrong.Count > 0)
        {
            foreach (var file in wrong.Take(20))
            {
                logger.LogError("{File} on {Target} is not the file the export describes; the manifest there was not replaced", file.Path, target.Name);
            }

            return false;
        }

        if (!manifestCurrent)
        {
            await host.ReplaceDownload(source, DownloadsManifest.FileName, cancellationToken);
        }

        await host.RemoveDownloads(plan.Remove, cancellationToken);
        logger.LogInformation(
            "{Target} lists {Count} downloads (fingerprint {Fingerprint}); {Removed} files no manifest names any more were taken away",
            target.Name, files.Count, manifest.Fingerprint[..16], plan.Remove.Count);
        return true;
    }

    /// <summary>Sends an export to a target without publishing a release: <c>forge publish-downloads</c>.</summary>
    public async Task<int> PublishDownloads(string targetName, string? from, bool dryRun, CancellationToken cancellationToken)
    {
        var host = new TargetHost(ReleaseTarget.Read(configuration, targetName, Repository));
        return await SendDownloads(host, from ?? ExportFolder, cancellationToken, dryRun) ? 0 : 1;
    }

    /// <summary>
    /// Whether every picture the incoming release names is where the target's API will look for it. A
    /// missing one stops the publication, because its page would show the credit over a broken
    /// picture; one whose bytes changed since the release was made is served as it now is, and said.
    /// </summary>
    private async Task<bool> PicturesArePresent(
        TargetHost host, IReadOnlyDictionary<string, string> there, CancellationToken cancellationToken)
    {
        var target = host.Target;
        if (await host.Sql(target.Incoming, "SELECT to_regclass('public.entity_image') IS NOT NULL", cancellationToken) != "t")
        {
            return true;
        }

        var rows = await host.Sql(target.Incoming, "SELECT file, digest FROM entity_image", cancellationToken);
        var (missing, differing) = ImageManifest.Check(ImageManifest.Rows(rows), there);
        foreach (var file in differing.Take(20))
        {
            logger.LogWarning("{File} on {Target} is not the picture {Incoming} was made with; it is served as it now is",
                file, target.Name, target.Incoming);
        }

        if (missing.Count == 0)
        {
            return true;
        }

        foreach (var file in missing.Take(20))
        {
            logger.LogError("{Incoming} names the picture {File}, and neither this machine nor {Target} has it",
                target.Incoming, file, target.Name);
        }

        logger.LogError("{Count} pictures of {Incoming} are missing; the live corpus is untouched", missing.Count, target.Incoming);
        return false;
    }

    /// <summary>
    /// Exchanges the live corpus and the previous one, and restarts the API onto it. A target that keeps
    /// no previous copy is rolled back by publishing again, from this machine, the release this machine
    /// published to it before the one it serves.
    /// </summary>
    public async Task<int> Rollback(string targetName, CancellationToken cancellationToken, bool dryRun = false)
    {
        var target = ReleaseTarget.Read(configuration, targetName, Repository);
        if (!target.KeepsPrevious)
        {
            var ledger = Ledger(target.Name);
            var serving = ledger.LastOrDefault().Release;
            var earlier = ledger.Select(entry => entry.Release).Reverse()
                .FirstOrDefault(release => release != serving && File.Exists(Path.Combine(Releases, $"{release}.dump")));
            if (serving is null || earlier is null)
            {
                logger.LogError(
                    "{Target} keeps no previous corpus, so a rollback publishes an earlier release again, and this machine has " +
                    "no release it published to {Target} before {Serving}. Publish one by name: `forge publish --to {Target} --release <name>` " +
                    "(`forge releases` lists them)",
                    target.Name, target.Name, serving ?? "anything", target.Name);
                return 1;
            }

            logger.LogInformation(
                "{Target} keeps no previous corpus, so rolling it back is publishing again, from this machine, the release it served " +
                "before {Serving}: `forge publish --to {Target} --release {Earlier}`",
                target.Name, serving, target.Name, earlier);
            return await Publish(target.Name, earlier, withoutRehearsal: false, cancellationToken, dryRun);
        }

        if (dryRun)
        {
            logger.LogInformation(
                "Dry run: rolling back {Target} on {Where} would stop {Api}, exchange {Database} and {Previous}, and start {Api}. " +
                "Nothing was connected to or renamed",
                target.Name, target.IsRemote ? target.Ssh : "this machine", target.ApiContainer, target.Database, target.Previous, target.ApiContainer);
            return 0;
        }

        var host = new TargetHost(target);
        if (!await host.DatabaseExists(target.Previous, cancellationToken))
        {
            logger.LogError("{Target} has no {Previous} to roll back to", target.Name, target.Previous);
            return 1;
        }

        var swapping = TargetHost.Identifier($"{target.Database}_swapping");
        var live = TargetHost.Identifier(target.Database);
        var previous = TargetHost.Identifier(target.Previous);

        await WithApiStopped(host, async () =>
        {
            await Disconnect(host, target.Database, cancellationToken);
            await Disconnect(host, target.Previous, cancellationToken);
            await host.Sql("postgres",
                [$"ALTER DATABASE {live} RENAME TO {swapping}",
                 $"ALTER DATABASE {previous} RENAME TO {live}",
                 $"ALTER DATABASE {swapping} RENAME TO {previous}",
                 $"ALTER DATABASE {live} WITH ALLOW_CONNECTIONS true",
                 $"ALTER DATABASE {previous} WITH ALLOW_CONNECTIONS true"],
                cancellationToken);
        }, cancellationToken);

        logger.LogInformation("{Target} now serves {Live}; the one it replaced is {Previous}",
            target.Name, await Label(host, target.Database, cancellationToken), await Label(host, target.Previous, cancellationToken));
        return 0;
    }

    /// <summary>What this machine has built, and — with <c>--on</c> — what a target holds.</summary>
    public async Task<int> List(string? targetName, CancellationToken cancellationToken)
    {
        if (targetName is not null)
        {
            var target = ReleaseTarget.Read(configuration, targetName, Repository);
            var host = new TargetHost(target);
            foreach (var database in new[] { target.Database, target.Previous, target.Incoming })
            {
                logger.LogInformation("{Target} {Database,-24} {Label}", target.Name, database,
                    await host.DatabaseExists(database, cancellationToken)
                        ? await Label(host, database, cancellationToken)
                        : "absent");
            }

            return 0;
        }

        if (!Directory.Exists(Releases))
        {
            logger.LogInformation("Nothing released yet. `forge release` makes one in {Folder}", Releases);
            return 0;
        }

        foreach (var file in Directory.GetFiles(Releases, "*.json").Order(StringComparer.Ordinal))
        {
            var record = JsonSerializer.Deserialize<ReleaseRecord>(await File.ReadAllTextAsync(file, cancellationToken))!;
            var published = PublishedTo(record.Name);
            logger.LogInformation("{Name}  {BuiltAt:u}  {Version}  {Bytes,15:N0} bytes  {Published}",
                record.Name, record.BuiltAt, record.ForgeVersion, record.Bytes,
                published.Count == 0 ? "not published" : $"published to {string.Join(", ", published)}");
        }

        return 0;
    }

    /// <summary>
    /// The API's role reads the corpus and does nothing else, and nobody else connects to it at all.
    /// Granted on the incoming copy, before the swap, so the first request after it can read.
    /// </summary>
    private static async Task Grant(TargetHost host, CancellationToken cancellationToken)
    {
        var target = host.Target;
        var database = TargetHost.Identifier(target.Incoming);
        var reader = TargetHost.Identifier(target.Reader);
        await host.Sql("postgres", $"REVOKE ALL ON DATABASE {database} FROM PUBLIC", cancellationToken);
        await host.Sql("postgres", $"GRANT CONNECT ON DATABASE {database} TO {reader}", cancellationToken);
        await host.Sql(target.Incoming, $"GRANT USAGE ON SCHEMA public TO {reader}", cancellationToken);
        await host.Sql(target.Incoming, $"GRANT SELECT ON ALL TABLES IN SCHEMA public TO {reader}", cancellationToken);
    }

    /// <summary>
    /// incoming becomes live, live becomes previous, and the release before that is dropped — in that
    /// order, so that at every step there is a live corpus or one rename away from one, and the old
    /// previous is only dropped once its replacement exists.
    /// </summary>
    private async Task Swap(TargetHost host, CancellationToken cancellationToken)
    {
        var target = host.Target;
        var live = TargetHost.Identifier(target.Database);
        var previous = TargetHost.Identifier(target.Previous);
        var retired = TargetHost.Identifier(target.Retired);
        var incoming = TargetHost.Identifier(target.Incoming);

        await host.Sql("postgres", $"DROP DATABASE IF EXISTS {retired} WITH (FORCE)", cancellationToken);
        if (await host.DatabaseExists(target.Previous, cancellationToken))
        {
            await Disconnect(host, target.Previous, cancellationToken);
            await host.Sql("postgres", $"ALTER DATABASE {previous} RENAME TO {retired}", cancellationToken);
        }

        if (!await host.DatabaseExists(target.Database, cancellationToken))
        {
            await host.Sql("postgres", $"ALTER DATABASE {incoming} RENAME TO {live}", cancellationToken);
        }
        else
        {
            await Disconnect(host, target.Database, cancellationToken);
            try
            {
                // One psql, so the moment with no live corpus is two renames long rather than two
                // round trips through docker and ssh.
                await host.Sql("postgres",
                    [$"ALTER DATABASE {live} RENAME TO {previous}",
                     $"ALTER DATABASE {incoming} RENAME TO {live}",
                     $"ALTER DATABASE {previous} WITH ALLOW_CONNECTIONS true"],
                    cancellationToken);
            }
            catch
            {
                if (await host.DatabaseExists(target.Database, CancellationToken.None))
                {
                    throw;
                }

                logger.LogError("The incoming corpus could not be renamed into place; putting the live one back");
                await host.Sql("postgres",
                    [$"ALTER DATABASE {previous} RENAME TO {live}", $"ALTER DATABASE {live} WITH ALLOW_CONNECTIONS true"],
                    CancellationToken.None);
                throw;
            }
        }

        await host.Sql("postgres", $"DROP DATABASE IF EXISTS {retired} WITH (FORCE)", cancellationToken);
    }

    /// <summary>
    /// A database can only be renamed with nobody in it, and the API reconnects the instant it is
    /// thrown out, so connections are refused first and then ended.
    /// </summary>
    private static async Task Disconnect(TargetHost host, string database, CancellationToken cancellationToken)
    {
        await host.Sql("postgres", $"ALTER DATABASE {TargetHost.Identifier(database)} WITH ALLOW_CONNECTIONS false", cancellationToken);
        await host.Sql("postgres",
            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = {TargetHost.Literal(database)}",
            cancellationToken);
    }

    /// <summary>
    /// The API is stopped for the swap and started after it, rather than restarted afterwards.
    ///
    /// Measured: republishing under continuous traffic with a restart after the swap failed 4 requests
    /// in 2,454 — the ones that reached the API in the instant its corpus was renamed away. A stopped
    /// API refuses connections instead, and the proxy holds a refused request and retries it for up to
    /// twenty seconds, which is how the restart itself already cost nothing. The API also keeps some of
    /// the corpus in memory — the canonical frame among it — so it has to start again against the new
    /// release either way.
    ///
    /// Started in a finally: whatever happens to the swap, the API is not left stopped.
    /// </summary>
    private async Task WithApiStopped(TargetHost host, Func<Task> swap, CancellationToken cancellationToken)
    {
        var api = host.Target.ApiContainer;
        var stopped = await StopApi(host, cancellationToken);

        var started = DateTimeOffset.UtcNow;
        try
        {
            await swap();
        }
        finally
        {
            if (stopped)
            {
                await host.Docker(["start", api], CancellationToken.None, quiet: true);
                logger.LogInformation("{Api} was stopped for {Seconds:F1} s", api, (DateTimeOffset.UtcNow - started).TotalSeconds);
            }
        }
    }

    /// <summary>Stops the target's API; false where there is none to stop.</summary>
    private async Task<bool> StopApi(TargetHost host, CancellationToken cancellationToken)
    {
        var api = host.Target.ApiContainer;
        try
        {
            await host.Docker(["stop", "--time", "15", api], cancellationToken, quiet: true);
            return true;
        }
        catch (InvalidOperationException exception)
        {
            // A first publication happens before there is an API to point at it; that is not a
            // failure of the publication.
            logger.LogWarning("Could not stop {Api}: {Message}", api, exception.Message.Split('\n')[^1]);
            return false;
        }
    }

    /// <summary>
    /// Waits for the started API to connect to the corpus, which its warm-up does as it starts, so the
    /// maintenance page does not come down onto an API still starting. Two minutes at most.
    /// </summary>
    private async Task WaitForApi(TargetHost host, CancellationToken cancellationToken)
    {
        var target = host.Target;
        var connected =
            $"SELECT count(*) FROM pg_stat_activity WHERE datname = {TargetHost.Literal(target.Database)} AND usename = {TargetHost.Literal(target.Reader)}";
        var since = DateTimeOffset.UtcNow;
        while (DateTimeOffset.UtcNow - since < TimeSpan.FromMinutes(2))
        {
            if (await host.Sql("postgres", connected, cancellationToken) is { Length: > 0 } count && count != "0")
            {
                logger.LogInformation("{Api} reached {Database} {Seconds:F0} s after it started",
                    target.ApiContainer, target.Database, (DateTimeOffset.UtcNow - since).TotalSeconds);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }

        logger.LogWarning("{Api} has not connected to {Database} in two minutes; the maintenance page comes down anyway, so look at its /v1/health/ready",
            target.ApiContainer, target.Database);
    }

    private static async Task Drop(TargetHost host, IEnumerable<string> databases, CancellationToken cancellationToken)
    {
        foreach (var database in databases)
        {
            await host.Sql("postgres", $"DROP DATABASE IF EXISTS {TargetHost.Identifier(database)} WITH (FORCE)", cancellationToken);
        }
    }

    private static async Task<string> Label(TargetHost host, string database, CancellationToken cancellationToken)
    {
        try
        {
            return await host.Sql(database,
                "SELECT name || '  built ' || to_char(built_at, 'YYYY-MM-DD HH24:MI') || '  ' || forge_version FROM corpus_release",
                cancellationToken) is { Length: > 0 } label ? label : "no release label (a working copy)";
        }
        catch (InvalidOperationException)
        {
            return "unreadable, or older than the release label";
        }
    }

    private static async Task<string> RemoteSha(TargetHost host, string path, CancellationToken cancellationToken)
    {
        try
        {
            var output = await host.Docker(["exec", host.Target.Container, "sha256sum", path], cancellationToken, quiet: true);
            return output.Split(' ', 2)[0];
        }
        catch (InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private ReleaseRecord ReadRecord(string? name)
    {
        var file = name is not null
            ? Path.Combine(Releases, $"{name}.json")
            : Directory.Exists(Releases)
                ? Directory.GetFiles(Releases, "*.json").Order(StringComparer.Ordinal).LastOrDefault()
                : null;

        if (file is null || !File.Exists(file))
        {
            throw new InvalidOperationException(
                name is null ? $"No release in {Releases}. `forge release` makes one." : $"No release {name} in {Releases}.");
        }

        return JsonSerializer.Deserialize<ReleaseRecord>(File.ReadAllText(file))!;
    }

    private IReadOnlySet<string> PublishedTo(string name)
    {
        var ledger = Path.Combine(Releases, $"{name}.published");
        return File.Exists(ledger)
            ? File.ReadAllLines(ledger).Where(l => l.Length > 0).Select(l => l.Split('\t')[0]).ToHashSet()
            : new HashSet<string>();
    }

    /// <summary>Every publication of a release from this machine to <paramref name="target"/>, oldest first.</summary>
    private List<(string Release, DateTimeOffset At)> Ledger(string target)
    {
        if (!Directory.Exists(Releases))
        {
            return [];
        }

        return Directory.GetFiles(Releases, "*.published")
            .SelectMany(file => File.ReadAllLines(file)
                .Select(line => line.Split('\t'))
                .Where(parts => parts.Length == 2 && parts[0] == target)
                .Select(parts => (Release: Path.GetFileNameWithoutExtension(file),
                    At: DateTimeOffset.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : DateTimeOffset.MinValue)))
            .OrderBy(entry => entry.At)
            .ToList();
    }

    private string NextName()
    {
        var day = DateTimeOffset.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        for (var letter = 'a'; letter <= 'z'; letter++)
        {
            if (!File.Exists(Path.Combine(Releases, $"{day}{letter}.json")) &&
                !File.Exists(Path.Combine(Releases, $"{day}{letter}.dump")))
            {
                return $"{day}{letter}";
            }
        }

        throw new InvalidOperationException($"Twenty-six releases on {day} already.");
    }

    private string ManifestSha()
    {
        var manifest = Path.Combine(ResourcePaths.Read(configuration, environment.ContentRootPath), "MANIFEST.json");
        return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(manifest)));
    }

    /// <summary>
    /// The texts a release must not carry, by slug. The loader already refuses them, but a release is a
    /// dump of whatever the database holds, however a row got there, so the dump is checked itself.
    /// </summary>
    internal static Task<List<string>> Unreleasable(AppDbContext db, CancellationToken cancellationToken) =>
        db.Texts
            .Where(t => t.Redistribution == Redistribution.Prohibited || t.Redistribution == Redistribution.Unknown)
            .OrderBy(t => t.Slug)
            .Select(t => t.Slug)
            .ToListAsync(cancellationToken);

    private static async Task<string> Sha256(string file, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    internal static string ForgeVersion() =>
        typeof(Publisher).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";
}

/// <summary>
/// What <c>forge release</c> wrote, beside the dump: enough to check the file and to know what it is
/// without restoring it.
/// </summary>
internal sealed record ReleaseRecord(
    string Name,
    DateTimeOffset BuiltAt,
    string ForgeVersion,
    string ManifestSha,
    string MigrationHead,
    string Sha256,
    long Bytes,
    double Rendered,
    int Broken);
