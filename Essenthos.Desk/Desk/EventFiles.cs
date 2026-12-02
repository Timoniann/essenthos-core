using System.Text.Json;
using System.Text.Json.Nodes;
using Essenthos.Core.Corpus;
using Essenthos.Core.Products;
using Essenthos.Core.Products.Essx;

namespace Essenthos.Core.Desk;

/// <param name="Extra">Any other parts the quotation carried, as a JSON object, so nothing of the file is lost.</param>
internal sealed record EventQuote(string? Ref, string? Text, string? Extra);

/// <summary>
/// One event, period, genealogy note or reference of a book, flat: a child names its parent, and the book lists its
/// records parents first, siblings in their order.
/// </summary>
/// <param name="Extra">
/// What the record carried beyond the schema, as a JSON object: an unknown key of the record itself, or of its
/// <c>verses</c>, <c>chronology</c> or <c>location</c> under that key, so a later version of the schema survives a save.
/// </param>
internal sealed record EventRecord(
    string Id,
    string? Parent,
    string? Type,
    string? Title,
    string? Summary,
    string? VerseStart,
    string? VerseEnd,
    long? Importance,
    string? ImportanceRationale,
    long? AmStart,
    long? AmEnd,
    string? Precision,
    IReadOnlyList<string> Assumptions,
    string? LocationName,
    string? LocationVerse,
    IReadOnlyList<string> Participants,
    IReadOnlyList<EventQuote> Quotes,
    IReadOnlyList<string> CrossReferences,
    string? Confidence,
    IReadOnlyList<string> Disputes,
    string? Extra)
{
    /// <summary>The record a reference stands for, by id, as a cross-reference map set it (the record's <c>target</c>).</summary>
    public string? Target => ExtraText(EventFiles.TargetKey);

    /// <summary>Why the reference stands for that record (the record's <c>targetRationale</c>).</summary>
    public string? TargetRationale => ExtraText(EventFiles.TargetRationaleKey);

    private string? ExtraText(string key) =>
        Extra is not null && JsonNode.Parse(Extra)?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The record with keys of its <see cref="Extra"/> set, or taken away for a null value.</summary>
    public EventRecord WithExtra(params (string Key, string? Value)[] values)
    {
        var extra = Extra is null ? new JsonObject() : JsonNode.Parse(Extra)!.AsObject();
        foreach (var (key, value) in values)
        {
            if (value is null)
            {
                extra.Remove(key);
            }
            else
            {
                extra[key] = value;
            }
        }

        return this with { Extra = extra.Count == 0 ? null : extra.ToJsonString() };
    }
}

/// <summary>The owner's events of every book in one: an uploaded file, or the store the console keeps.</summary>
/// <param name="Meta">The <c>meta</c> object as it came: the store's own description, or a model's file's description of its book.</param>
/// <param name="Books">Each book's description by its slug (<c>genesis</c>): the <c>meta</c> of the file it was uploaded from.</param>
/// <param name="Root">Any other key of the top level, so nothing of it is lost.</param>
/// <param name="Records">Every record, parents before their children, siblings in their order.</param>
internal sealed record EventStore(JsonObject Meta, JsonObject Books, JsonObject Root, IReadOnlyList<EventRecord> Records)
{
    public static EventStore Empty => new(new JsonObject(), new JsonObject(), new JsonObject(), []);

    /// <summary>Whether the file carries its books' descriptions, as the store's export does, rather than being one model's file of a book.</summary>
    public bool Described => Books.Count > 0;

    /// <summary>
    /// Whether the file is several models' files of books in one (<c>{meta, books: [{book, meta, records}]}</c>): its
    /// books' descriptions are theirs, and it speaks for those books alone, as the files would one by one.
    /// </summary>
    public bool Collection { get; init; }
}

/// <summary>A file the owner gave that is not an events file: said in a sentence naming where.</summary>
internal sealed class EventFormatException(string message) : Exception(message);

