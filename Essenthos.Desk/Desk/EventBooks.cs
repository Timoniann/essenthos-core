using System.Text.Json;
using System.Text.Json.Nodes;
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
    string? Extra);

/// <param name="Meta">The file's <c>meta</c> object as it came.</param>
/// <param name="Root">Any other key of the file's top level, so nothing of it is lost.</param>
/// <param name="Records">Every record, parents before their children, siblings in their order.</param>
internal sealed record EventBook(JsonObject Meta, JsonObject Root, IReadOnlyList<EventRecord> Records);

/// <summary>A file the owner gave that is not an events file: said in a sentence naming where.</summary>
internal sealed class EventFormatException(string message) : Exception(message);

/// <summary>
/// The owner's events files in both their forms: the JSON a model writes and he uploads (schema v0.1: <c>meta</c>
/// and <c>records</c>, each record with its <c>children</c> nested), and the ESSX file the console keeps.
///
/// <para>
/// The ESSX file is one per book, <c>events/&lt;book&gt;.essx</c>, of seven tables: <c>records</c> (one row per record
/// in the book's order, a child naming its <c>parent</c>), the record's lists as tables of their own keyed by record
/// and ordinal (<c>assumptions</c>, <c>participants</c>, <c>quotes</c>, <c>cross_references</c>, <c>disputes</c>), and
/// <c>meta</c> (the file's own description, each value as JSON). Verses are kept as the file writes them
/// (<c>Genesis 1:1</c>); a load into the corpus reads them into keys.
/// </para>
/// </summary>
internal static class EventFiles
{
    /// <summary>What the stored file says it is, beside the product path.</summary>
    public const string Schema = "essenthos-events 1";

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

    private static readonly string[] RootKeys = ["meta", "records"];

    // Reading the JSON.

    public static EventBook FromJson(JsonNode? root)
    {
        if (root is not JsonObject file)
        {
            throw new EventFormatException("The file is not a JSON object with meta and records.");
        }

        if (file["records"] is not JsonArray records)
        {
            throw new EventFormatException("The file has no records list at its top level.");
        }

        var meta = file["meta"] switch
        {
            null => new JsonObject(),
            JsonObject given => (JsonObject)given.DeepClone(),
            _ => throw new EventFormatException("The file's meta is not an object."),
        };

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
        return new EventBook(meta, rest, flat);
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

    /// <summary>The book as the JSON schema writes it, children nested under their parents.</summary>
    public static JsonObject ToJson(EventBook book)
    {
        var top = new JsonArray();
        var children = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var record in book.Records)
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

        var file = new JsonObject { ["meta"] = book.Meta.DeepClone(), ["records"] = top };
        foreach (var (key, value) in book.Root)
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

    private sealed record ListRow(string Record, long Ordinal, string Value);

    private sealed record QuoteRow(string Record, long Ordinal, string? Ref, string? Text, string? Extra);

    private sealed record MetaRow(string Scope, string Key, string Value);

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
        .Text("record", r => r.Record)
        .Integer("ordinal", r => r.Ordinal)
        .Text(value, r => r.Value)
        .Reads(row => new ListRow(row.Text(0), row.Integer(1), row.Text(2)));

    private static readonly ProductSchema<QuoteRow> QuoteRows = new ProductSchema<QuoteRow>()
        .Text("record", r => r.Record)
        .Integer("ordinal", r => r.Ordinal)
        .OptionalText("ref", r => r.Ref)
        .OptionalText("text", r => r.Text)
        .OptionalJson("extra", r => r.Extra)
        .Reads(row => new QuoteRow(row.Text(0), row.Integer(1), row.TextOrNull(2), row.TextOrNull(3), row.JsonOrNull(4)));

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
    /// Writes the book into <paramref name="path"/> whole: beside it first, then moved over the old file, so a failed
    /// save leaves the previous one.
    /// </summary>
    public static void Write(string path, string book, EventBook events)
    {
        var header = new ProductHeader($"{ProductStore.EssenthosFolder}/events/{book}.essx", [], Producer);
        header.Notes.Add(new("schema", Schema));
        header.Notes.Add(new("book", book));
        header.Notes.Add(new("saved", JsonFiles.Now()));
        if (events.Meta["schemaVersion"] is JsonValue version && version.TryGetValue<string>(out var given))
        {
            header.Notes.Add(new("source-schema", given));
        }

        using var file = EssxWriter.Create(path, header);
        var records = file.Table("records", Records);
        var lists = Lists.Select(list => (list.Get, Writer: file.Table(list.Table, List(list.Column)))).ToList();
        var quotes = file.Table("quotes", QuoteRows);
        var meta = file.Table("meta", MetaRows);
        foreach (var record in events.Records)
        {
            records.Write(record);
            foreach (var (get, writer) in lists)
            {
                var items = get(record);
                for (var i = 0; i < items.Count; i++)
                {
                    writer.Write(new ListRow(record.Id, i + 1, items[i]));
                }
            }

            for (var i = 0; i < record.Quotes.Count; i++)
            {
                var quote = record.Quotes[i];
                quotes.Write(new QuoteRow(record.Id, i + 1, quote.Ref, quote.Text, quote.Extra));
            }
        }

        foreach (var (key, value) in events.Meta)
        {
            meta.Write(new MetaRow("meta", key, value?.ToJsonString() ?? "null"));
        }

        foreach (var (key, value) in events.Root)
        {
            meta.Write(new MetaRow("root", key, value?.ToJsonString() ?? "null"));
        }

        file.Complete();
    }

    public static EventBook Read(string path)
    {
        using var file = EssxReader.Open(path);
        var lists = Lists.ToDictionary(
            list => list.Table,
            list => file.Table(list.Table).Rows(List(list.Column))
                .GroupBy(row => row.Record, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.OrderBy(row => row.Ordinal).Select(row => row.Value)], StringComparer.Ordinal));
        var quotes = file.Table("quotes").Rows(QuoteRows)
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
            (row.Scope == "root" ? root : meta)[row.Key] = JsonNode.Parse(row.Value);
        }

        return new EventBook(meta, root, records);
    }
}
