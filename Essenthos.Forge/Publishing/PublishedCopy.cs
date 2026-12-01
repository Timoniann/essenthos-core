using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Essenthos.Core.Build;
using Essenthos.Core.Configuration;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Indexes;
using Essenthos.Core.Loading.Encyclopedia;
using Essenthos.Core.Products;
using Essenthos.Core.Verification;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Essenthos.Core.Publishing;

/// <summary>What leaving the withdrawn texts out of the copy removed: the texts, and their words, verses and links.</summary>
internal sealed record Withdrawal(IReadOnlyList<string> Texts, long Words, long Verses, long Links, TimeSpan Elapsed)
{
    public override string ToString() =>
        $"{string.Join(", ", Texts)} left out: {Words:N0} words, {Verses:N0} verses and {Links:N0} links with everything that stood on them, in {Elapsed.TotalSeconds:F0} s";
}

/// <summary>
/// The corpus as a release publishes it while some texts are withdrawn (<see cref="WithdrawnTexts"/>): a copy of this machine's
/// corpus on the same server, from which every withdrawn text is removed with everything that names it, and in which everything
/// counted or composed across the texts is counted and composed again without it, as a build that never held it would.
///
/// <para>
/// The working database keeps the texts, read and mapped as before. A text's own rows go with the text: its books, verses,
/// words and notes, the links on either side, its renderings, forms, panes, spellings and strength, by their foreign keys, and
/// the few rows that name a word, verse or text without a key (<see cref="Keyless"/>). What is counted across texts is made
/// again from the copy by the build's own code, with the store read and never written (<see cref="ProductStore.Unwritten"/>):
/// the records' spellings and the spellings a search finds them by, the record cards and family documents, the chapter
/// context, the release's facts and every page document. The measurements of the corpus with the texts in it go too; the
/// release measures the copy.
/// </para>
///
/// <para>
/// Nothing that stays loses a row it does not owe to a withdrawn text: no text's links run through one (a withdrawn text is
/// never a middle text of a composition), and the names other texts carry are theirs.
/// </para>
/// </summary>
internal sealed class PublishedCopy(
    string sourceConnection, string container, IConfiguration configuration, IHostEnvironment environment, ILoggerFactory loggers)
    : IAsyncDisposable
{
    private readonly ILogger _logger = loggers.CreateLogger<PublishedCopy>();

    private ServiceProvider? _services;

    /// <summary>A column naming a word, verse or text with no foreign key to take its row away with what it names.</summary>
    internal sealed record KeylessReference(string Table, string Column, string Names, bool Array = false);

    /// <summary>
    /// Every column naming a text, word or verse without a foreign key. A row naming a withdrawn one goes. A column of that name
    /// the schema holds without a key and that is not listed stops the release (<see cref="Undeclared"/>), so a table added
    /// later is listed here before a release can leave a row of a withdrawn text behind in it.
    /// </summary>
    internal static readonly IReadOnlyList<KeylessReference> Keyless =
    [
        new("word_rendered_strong", "word_id", "word"),
        new("word_rendered_strong", "verse_id", "verse"),
        new("strong_occurrence", "word_id", "word"),
        new("strong_occurrence", "text_id", "text"),
        new("link_word", "verse_id", "verse"),
        new("evidentia_withdrawal", "from_text_id", "text"),
        new("evidentia_withdrawal", "to_text_id", "text"),
        new("evidentia_withdrawal", "from_word_ids", "word", Array: true),
        new("evidentia_withdrawal", "to_word_ids", "word", Array: true),
        new("evidentia_decision", "anchor_source_word_id", "word"),
        new("evidentia_decision", "anchor_target_word_id", "word"),
        new("evidentia_decision", "alternative_word_ids", "word", Array: true),
        new("geez_word_gloss", "greek_word_ids", "word", Array: true),
    ];

    /// <summary>The database copied: the one this machine's corpus is in.</summary>
    public string Source { get; } = new NpgsqlConnectionStringBuilder(sourceConnection).Database
                                    ?? throw new ArgumentException("The corpus connection names no database.");

    /// <summary>The copy's name: the source's with <c>_published</c> after it.</summary>
    public string Name => NameFor(Source);

    public static string NameFor(string source) => $"{source}_published";

    public string Connection => new NpgsqlConnectionStringBuilder(sourceConnection) { Database = Name }.ConnectionString;

    private string User => new NpgsqlConnectionStringBuilder(sourceConnection).Username
                           ?? throw new ArgumentException("The corpus connection names no user.");

    /// <summary>The services the build's code reads the copy through: its own database context, canon and measure.</summary>
    public IServiceProvider Services => _services ??= MakeServices();

    /// <summary>
    /// The copy made afresh from the source, inside the server's container: a directory dump in parallel, restored in parallel
    /// into a new database of the copy's name, then analysed, since a restored database has no statistics to plan by.
    /// </summary>
    public async Task Make(CancellationToken cancellationToken)
    {
        ServingBuild.Refuse(Name);
        var clock = Stopwatch.StartNew();
        var folder = $"/tmp/{Name}.dir";
        _logger.LogInformation("Copying {Source} into {Copy} on {Container}", Source, Name, container);
        await Shell.Run("docker", ["exec", container, "dropdb", "-U", User, "--if-exists", "--force", Name], cancellationToken);
        await Shell.Run("docker", ["exec", container, "createdb", "-U", User, Name], cancellationToken);
        await Shell.Run("docker", ["exec", container, "rm", "-rf", folder], cancellationToken);
        try
        {
            await Shell.Run("docker", ["exec", container, "pg_dump", "-U", User, "-Fd", "-j", "6", "-Z", "lz4", "-f", folder, Source], cancellationToken);
            await Shell.Run("docker", ["exec", container, "pg_restore", "-U", User, "-d", Name, "-j", "6", "--exit-on-error", folder], cancellationToken);
        }
        finally
        {
            await Shell.Run("docker", ["exec", container, "rm", "-rf", folder], CancellationToken.None);
        }

        await Execute("ANALYZE", cancellationToken);
        _logger.LogInformation("{Copy} copied from {Source} in {Seconds:F0} s", Name, Source, clock.Elapsed.TotalSeconds);
    }

    /// <summary>
    /// The withdrawn texts the copy holds removed in one transaction, with every row that stands on them by a foreign key or
    /// names one of their words, verses or texts without a key (<see cref="Keyless"/>), whatever the depth.
    ///
    /// <para>
    /// The rows to go are found first, table by table from the texts down the keys that cascade, each table's in one statement
    /// into a table of their own; a key that sets null is set null on the rows that stay, and a key that forbids the delete
    /// stops it. They are then deleted from the deepest table up, a table a statement. A table nothing stands on is deleted from
    /// with its triggers, which keep the counts of claims true; one others stand on is deleted from without its foreign keys'
    /// triggers, since what stood on it is gone by then, which spares a check per row and per key (the words: 17 keys over 1.3
    /// million rows). Before the transaction commits, every key and every keyless column is read for a row naming one gone:
    /// there must be none. Null where the copy holds none of the texts.
    /// </para>
    /// </summary>
    public Task<Withdrawal?> Withdraw(IReadOnlyCollection<string> slugs, CancellationToken cancellationToken) =>
        Withdraw(Connection, slugs, _logger, cancellationToken);

    /// <summary>The same, in the database <paramref name="connectionString"/> names.</summary>
    internal static async Task<Withdrawal?> Withdraw(
        string connectionString, IReadOnlyCollection<string> slugs, ILogger logger, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        await using var connection = await Open(connectionString, cancellationToken);
        if (await Undeclared(connection, cancellationToken) is { Count: > 0 } undeclared)
        {
            throw new InvalidOperationException(
                $"{string.Join(", ", undeclared)} name a text, word or verse with no foreign key, and PublishedCopy.Keyless does not say what "
                + "a withdrawn text's rows there are. List each, or give it a key, before a release leaves anything out.");
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Execute(connection, transaction, "SET LOCAL work_mem = '512MB'", cancellationToken);
        var schema = await Schema.Read(connection, transaction, cancellationToken);
        var order = schema.Doomed(TextTable);
        var gone = order.Select((table, i) => (table, i)).ToDictionary(t => t.table, t => $"gone_{t.i}", StringComparer.Ordinal);
        var counted = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var table in order)
        {
            var columns = schema.Kept(table);
            var named = table == TextTable
                ? ["x.slug = ANY(@slugs)"]
                : schema.Edges.Where(e => e.Cascades && e.Child == table && e.Parent != table && gone.ContainsKey(e.Parent))
                    .Select(e => e.Naming("x", gone[e.Parent], schema.Identity(table))).ToList();
            // One select a way a row can be named, joined: an OR of large IN lists is planned as a scan of the whole list per row.
            var found = string.Join(" UNION ", named.Select(n => $"SELECT {Select("x", columns)} FROM {Quote(table)} x WHERE {n}"));
            await using (var find = new NpgsqlCommand($"CREATE TEMP TABLE {gone[table]} ON COMMIT DROP AS {found}", connection, transaction))
            {
                find.Parameters.AddWithValue("slugs", slugs.ToArray());
                await find.ExecuteNonQueryAsync(cancellationToken);
            }

            counted[table] = await Scalar(connection, transaction, $"SELECT count(*) FROM {gone[table]}", cancellationToken);

            foreach (var self in schema.Edges.Where(e => e.Cascades && e.Child == table && e.Parent == table))
            {
                long more;
                do
                {
                    more = await Execute(connection, transaction,
                        $"INSERT INTO {gone[table]} SELECT {Select("x", columns)} FROM {Quote(table)} x WHERE {self.Naming("x", gone[table], schema.Identity(table))} "
                        + $"AND NOT EXISTS (SELECT 1 FROM {gone[table]} g WHERE {Same("x", "g", schema.Identity(table))})", cancellationToken);
                    counted[table] += more;
                }
                while (more > 0);
            }

            await Execute(connection, transaction, $"ANALYZE {gone[table]}", cancellationToken);
        }

        if (counted.GetValueOrDefault(TextTable) == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        foreach (var edge in schema.Edges.Where(e => !e.Cascades && gone.ContainsKey(e.Parent)))
        {
            var staying = gone.TryGetValue(edge.Child, out var going)
                ? $" AND NOT EXISTS (SELECT 1 FROM {going} g WHERE {Same("x", "g", schema.Identity(edge.Child))})"
                : "";
            var where = $"{edge.Naming("x", gone[edge.Parent], schema.Identity(edge.Child))}{staying}";
            if (edge.Action == 'n')
            {
                var emptied = await Execute(connection, transaction,
                    $"UPDATE {Quote(edge.Child)} x SET {string.Join(", ", edge.ChildColumns.Select(c => $"{Quote(c)} = NULL"))} WHERE {where}", cancellationToken);
                Log(edge.Child, $"{string.Join(", ", edge.ChildColumns)} set null, it named a row withdrawn", emptied);
            }
            else if (await Scalar(connection, transaction, $"SELECT count(*) FROM {Quote(edge.Child)} x WHERE {where}", cancellationToken) is var held and > 0)
            {
                throw new InvalidOperationException(
                    $"{held} rows of {edge.Child} stay and name rows of {edge.Parent} that go with the withdrawn texts, and its key forbids the delete.");
            }
        }

        foreach (var table in Enumerable.Reverse(order))
        {
            var bare = schema.Edges.Any(e => e.Parent == table && !e.Keyless);
            if (bare)
            {
                await Execute(connection, transaction, "SET LOCAL session_replication_role = replica", cancellationToken);
            }

            var removed = await Execute(connection, transaction,
                $"DELETE FROM {Quote(table)} x USING {gone[table]} g WHERE {Same("x", "g", schema.Identity(table))}", cancellationToken);
            if (bare)
            {
                await Execute(connection, transaction, "SET LOCAL session_replication_role = origin", cancellationToken);
            }

            Log(table, "it stood on a withdrawn text", removed);
        }

        var left = new List<string>();
        foreach (var edge in schema.Edges.Where(e => gone.ContainsKey(e.Parent)))
        {
            if (await Scalar(connection, transaction, $"SELECT count(*) FROM {Quote(edge.Child)} x WHERE {edge.Naming("x", gone[edge.Parent], schema.Identity(edge.Child))}", cancellationToken) is var named and > 0)
            {
                left.Add($"{named} rows of {edge.Child} by {string.Join(", ", edge.ChildColumns)}");
            }
        }

        if (left.Count > 0)
        {
            throw new InvalidOperationException($"Rows still name what went with the withdrawn texts: {string.Join("; ", left)}. Nothing was removed.");
        }

        // Every measurement stored was made of the corpus with the texts in it, and names them; the release measures the copy.
        Log("verification_run", "measured with the withdrawn texts in", await Execute(connection, transaction, "DELETE FROM verification_run", cancellationToken));
        var texts = new List<string>();
        await using (var listed = new NpgsqlCommand($"SELECT slug FROM {gone[TextTable]} ORDER BY slug", connection, transaction))
        await using (var reader = await listed.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                texts.Add(reader.GetString(0));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        await Execute(connection, null, $"ANALYZE {string.Join(", ", order.Append("verification_run").Select(Quote))}", cancellationToken);

        var withdrawal = new Withdrawal(texts, counted.GetValueOrDefault("word"), counted.GetValueOrDefault("verse"), counted.GetValueOrDefault("link"),
            clock.Elapsed);
        logger.LogInformation("{Copy}: {Withdrawal}", name, withdrawal);
        return withdrawal;

        void Log(string table, string why, long rows)
        {
            if (rows > 0)
            {
                logger.LogInformation("{Copy}: {Rows:N0} rows of {Table} ({Why})", name, rows, table, why);
            }
        }
    }

    /// <summary>
    /// What is counted or composed across the texts, made again from the copy as the serving build makes it: the records'
    /// spellings and the spellings a search finds them by, the record cards and family documents, the chapter context, the
    /// release's facts and, last, since a page reads what the rest wrote, every page document. The store is read for the texts'
    /// spellings indexes and never written: what the producers write goes to a folder that is deleted afterwards.
    /// </summary>
    public async Task Recount(ProductStore store, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var setAside = Path.Combine(Path.GetTempPath(), $"essenthos-{Name}-{Guid.NewGuid():N}");
        var unwritten = store.Unwritten(setAside);
        try
        {
            var serving = new ServingBuild(Connection, unwritten, Services, _logger);
            await serving.Timed("published", "spellings", async () =>
            {
                using var scope = Services.CreateScope();
                var rows = (await IndexLoad.Spellings(Connection, unwritten, scope.ServiceProvider.GetRequiredService<EntityRenderingLoader>(),
                    cancellationToken)).Rows;
                await Execute("ANALYZE entity_rendering, entity_search_spelling", cancellationToken);
                return rows;
            });
            await serving.Families(force: true, cancellationToken);
            await serving.Context(force: true, cancellationToken);
            await serving.Facts(force: true, cancellationToken);
            await serving.Pages(force: true, cancellationToken);
            foreach (var stage in serving.Stages)
            {
                _logger.LogInformation("{Copy}: {Stage} {What} {Seconds:0.0} s, {Rows} rows", Name, stage.Stage, stage.What, stage.Elapsed.TotalSeconds, stage.Rows);
            }
        }
        finally
        {
            if (Directory.Exists(setAside))
            {
                Directory.Delete(setAside, recursive: true);
            }
        }

        _logger.LogInformation("{Copy}: counted and composed again without the withdrawn texts in {Seconds:F0} s", Name, clock.Elapsed.TotalSeconds);
    }

    /// <summary>
    /// Every place the copy still names a withdrawn text, read from every table a release carries: the rows whose text holds a
    /// withdrawn slug as a word of its own, and the stored documents (gzip or not) that hold one. Empty when the copy is clean.
    /// The tables a release leaves out are not read (<see cref="Publisher.LeftOut"/>, EVIDENTIA's).
    /// </summary>
    public Task<IReadOnlyList<string>> Survivors(IReadOnlyCollection<string> slugs, CancellationToken cancellationToken) =>
        Survivors(Connection, slugs, _logger, cancellationToken);

    /// <summary>The same, in the database <paramref name="connectionString"/> names.</summary>
    internal static async Task<IReadOnlyList<string>> Survivors(
        string connectionString, IReadOnlyCollection<string> slugs, ILogger logger, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var pattern = Pattern(slugs);
        var found = new List<string>();
        await using var connection = await Open(connectionString, cancellationToken);
        var columns = new List<(string Table, string Column, string Type)>();
        await using (var listed = new NpgsqlCommand(
                         """
                         SELECT c.relname, a.attname, format_type(a.atttypid, a.atttypmod)
                         FROM pg_class c
                         JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
                         WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r'
                         ORDER BY c.relname, a.attnum
                         """, connection))
        await using (var reader = await listed.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        foreach (var table in columns.GroupBy(c => c.Table).Where(t => Carried(t.Key)))
        {
            var texts = table.Where(c => Textual(c.Type)).Select(c => $"\"{c.Column}\"::text").ToList();
            if (texts.Count > 0)
            {
                var rows = await Scalar(connection, null,
                    $"SELECT count(*) FROM \"{table.Key}\" WHERE concat_ws(chr(31), {string.Join(", ", texts)}) ~ {Literal(pattern)}", cancellationToken);
                if (rows > 0)
                {
                    found.Add($"{table.Key}: {rows:N0} rows");
                }
            }

            foreach (var binary in table.Where(c => c.Type == "bytea"))
            {
                var documents = 0L;
                await using var read = new NpgsqlCommand($"SELECT \"{binary.Column}\" FROM \"{table.Key}\" WHERE \"{binary.Column}\" IS NOT NULL", connection);
                await using var reader = await read.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (Names(Unpacked(reader.GetFieldValue<byte[]>(0)), slugs))
                    {
                        documents++;
                    }
                }

                if (documents > 0)
                {
                    found.Add($"{table.Key}.{binary.Column}: {documents:N0} documents");
                }
            }
        }

        logger.LogInformation("{Copy}: every table a release carries read for {Slugs} in {Seconds:F0} s: {Found}",
            new NpgsqlConnectionStringBuilder(connectionString).Database, string.Join(", ", slugs),
            clock.Elapsed.TotalSeconds, found.Count == 0 ? "none" : string.Join("; ", found));
        return found;
    }

    /// <summary>
    /// The query a target runs against a restored release, which returns nothing when it holds no withdrawn text and otherwise
    /// says where one is: a text row, a fact or a measurement naming it. Kept to what a small server answers in seconds; the
    /// copy a release is made from was read whole before it was dumped (<see cref="Survivors"/>).
    /// </summary>
    public static string SurvivorsQuery(IReadOnlyCollection<string> slugs)
    {
        var listed = string.Join(", ", slugs.Select(Literal));
        var pattern = Literal(Pattern(slugs));
        return "SELECT concat_ws('; ', "
               + $"(SELECT 'text ' || string_agg(slug, ', ') FROM text WHERE slug IN ({listed})), "
               + $"(SELECT 'release_fact ' || string_agg(key, ', ') FROM release_fact WHERE body ~ {pattern}), "
               + $"(SELECT 'verification_run ' || count(*) FROM verification_run WHERE measures::text ~ {pattern} HAVING count(*) > 0))";
    }

    /// <summary>The copy dropped, whatever became of the release made from it.</summary>
    public async Task Drop(CancellationToken cancellationToken)
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
            _services = null;
        }

        NpgsqlConnection.ClearAllPools();
        await Shell.Run("docker", ["exec", container, "dropdb", "-U", User, "--if-exists", "--force", Name], cancellationToken);
        _logger.LogInformation("{Copy} dropped", Name);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }
    }

    /// <summary>Whether a release carries the table's rows: not those it leaves out, nor EVIDENTIA's, which travel empty.</summary>
    private static bool Carried(string table) =>
        !Publisher.LeftOut.Tables.Contains(table) && !table.StartsWith("evidentia_", StringComparison.Ordinal) && table != "__EFMigrationsHistory";

    private static bool Textual(string type) =>
        type is "text" or "jsonb" or "json" or "text[]" || type.StartsWith("character", StringComparison.Ordinal);

    /// <summary>A slug as a word of its own: <c>KJV</c> in <c>"KJV"</c> or <c>KJV-BHSA</c>, not in <c>KJVA</c>.</summary>
    private static string Pattern(IReadOnlyCollection<string> slugs) =>
        $"\\m({string.Join('|', slugs.Select(Regex.Escape))})\\M";

    private static bool Names(byte[] body, IReadOnlyCollection<string> slugs)
    {
        var span = body.AsSpan();
        foreach (var slug in slugs)
        {
            var needle = Encoding.UTF8.GetBytes(slug);
            var from = 0;
            while (span[from..].IndexOf(needle) is var at and >= 0)
            {
                var start = from + at;
                var end = start + needle.Length;
                if ((start == 0 || !char.IsAsciiLetterOrDigit((char)body[start - 1])) && (end == body.Length || !char.IsAsciiLetterOrDigit((char)body[end])))
                {
                    return true;
                }

                from = start + 1;
            }
        }

        return false;
    }

    private static byte[] Unpacked(byte[] body)
    {
        if (body is not [0x1f, 0x8b, ..])
        {
            return body;
        }

        using var unzip = new GZipStream(new MemoryStream(body), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        unzip.CopyTo(plain);
        return plain.ToArray();
    }

    /// <summary>
    /// The columns of the schema named as a text's, word's or verse's id that no foreign key holds and <see cref="Keyless"/> does
    /// not list, as <c>table.column</c>.
    /// </summary>
    private static async Task<List<string>> Undeclared(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var listed = Keyless.Select(k => $"{k.Table}.{k.Column}").ToHashSet(StringComparer.Ordinal);
        var undeclared = new List<string>();
        await using var command = new NpgsqlCommand(
            """
            SELECT c.relname || '.' || a.attname
            FROM pg_class c
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r'
              AND a.attname ~ '(^|_)(text|word|verse|witness|edition)_ids?$'
              AND NOT EXISTS (SELECT 1 FROM pg_constraint k WHERE k.contype = 'f' AND k.conrelid = c.oid AND a.attnum = ANY(k.conkey))
            ORDER BY 1
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!listed.Contains(reader.GetString(0)))
            {
                undeclared.Add(reader.GetString(0));
            }
        }

        return undeclared;
    }

    private const string TextTable = "text";

    /// <summary>
    /// A row of <paramref name="Child"/> naming a row of <paramref name="Parent"/>: a foreign key, whose action is what the
    /// key does when the row named is deleted (<c>c</c>ascade, set <c>n</c>ull, <c>a</c> no action, <c>r</c>estrict), or a
    /// keyless column (<see cref="Keyless"/>), whose row goes with what it names.
    /// </summary>
    private sealed record Edge(
        string Child, IReadOnlyList<string> ChildColumns, string Parent, IReadOnlyList<string> ParentColumns, char Action,
        bool Keyless = false, bool Array = false)
    {
        public bool Cascades => Action == 'c';

        /// <summary>
        /// The condition that a row of the child, as <paramref name="alias"/>, names a row in the table <paramref name="gone"/>. An
        /// array is unnested once for the whole table, and its rows found by <paramref name="identity"/>, rather than per row.
        /// </summary>
        public string Naming(string alias, string gone, IReadOnlyList<string> identity) => Array
            ? $"({string.Join(", ", identity.Select(c => $"{alias}.{Quote(c)}"))}) IN (SELECT {string.Join(", ", identity.Select(c => $"y.{Quote(c)}"))} "
              + $"FROM {PublishedCopy.Quote(Child)} y CROSS JOIN LATERAL unnest(y.{Quote(ChildColumns[0])}) AS named(id) "
              + $"WHERE named.id IN (SELECT {Quote(ParentColumns[0])} FROM {gone}))"
            : $"({string.Join(", ", ChildColumns.Select(c => $"{alias}.{Quote(c)}"))}) IN (SELECT {string.Join(", ", ParentColumns.Select(Quote))} FROM {gone})";
    }

    /// <summary>The keys of the copy's schema as the withdrawal walks them: every foreign key and keyless column, and each table's primary key.</summary>
    private sealed class Schema
    {
        public required IReadOnlyList<Edge> Edges { get; init; }

        public required IReadOnlyDictionary<string, IReadOnlyList<string>> Keys { get; init; }

        public static async Task<Schema> Read(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
        {
            var edges = new List<Edge>();
            await using (var command = new NpgsqlCommand(
                             """
                             SELECT c.relname, p.relname, k.confdeltype::text,
                                    array(SELECT a.attname FROM unnest(k.conkey) WITH ORDINALITY u(n, i) JOIN pg_attribute a ON a.attrelid = k.conrelid AND a.attnum = u.n ORDER BY u.i)::text[],
                                    array(SELECT a.attname FROM unnest(k.confkey) WITH ORDINALITY u(n, i) JOIN pg_attribute a ON a.attrelid = k.confrelid AND a.attnum = u.n ORDER BY u.i)::text[]
                             FROM pg_constraint k
                             JOIN pg_class c ON c.oid = k.conrelid
                             JOIN pg_class p ON p.oid = k.confrelid
                             WHERE k.contype = 'f' AND k.connamespace = 'public'::regnamespace
                             ORDER BY 1, 2, 4
                             """, connection, transaction))
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    edges.Add(new Edge(reader.GetString(0), reader.GetFieldValue<string[]>(3), reader.GetString(1), reader.GetFieldValue<string[]>(4),
                        reader.GetString(2)[0]));
                }
            }

            edges.AddRange(PublishedCopy.Keyless.Select(k => new Edge(k.Table, [k.Column], k.Names, ["id"], 'c', Keyless: true, Array: k.Array)));

            var keys = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            await using (var command = new NpgsqlCommand(
                             """
                             SELECT c.relname,
                                    array(SELECT a.attname FROM unnest(i.indkey) WITH ORDINALITY u(n, o) JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = u.n ORDER BY u.o)::text[]
                             FROM pg_index i
                             JOIN pg_class c ON c.oid = i.indrelid
                             WHERE i.indisprimary AND c.relnamespace = 'public'::regnamespace
                             """, connection, transaction))
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    keys[reader.GetString(0)] = reader.GetFieldValue<string[]>(1);
                }
            }

            return new Schema { Edges = edges, Keys = keys };
        }

        /// <summary>
        /// Every table a row of <paramref name="root"/> reaches down the keys that cascade, the root first and each table after
        /// every other it stands on.
        /// </summary>
        public List<string> Doomed(string root)
        {
            var doomed = new HashSet<string>(StringComparer.Ordinal) { root };
            for (var grown = true; grown;)
            {
                grown = false;
                foreach (var edge in Edges.Where(e => e.Cascades && doomed.Contains(e.Parent)))
                {
                    grown |= doomed.Add(edge.Child);
                }
            }

            var under = Edges.Where(e => e.Cascades && e.Child != e.Parent && doomed.Contains(e.Child) && doomed.Contains(e.Parent))
                .Select(e => (e.Parent, e.Child)).Distinct().ToList();
            var order = new List<string>();
            var waiting = doomed.ToHashSet(StringComparer.Ordinal);
            while (waiting.Count > 0)
            {
                var ready = waiting.Where(t => !under.Any(u => u.Child == t && waiting.Contains(u.Parent))).Order(StringComparer.Ordinal).ToList();
                if (ready.Count == 0)
                {
                    throw new InvalidOperationException($"The keys among {string.Join(", ", waiting.Order())} cascade in a circle; no table can go first.");
                }

                order.AddRange(ready);
                waiting.ExceptWith(ready);
            }

            return order;
        }

        /// <summary>The columns a row of the table is told apart by: its primary key, or the row's place where it has none.</summary>
        public IReadOnlyList<string> Identity(string table) => Keys.TryGetValue(table, out var key) ? key : ["ctid"];

        /// <summary>What is kept of a row that goes: what tells it apart, and every column another row names it by.</summary>
        public IReadOnlyList<string> Kept(string table) =>
        [
            .. Identity(table)
                .Concat(Edges.Where(e => e.Parent == table).SelectMany(e => e.ParentColumns))
                .Concat(table == TextTable ? ["slug"] : [])
                .Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>The columns as a select list from <paramref name="alias"/>; a row's place is kept as <c>row_tid</c>.</summary>
    private static string Select(string alias, IReadOnlyList<string> columns) =>
        string.Join(", ", columns.Select(c => c == "ctid" ? $"{alias}.ctid AS row_tid" : $"{alias}.{Quote(c)}"));

    /// <summary>That two rows, one of the table and one kept of it, are the same row.</summary>
    private static string Same(string row, string kept, IReadOnlyList<string> identity) =>
        string.Join(" AND ", identity.Select(c => c == "ctid" ? $"{row}.ctid = {kept}.row_tid" : $"{row}.{Quote(c)} = {kept}.{Quote(c)}"));

    private static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"")}\"";

    private ServiceProvider MakeServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddSingleton(environment);
        services.AddSingleton(loggers);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        var timeout = new NpgsqlConnectionStringBuilder(Connection).CommandTimeout;
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(Connection, npgsql => npgsql.CommandTimeout(timeout)));
        services.AddSingleton<ICanonIndex, CanonIndex>();
        services.AddScoped<EntityRenderingLoader>();
        var sessions = configuration.GetValue("Verification:Sessions", 1);
        services.AddScoped(provider => new CorpusCheck(
            provider.GetRequiredService<AppDbContext>(), provider.GetRequiredService<ILogger<CorpusCheck>>(), sessions));
        return services.BuildServiceProvider();
    }

    private static async Task<NpgsqlConnection> Open(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private async Task Execute(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await Open(Connection, cancellationToken);
        await Execute(connection, null, sql, cancellationToken);
    }

    private static async Task<long> Execute(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> Scalar(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static string Literal(string value) => $"'{value.Replace("'", "''")}'";
}