/// <summary>
/// The owner's events files in both their forms: the JSON a model writes and he uploads (schema v0.1: <c>meta</c>
/// and <c>records</c>, each record with its <c>children</c> nested; the store's export adds <c>books</c>, each book's
/// description), and the one ESSX file the console keeps for every book.
///
/// <para>
/// The ESSX file, <c>events/events.essx</c>, has seven tables: <c>records</c> (one row per record, parents before
/// their children, a child naming its <c>parent</c>), the record's lists as tables of their own keyed by the record's
/// row and ordinal (<c>assumptions</c>, <c>participants</c>, <c>quotes</c>, <c>cross_references</c>, <c>disputes</c>;
/// by row, since two records may share an id until the owner tells them apart), and <c>meta</c> (the store's own
/// description, each book's, and any other top-level key, each value as JSON). Verses are kept as the files write
/// them (<c>Genesis 1:1</c>); a load into the corpus reads them into keys. The one-file-per-book version (schema 1)
/// is still read, to merge it.
/// </para>
/// </summary>
internal static partial class EventFiles
{
    /// <summary>What the stored file says it is, beside the product path.</summary>
    public const string Schema = "essenthos-events 2";

    /// <summary>The one-file-per-book version, read only to merge it into the store.</summary>
    public const string SchemaPerBook = "essenthos-events 1";

    /// <summary>The store's file name without its extension.</summary>
    public const string StoreName = "events";

    public const string Producer = ProductHeader.ByHand + " in the owner's console";

    private static readonly string[] RecordKeys =
    [
        "id", "type", "title", "summary", "verses", "importance", "importanceRationale", "chronology", "location",
        "participants", "quotes", "crossReferences", "confidence", "disputes", "children",
    ];

    private static readonly string[] VerseKeys = ["start", "end"];

    private static readonly string[] ChronologyKeys = ["amStart", "amEnd", "precision", "assumptions"];

    private static readonly string[] LocationKeys = ["name", "verse"];

    private static readonly string[] QuoteKeys = ["ref", "text"];

    private static readonly string[] RootKeys = ["meta", "books", "records"];

    private static readonly string[] CollectionKeys = ["book", "meta", "records"];

    /// <summary>The record key naming the record a reference stands for, set by a cross-reference map.</summary>
    public const string TargetKey = "target";

    /// <summary>The record key saying why it stands for that record: the map's rationale.</summary>
    public const string TargetRationaleKey = "targetRationale";

    /// <summary>The key under which a model's file's other top-level keys are kept in its book's description.</summary>
    public const string FileKeys = "$file";

    [System.Text.RegularExpressions.GeneratedRegex(@"^(\d)(?=\p{L})")]
    private static partial System.Text.RegularExpressions.Regex LeadingNumber();

    /// <summary>
    /// A book as a model's files name it: a slug (<c>1-samuel</c>), a name, an abbreviation, or the slug without its
    /// hyphen (<c>1samuel</c>).
    /// </summary>
    public static int? ResolveBook(string? name) =>
        BookReferences.ResolveOrdinal(name)
        ?? (name is null ? null : BookReferences.ResolveOrdinal(LeadingNumber().Replace(name.Trim(), "$1 ")));

    // Reading the JSON.

    public static EventStore FromJson(JsonNode? root)
    {
        if (root is not JsonObject file)
        {
            throw new EventFormatException("The file is not a JSON object with meta and records.");
        }

        if (file["records"] is null && file["books"] is JsonArray collection)
        {
            return FromCollection(collection);
        }

        if (file["records"] is not JsonArray records)
        {
            throw new EventFormatException(file["entries"] is JsonArray
                ? "The file is a cross-reference map, not an events file."
                : "The file has no records list at its top level, nor a list of books each with its records.");
        }

        var meta = file["meta"] switch
        {
            null => new JsonObject(),
            JsonObject given => (JsonObject)given.DeepClone(),
            _ => throw new EventFormatException("The file's meta is not an object."),
        };

        var books = new JsonObject();
        switch (file["books"])
        {
            case null:
                break;
            case JsonObject given:
                foreach (var (key, value) in given)
                {
                    if (BookReferences.ResolveOrdinal(key) is not { } ordinal || BookReferences.Slug(ordinal) != key)
                    {
                        throw new EventFormatException($"The books list names {key}, which is not a book's slug (genesis, 1-samuel).");
                    }

                    books[key] = value is JsonObject description
                        ? description.DeepClone()
                        : throw new EventFormatException($"The description of {key} in the books list is not an object.");
                }

                break;
            default:
                throw new EventFormatException("The file's books is not an object.");
        }

        var rest = new JsonObject();
        foreach (var (key, value) in file)
        {
            if (!RootKeys.Contains(key))
            {
                rest[key] = value?.DeepClone();
            }
        }

        var flat = new List<EventRecord>();
        Walk(records, null, flat, "records");
        return new EventStore(meta, books, rest, flat);
    }

    /// <summary>
    /// Several models' files of books in one: each entry of <c>books</c> is a book's file (<c>book</c>, <c>meta</c>,
    /// <c>records</c>), its meta the book's description and any other key of it kept under <see cref="FileKeys"/>, as the
    /// file alone would give. The collection's own <c>meta</c> describes only the bundle and is not kept.
    /// </summary>
    private static EventStore FromCollection(JsonArray collection)
    {
        var books = new JsonObject();
        var flat = new List<EventRecord>();
        for (var index = 0; index < collection.Count; index++)
        {
            var at = $"books[{index}]";
            if (collection[index] is not JsonObject entry)
            {
                throw new EventFormatException($"{at} is not an object.");
            }

            var name = Text(entry, "book", at);
            var named = name is null ? at : $"the book {name}";
            if (entry["records"] is not JsonArray records)
            {
                throw new EventFormatException($"{named} has no records list.");
            }

            var start = flat.Count;
            Walk(records, null, flat, $"{at}.records");
            var read = EventChecks.BooksOf(flat[start..]).OfType<int>().ToList();
            var ordinal = ResolveBook(name)
                ?? (read.Count > 0 ? read[0] : null as int?)
                ?? throw new EventFormatException($"{named} is not a book of the Bible, and none of its records' verses names one.");
            var description = entry["meta"] switch
            {
                null => new JsonObject(),
                JsonObject given => (JsonObject)given.DeepClone(),
                _ => throw new EventFormatException($"The meta of {named} is not an object."),
            };
            var rest = new JsonObject();
            foreach (var (key, value) in entry)
            {
                if (!CollectionKeys.Contains(key))
                {
                    rest[key] = value?.DeepClone();
                }
            }

            if (rest.Count > 0)
            {
                description[FileKeys] = rest;
            }

            var slug = BookReferences.Slug(ordinal);
            if (books.ContainsKey(slug))
            {
                throw new EventFormatException($"The books list holds {BookReferences.Name(ordinal)} twice.");
            }

            books[slug] = description;
        }

        return new EventStore(new JsonObject(), books, new JsonObject(), flat) { Collection = true };
    }

    private static void Walk(JsonArray array, string? parent, List<EventRecord> into, string where)
    {
        for (var index = 0; index < array.Count; index++)
        {
            var at = $"{where}[{index}]";
            if (array[index] is not JsonObject record)
            {
                throw new EventFormatException($"{at} is not an object.");
            }

            var id = Text(record, "id", at) ?? string.Empty;
            var named = id.Length > 0 ? $"record {id}" : at;
            var verses = Part(record, "verses", named);
            var chronology = Part(record, "chronology", named);
            var location = Part(record, "location", named);

            var extra = new JsonObject();
            foreach (var (key, value) in record)
            {
                if (!RecordKeys.Contains(key))
                {
                    extra[key] = value?.DeepClone();
                }
            }

            Unknown(extra, "verses", verses, VerseKeys);
            Unknown(extra, "chronology", chronology, ChronologyKeys);
            Unknown(extra, "location", location, LocationKeys);

            into.Add(new EventRecord(
                id,
                parent,
                Text(record, "type", named),
                Text(record, "title", named),
                Text(record, "summary", named),
                Text(verses, "start", $"{named}, verses"),
                Text(verses, "end", $"{named}, verses"),
                Whole(record, "importance", named),
                Text(record, "importanceRationale", named),
                Whole(chronology, "amStart", $"{named}, chronology"),
                Whole(chronology, "amEnd", $"{named}, chronology"),
                Text(chronology, "precision", $"{named}, chronology"),
                Lines(chronology, "assumptions", $"{named}, chronology"),
                Text(location, "name", $"{named}, location"),
                Text(location, "verse", $"{named}, location"),
                Lines(record, "participants", named),
                Quotes(record, named),
                Lines(record, "crossReferences", named),
                Text(record, "confidence", named),
                Lines(record, "disputes", named),
                extra.Count == 0 ? null : extra.ToJsonString()));

            switch (record["children"])
            {
                case null:
                    break;
                case JsonArray children:
                    Walk(children, id, into, $"{named}, children");
                    break;
                default:
                    throw new EventFormatException($"The children of {named} are not a list.");
            }
        }
    }

    private static JsonObject? Part(JsonObject record, string key, string where) => record[key] switch
    {
        null => null,
        JsonObject part => part,
        _ => throw new EventFormatException($"The {key} of {where} is not an object."),
    };

    private static void Unknown(JsonObject extra, string key, JsonObject? part, string[] known)
    {
        if (part is null)
        {
            return;
        }

        var unknown = new JsonObject();
        foreach (var (name, value) in part)
        {
            if (!known.Contains(name))
            {
                unknown[name] = value?.DeepClone();
            }
        }

        if (unknown.Count > 0)
        {
            extra[key] = unknown;
        }
    }

    private static string? Text(JsonObject? owner, string key, string where) => owner?[key] switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => throw new EventFormatException($"The {key} of {where} is not text."),
    };

    private static long? Whole(JsonObject? owner, string key, string where)
    {
        switch (owner?[key])
        {
            case null:
                return null;
            case JsonValue value when value.GetValueKind() == JsonValueKind.Number:
                if (value.TryGetValue<long>(out var whole))
                {
                    return whole;
                }

                var number = value.GetValue<double>();
                if (Math.Abs(number) < 1e15 && Math.Floor(number) == number)
                {
                    return (long)number;
                }

                throw new EventFormatException($"The {key} of {where} is {number}, not a whole number.");
            default:
                throw new EventFormatException($"The {key} of {where} is not a number.");
        }
    }

    private static List<string> Lines(JsonObject? owner, string key, string where)
    {
        switch (owner?[key])
        {
            case null:
                return [];
            case JsonArray items:
                var lines = new List<string>(items.Count);
                foreach (var item in items)
                {
                    lines.Add(item is JsonValue value && value.TryGetValue<string>(out var text)
                        ? text
                        : throw new EventFormatException($"The {key} of {where} holds something that is not text."));
                }

                return lines;
            default:
                throw new EventFormatException($"The {key} of {where} is not a list.");
        }
    }

    private static List<EventQuote> Quotes(JsonObject record, string where)
    {
        switch (record["quotes"])
        {
            case null:
                return [];
            case JsonArray items:
                var quotes = new List<EventQuote>(items.Count);
                foreach (var item in items)
                {
                    if (item is not JsonObject quote)
                    {
                        throw new EventFormatException($"A quotation of {where} is not an object.");
                    }

                    var extra = new JsonObject();
                    foreach (var (key, value) in quote)
                    {
                        if (!QuoteKeys.Contains(key))
                        {
                            extra[key] = value?.DeepClone();
                        }
                    }

                    quotes.Add(new EventQuote(
                        Text(quote, "ref", $"a quotation of {where}"),
                        Text(quote, "text", $"a quotation of {where}"),
                        extra.Count == 0 ? null : extra.ToJsonString()));
                }

                return quotes;
            default:
                throw new EventFormatException($"The quotes of {where} are not a list.");
        }
    }

    // Writing the JSON.

    /// <summary>
    /// The store as the JSON schema writes it, children nested under their parents (the nearest record before a child
    /// with its parent's id) and each book's description under <c>books</c>, so that the export uploads back as it is.
    /// </summary>
    public static JsonObject ToJson(EventStore store)
    {
        var top = new JsonArray();
        var children = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var record in store.Records)
        {
            var node = Record(record);
            children[record.Id] = node["children"]!.AsArray();
            if (record.Parent is not null && children.TryGetValue(record.Parent, out var under))
            {
                under.Add(node);
            }
            else
            {
                top.Add(node);
            }
        }

        var file = new JsonObject { ["meta"] = store.Meta.DeepClone(), ["books"] = store.Books.DeepClone(), ["records"] = top };
        foreach (var (key, value) in store.Root)
        {
            file[key] = value?.DeepClone();
        }

        return file;
    }

    /// <summary>One record as the schema writes it, with an empty list of children.</summary>
    public static JsonObject Record(EventRecord record)
    {
        var extra = record.Extra is null ? new JsonObject() : JsonNode.Parse(record.Extra)!.AsObject();
        var node = new JsonObject
        {
            ["id"] = record.Id,
            ["type"] = record.Type,
            ["title"] = record.Title,
            ["summary"] = record.Summary,
            ["verses"] = Merged(new JsonObject { ["start"] = record.VerseStart, ["end"] = record.VerseEnd }, extra, "verses"),
            ["importance"] = record.Importance,
            ["importanceRationale"] = record.ImportanceRationale,
            ["chronology"] = Merged(new JsonObject
            {
                ["amStart"] = record.AmStart,
                ["amEnd"] = record.AmEnd,
                ["precision"] = record.Precision,
                ["assumptions"] = Strings(record.Assumptions),
            }, extra, "chronology"),
            ["location"] = record.LocationName is null && record.LocationVerse is null && extra["location"] is null
                ? null
                : Merged(new JsonObject { ["name"] = record.LocationName, ["verse"] = record.LocationVerse }, extra, "location"),
            ["participants"] = Strings(record.Participants),
            ["quotes"] = new JsonArray([.. record.Quotes.Select(Quote)]),
            ["crossReferences"] = Strings(record.CrossReferences),
            ["confidence"] = record.Confidence,
            ["disputes"] = Strings(record.Disputes),
        };

        foreach (var (key, value) in extra.ToList())
        {
            if (key is not ("verses" or "chronology" or "location"))
            {
                node[key] = value?.DeepClone();
            }
        }

        node["children"] = new JsonArray();
        return node;
    }

    private static JsonObject Merged(JsonObject part, JsonObject extra, string key)
    {
        if (extra[key] is JsonObject more)
        {
            foreach (var (name, value) in more)
            {
                part[name] = value?.DeepClone();
            }
        }

        return part;
    }

    private static JsonNode Quote(EventQuote quote)
    {
        var node = new JsonObject { ["ref"] = quote.Ref, ["text"] = quote.Text };
        if (quote.Extra is not null)
        {
            foreach (var (key, value) in JsonNode.Parse(quote.Extra)!.AsObject())
            {
                node[key] = value?.DeepClone();
            }
        }

        return node;
    }

    private static JsonArray Strings(IEnumerable<string> items) => new([.. items.Select(item => (JsonNode)JsonValue.Create(item))]);

    // The ESSX file.

    private sealed record ListRow(long Row, string Record, long Ordinal, string Value);

    private sealed record QuoteRow(long Row, string Record, long Ordinal, string? Ref, string? Text, string? Extra);

    private sealed record MetaRow(string Scope, string Key, string Value);

    /// <summary>The scope of the store's own description, of a book's (keyed by its slug), and of any other top-level key.</summary>
    private const string MetaScope = "meta";

    private const string BookScope = "book";

    private const string RootScope = "root";

    private static readonly ProductSchema<EventRecord> Records = new ProductSchema<EventRecord>()
        .Text("id", r => r.Id)
        .OptionalText("parent", r => r.Parent)
        .OptionalText("type", r => r.Type)
        .OptionalText("title", r => r.Title)
        .OptionalText("summary", r => r.Summary)
        .OptionalText("verse_start", r => r.VerseStart)
        .OptionalText("verse_end", r => r.VerseEnd)
        .OptionalInteger("importance", r => r.Importance)
        .OptionalText("importance_rationale", r => r.ImportanceRationale)
        .OptionalInteger("am_start", r => r.AmStart)
        .OptionalInteger("am_end", r => r.AmEnd)
        .OptionalText("precision", r => r.Precision)
        .OptionalText("location_name", r => r.LocationName)
        .OptionalText("location_verse", r => r.LocationVerse)
        .OptionalText("confidence", r => r.Confidence)
        .OptionalJson("extra", r => r.Extra)
        .Reads(row => new EventRecord(
            row.Text(0), row.TextOrNull(1), row.TextOrNull(2), row.TextOrNull(3), row.TextOrNull(4), row.TextOrNull(5),
            row.TextOrNull(6), row.IntegerOrNull(7), row.TextOrNull(8), row.IntegerOrNull(9), row.IntegerOrNull(10),
            row.TextOrNull(11), [], row.TextOrNull(12), row.TextOrNull(13), [], [], [], row.TextOrNull(14), [],
            row.JsonOrNull(15)));

    private static ProductSchema<ListRow> List(string value) => new ProductSchema<ListRow>()
        .Integer("row", r => r.Row)
        .Text("record", r => r.Record)
        .Integer("ordinal", r => r.Ordinal)
        .Text(value, r => r.Value)
        .Reads(row => new ListRow(row.Integer(0), row.Text(1), row.Integer(2), row.Text(3)));

    private static readonly ProductSchema<QuoteRow> QuoteRows = new ProductSchema<QuoteRow>()
        .Integer("row", r => r.Row)
        .Text("record", r => r.Record)
        .Integer("ordinal", r => r.Ordinal)
        .OptionalText("ref", r => r.Ref)
        .OptionalText("text", r => r.Text)
        .OptionalJson("extra", r => r.Extra)
        .Reads(row => new QuoteRow(row.Integer(0), row.Text(1), row.Integer(2), row.TextOrNull(3), row.TextOrNull(4), row.JsonOrNull(5)));

    private static readonly ProductSchema<MetaRow> MetaRows = new ProductSchema<MetaRow>()
        .Text("scope", r => r.Scope)
        .Text("key", r => r.Key)
        .Json("value", r => r.Value)
        .Reads(row => new MetaRow(row.Text(0), row.Text(1), row.Json(2)));

    /// <summary>The lists of a record, by the table and the column each is kept in.</summary>
    private static readonly (string Table, string Column, Func<EventRecord, IReadOnlyList<string>> Get)[] Lists =
    [
        ("assumptions", "text", r => r.Assumptions),
        ("participants", "name", r => r.Participants),
        ("cross_references", "target", r => r.CrossReferences),
        ("disputes", "text", r => r.Disputes),
    ];

    /// <summary>
    /// Writes the store into <paramref name="path"/> whole: beside it first, then moved over the old file, so a failed
    /// save leaves the previous one.
    /// </summary>
    public static void Write(string path, EventStore store)
    {
        var header = new ProductHeader($"{ProductStore.EssenthosFolder}/events/{StoreName}.essx", [], Producer);
        header.Notes.Add(new("schema", Schema));
        header.Notes.Add(new("books", string.Join(",", store.Books.Select(b => b.Key))));
        header.Notes.Add(new("saved", JsonFiles.Now()));

        using var file = EssxWriter.Create(path, header);
        var records = file.Table("records", Records);
        var lists = Lists.Select(list => (list.Get, Writer: file.Table(list.Table, List(list.Column)))).ToList();
        var quotes = file.Table("quotes", QuoteRows);
        var meta = file.Table("meta", MetaRows);
        for (var index = 0; index < store.Records.Count; index++)
        {
            var record = store.Records[index];
            var row = index + 1;
            records.Write(record);
            foreach (var (get, writer) in lists)
            {
                var items = get(record);
                for (var i = 0; i < items.Count; i++)
                {
                    writer.Write(new ListRow(row, record.Id, i + 1, items[i]));
                }
            }

            for (var i = 0; i < record.Quotes.Count; i++)
            {
                var quote = record.Quotes[i];
                quotes.Write(new QuoteRow(row, record.Id, i + 1, quote.Ref, quote.Text, quote.Extra));
            }
        }

        foreach (var (scope, part) in new[] { (MetaScope, store.Meta), (BookScope, store.Books), (RootScope, store.Root) })
        {
            foreach (var (key, value) in part)
            {
                meta.Write(new MetaRow(scope, key, value?.ToJsonString() ?? "null"));
            }
        }

        file.Complete();
    }

    /// <summary>The schema a stored events file says it has.</summary>
    public static string? SchemaOf(string path)
    {
        using var file = EssxReader.Open(path);
        return file.Header.Notes.FirstOrDefault(n => n.Key == "schema").Value;
    }

    public static EventStore Read(string path)
    {
        using var file = EssxReader.Open(path);
        if (file.Header.Notes.FirstOrDefault(n => n.Key == "schema").Value == SchemaPerBook)
        {
            throw new InvalidDataException($"{path} is a book's file of the first version; it is read only to be merged (ReadPerBook).");
        }

        var lists = Lists.ToDictionary(
            list => list.Table,
            list => file.Table(list.Table).Rows(List(list.Column))
                .GroupBy(row => row.Row)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.OrderBy(row => row.Ordinal).Select(row => row.Value)]));
        var quotes = file.Table("quotes").Rows(QuoteRows)
            .GroupBy(row => row.Row)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EventQuote>)[.. g.OrderBy(row => row.Ordinal).Select(row => new EventQuote(row.Ref, row.Text, row.Extra))]);

        IReadOnlyList<string> Of(string table, long row) => lists[table].GetValueOrDefault(row) ?? [];
        var records = file.Table("records").Rows(Records)
            .Select((record, index) => record with
            {
                Assumptions = Of("assumptions", index + 1),
                Participants = Of("participants", index + 1),
                CrossReferences = Of("cross_references", index + 1),
                Disputes = Of("disputes", index + 1),
                Quotes = quotes.GetValueOrDefault(index + 1) ?? [],
            })
            .ToList();

        var meta = new JsonObject();
        var books = new JsonObject();
        var root = new JsonObject();
        foreach (var row in file.Table("meta").Rows(MetaRows))
        {
            (row.Scope switch { BookScope => books, RootScope => root, _ => meta })[row.Key] = JsonNode.Parse(row.Value);
        }

        return new EventStore(meta, books, root, records);
    }

    // The first version's file of one book.

    private sealed record PerBookListRow(string Record, long Ordinal, string Value);

    private sealed record PerBookQuoteRow(string Record, long Ordinal, string? Ref, string? Text, string? Extra);

    private static ProductSchema<PerBookListRow> PerBookList(string value) => new ProductSchema<PerBookListRow>()
        .Text("record", r => r.Record)
        .Integer("ordinal", r => r.Ordinal)
        .Text(value, r => r.Value)
        .Reads(row => new PerBookListRow(row.Text(0), row.Integer(1), row.Text(2)));

    private static readonly ProductSchema<PerBookQuoteRow> PerBookQuotes = new ProductSchema<PerBookQuoteRow>()
        .Text("record", r => r.Record)
        .Integer("ordinal", r => r.Ordinal)
        .OptionalText("ref", r => r.Ref)
        .OptionalText("text", r => r.Text)
        .OptionalJson("extra", r => r.Extra)
        .Reads(row => new PerBookQuoteRow(row.Text(0), row.Integer(1), row.TextOrNull(2), row.TextOrNull(3), row.JsonOrNull(4)));

    /// <summary>
    /// A book's file of the first version (<c>events/&lt;book&gt;.essx</c>, schema 1): its records, its description
    /// (the uploaded file's <c>meta</c>) and any other top-level key it kept. Its ids were unique, so its lists are keyed by id.
    /// </summary>
    public static (JsonObject Meta, JsonObject Root, IReadOnlyList<EventRecord> Records) ReadPerBook(string path)
    {
        using var file = EssxReader.Open(path);
        var lists = Lists.ToDictionary(
            list => list.Table,
            list => file.Table(list.Table).Rows(PerBookList(list.Column))
                .GroupBy(row => row.Record, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.OrderBy(row => row.Ordinal).Select(row => row.Value)], StringComparer.Ordinal));
        var quotes = file.Table("quotes").Rows(PerBookQuotes)
            .GroupBy(row => row.Record, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EventQuote>)[.. g.OrderBy(row => row.Ordinal).Select(row => new EventQuote(row.Ref, row.Text, row.Extra))], StringComparer.Ordinal);

        IReadOnlyList<string> Of(string table, string id) => lists[table].GetValueOrDefault(id) ?? [];
        var records = file.Table("records").Rows(Records)
            .Select(record => record with
            {
                Assumptions = Of("assumptions", record.Id),
                Participants = Of("participants", record.Id),
                CrossReferences = Of("cross_references", record.Id),
                Disputes = Of("disputes", record.Id),
                Quotes = quotes.GetValueOrDefault(record.Id) ?? [],
            })
            .ToList();

        var meta = new JsonObject();
        var root = new JsonObject();
        foreach (var row in file.Table("meta").Rows(MetaRows))
        {
            (row.Scope == RootScope ? root : meta)[row.Key] = JsonNode.Parse(row.Value);
        }

        return (meta, root, records);
    }
}
