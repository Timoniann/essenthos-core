using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Essenthos.Core.Corpus;
using Essenthos.Core.Pages;
using Essenthos.Core.Strong;

namespace Essenthos.Core.Ai;

/// <summary>
/// What one tool call gave back: the text the model reads, a line of English for the admins, the same
/// as figures for the reader's trace, the site pages it named, and of those the ones it found by
/// searching, among which the answer chooses.
/// </summary>
public sealed record ToolOutcome(
    string Content,
    string Summary,
    IReadOnlyList<string> Urls,
    bool IsError = false,
    AiStepResult? Result = null,
    IReadOnlyList<ToolFound>? Found = null);

/// <summary>A page a search turned up: a verse a verse search found, a record a record search found.</summary>
/// <param name="Unit">One of <see cref="AiFoundUnits"/>.</param>
/// <param name="Match">For a verse search's hit, how it held the words: <c>phrase</c> side by side, <c>all</c> every word apart, <c>most</c> most of them.</param>
public sealed record ToolFound(string Url, string Unit, AiVerse? Verse = null, string? Match = null);

/// <summary>The tools the AI search may call, and how a call is carried out.</summary>
public interface ISearchTools
{
    IReadOnlyList<ModelTool> Definitions { get; }

    /// <param name="language">The reader's language, which every tool that names things is given; the model never chooses it.</param>
    Task<ToolOutcome> Call(string name, JsonElement input, string language, CancellationToken cancellationToken);
}

/// <summary>
/// The site's read endpoints as tools: each asks one endpoint through <see cref="ILocalApi"/> and keeps
/// only what a question needs, short enough that a few rounds stay far under the price step at 100k
/// tokens, with the address of the page that shows the same thing. Every list is cut to a few items
/// and says how many more there are; the model is told to narrow its question rather than page.
/// </summary>
public sealed partial class SearchTools(ILocalApi api) : ISearchTools
{
    /// <summary>The name of the tool that ends a search with the answer and the cards.</summary>
    public const string Answer = "answer";

    /// <summary>The most characters one tool result gives the model.</summary>
    public const int MostCharacters = 6000;

    private const int MostVerses = 20;

    private static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public IReadOnlyList<ModelTool> Definitions { get; } = Read(ToolDefinitions);

    public async Task<ToolOutcome> Call(string name, JsonElement input, string language, CancellationToken cancellationToken)
    {
        try
        {
            return name switch
            {
                "list_texts" => await ListTexts(input, cancellationToken),
                "get_verses" => await GetVerses(input, cancellationToken),
                "search_verses" => await SearchVerses(input, cancellationToken),
                "strong_search" => await StrongSearch(input, language, cancellationToken),
                "strong_entry" => await StrongEntry(input, language, cancellationToken),
                "strong_renderings" => await StrongRenderings(input, cancellationToken),
                "word_originals" => await WordOriginals(input, language, cancellationToken),
                "verse_word_links" => await VerseWordLinks(input, cancellationToken),
                "search_records" => await SearchRecords(input, language, cancellationToken),
                "get_record" => await GetRecord(input, language, cancellationToken),
                "events" => await Events(input, language, cancellationToken),
                "family" => await Family(input, language, cancellationToken),
                _ => Refused($"There is no tool \"{name}\"."),
            };
        }
        catch (ToolInputException e)
        {
            return Refused(e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // One tool failing is one refused call the model can read and work around, never a failed search.
            return Refused($"The tool failed: {e.GetType().Name}. Try another way.") with { Summary = $"failed: {e.GetType().Name}: {Cut(e.Message, 200)}" };
        }
    }

    private async Task<ToolOutcome> ListTexts(JsonElement input, CancellationToken cancellationToken)
    {
        var language = Optional(input, "language")?.ToLowerInvariant();
        var answer = await api.Get("/v1/corpora", null, "brief=true", cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var texts = new JsonArray();
        var urls = new List<string>();
        foreach (var text in Items(answer.Json()))
        {
            var code = Str(text, "language");
            if (language is not null && code != language)
            {
                continue;
            }

            var id = Str(text, "id")!;
            var url = $"/texts/{id}";
            urls.Add(url);
            texts.Add(new JsonObject
            {
                ["id"] = id,
                ["name"] = Str(text, "name"),
                ["language"] = code,
                ["kind"] = Str(text, "kind"),
                ["books"] = text.TryGetProperty("coverage", out var coverage) && coverage.TryGetProperty("books", out var books) ? books.GetArrayLength() : 0,
                ["url"] = url,
            });
        }

        return Done(new JsonObject { ["texts"] = texts }, $"{texts.Count} texts{(language is null ? "" : " in " + language)}", urls,
            new AiStepResult(AiStepKinds.Texts) { Count = texts.Count });
    }

    private async Task<ToolOutcome> GetVerses(JsonElement input, CancellationToken cancellationToken)
    {
        var text = Required(input, "text");
        var addresses = Expand(Required(input, "verses"));
        var answer = await api.Get("/v1/verses", null, Query(("corpus", text), ("verses", string.Join(',', addresses))), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var verses = new JsonArray();
        var urls = new List<string>();
        var found = new List<ToolFound>();
        foreach (var verse in Items(json))
        {
            var (slug, name) = Book(verse);
            var chapter = Int(verse, "chapter");
            var number = Int(verse, "verse");
            var url = PageAddress.SingleVersePath(BookReferences.ResolveOrdinal(slug) ?? 0, chapter, number);
            urls.Add(url);
            found.Add(new ToolFound(url, AiFoundUnits.Verse, Verse(verse, chapter, number)));
            verses.Add(new JsonObject { ["ref"] = $"{name} {chapter}:{number}", ["text"] = Str(verse, "text"), ["url"] = url });
        }

        var result = new JsonObject { ["text"] = Str(json, "corpus"), ["verses"] = verses };
        if (json.TryGetProperty("missing", out var missing) && missing.GetArrayLength() > 0)
        {
            result["missing"] = JsonNode.Parse(missing.GetRawText());
        }

        return Done(result, $"{verses.Count} verses of {text}", urls,
            new AiStepResult(AiStepKinds.VersesRead) { Count = verses.Count, Text = Str(json, "corpus") ?? text }, found);
    }

    private async Task<ToolOutcome> SearchVerses(JsonElement input, CancellationToken cancellationToken)
    {
        var text = Required(input, "text");
        var query = Required(input, "query");
        var book = Optional(input, "book");
        var answer = await api.Get("/v1/search", null, Query(("q", query), ("corpus", text), ("book", book), ("take", "10")), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var hits = new JsonArray();
        var searchUrl = "/search?" + Query(("q", query), ("corpus", text), ("book", book));
        var urls = new List<string> { searchUrl };
        var found = new List<ToolFound>();
        foreach (var hit in Items(json))
        {
            var (slug, name) = Book(hit);
            var chapter = hit.TryGetProperty("canonicalChapter", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : Int(hit, "chapter");
            var verse = hit.TryGetProperty("canonicalVerse", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : Int(hit, "verse");
            var url = PageAddress.SingleVersePath(BookReferences.ResolveOrdinal(slug) ?? 0, chapter, verse);
            urls.Add(url);
            found.Add(new ToolFound(url, AiFoundUnits.Verse, Verse(hit, Int(hit, "chapter"), Int(hit, "verse")), Str(hit, "match")));
            hits.Add(new JsonObject
            {
                ["ref"] = $"{name} {Int(hit, "chapter")}:{Int(hit, "verse")}",
                ["text"] = Tags().Replace(Str(hit, "snippet") ?? "", ""),
                ["url"] = url,
            });
        }

        var total = Int(json, "total");
        var result = new JsonObject
        {
            ["total"] = total,
            ["counts"] = "verses holding the words, not how many times a word occurs (that is word_originals)",
            ["verses"] = hits,
            ["searchUrl"] = searchUrl,
        };
        if (total > hits.Count)
        {
            result["more"] = $"{total - hits.Count} more verses on the search page";
        }

        if (json.TryGetProperty("partial", out var partial) && partial.ValueKind == JsonValueKind.True)
        {
            result["partial"] = "no verse holds every word; these hold most of them";
        }

        if (Str(json, "suggestion") is { } suggestion)
        {
            result["suggestion"] = suggestion;
        }

        return Done(result, $"\"{query}\" in {text}: {total} verses", urls,
            new AiStepResult(AiStepKinds.VersesFound) { Count = total, Text = text }, found);
    }

    private async Task<ToolOutcome> StrongSearch(JsonElement input, string language, CancellationToken cancellationToken)
    {
        var query = Required(input, "query");
        var text = Optional(input, "text");
        var original = Optional(input, "original") switch
        {
            "greek" => "greek",
            "hebrew" => "hebrew",
            _ => null,
        };
        var answer = await api.Get("/v1/strong", null,
            Query(("query", query), ("corpus", text), ("language", original), ("prose", language), ("take", "8")), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var entries = new JsonArray();
        var urls = new List<string>();
        foreach (var entry in Items(json))
        {
            var number = Str(entry, "strongNumber")!;
            var url = $"/strong/{number}";
            urls.Add(url);
            entries.Add(new JsonObject
            {
                ["number"] = number,
                ["lemma"] = Str(entry, "lemma"),
                ["transliteration"] = Str(entry, "transliteration"),
                ["definition"] = Cut(Translated(entry, "definition") ?? Str(entry, "definition"), 200),
                ["url"] = url,
            });
        }

        var total = Int(json, "total");
        var result = new JsonObject { ["total"] = total, ["entries"] = entries };
        if (total > entries.Count)
        {
            result["more"] = $"{total - entries.Count} more entries; search with a more exact word";
        }

        return Done(result, $"\"{query}\": {total} entries", urls,
            new AiStepResult(AiStepKinds.Entries) { Count = total }, urls.Select(u => new ToolFound(u, AiFoundUnits.Entry)).ToList());
    }

    private async Task<ToolOutcome> StrongEntry(JsonElement input, string language, CancellationToken cancellationToken)
    {
        var number = StrongNumber(input);
        var answer = await api.Get("/v1/strong/{number}", new Dictionary<string, string> { ["number"] = number }, Query(("language", language)), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var entry = answer.Json();
        var url = $"/strong/{Str(entry, "strongNumber")}";
        var result = new JsonObject
        {
            ["number"] = Str(entry, "strongNumber"),
            ["lemma"] = Str(entry, "lemma"),
            ["transliteration"] = Str(entry, "transliteration"),
            ["definition"] = Cut(Str(entry, "definition"), 400),
            ["kjvDefinition"] = Cut(Str(entry, "kjvDefinition"), 200),
            ["derivation"] = Cut(Str(entry, "derivation"), 200),
            ["url"] = url,
        };
        if (Translated(entry, "definition") is { } translated)
        {
            result["definitionInReaderLanguage"] = Cut(translated, 400);
        }

        var related = new JsonArray();
        foreach (var relation in Array(entry, "relations").Take(8))
        {
            related.Add($"{Str(relation, "kind")} {Str(relation, "number")} {Str(relation, "lemma")}");
        }

        foreach (var counterpart in Array(entry, "counterparts").Take(6))
        {
            related.Add($"counterpart {Str(counterpart, "number")} {Str(counterpart, "lemma")}");
        }

        if (related.Count > 0)
        {
            result["related"] = related;
        }

        return Done(result, $"{Str(entry, "strongNumber")} {Str(entry, "lemma")}", [url],
            new AiStepResult(AiStepKinds.Entry) { Number = Str(entry, "strongNumber"), Lemma = Str(entry, "lemma") });
    }

    private async Task<ToolOutcome> StrongRenderings(JsonElement input, CancellationToken cancellationToken)
    {
        var number = StrongNumber(input);
        var text = Required(input, "text");
        var word = Optional(input, "word");
        var answer = await api.Get("/v1/strong/{number}/renderings", new Dictionary<string, string> { ["number"] = number },
            Query(("corpus", text), ("take", "200")), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var corpus = Str(json, "corpus") ?? text;
        var url = "/strong/" + number + "?" + Query(("corpus", corpus));
        var urls = new List<string> { url };
        var renderings = Array(json, "renderings").Select(r => (Text: Str(r, "text") ?? "", Count: Int(r, "count"))).ToList();
        var shown = new JsonArray();
        foreach (var (rendered, count) in renderings.Take(25))
        {
            shown.Add($"{rendered} ×{count}");
        }

        var result = new JsonObject
        {
            ["number"] = number,
            ["text"] = corpus,
            ["occurrences"] = Int(json, "occurrences"),
            ["rendered"] = Int(json, "reached"),
            ["unrendered"] = Int(json, "unrendered"),
            ["countedIn"] = Str(json, "witness"),
            ["renderings"] = shown,
            ["url"] = url,
        };
        if (renderings.Count > shown.Count)
        {
            result["more"] = $"{renderings.Count - shown.Count} rarer renderings not listed";
        }

        if (word is { Length: > 0 })
        {
            var exactly = renderings.Where(r => string.Equals(r.Text, word, StringComparison.OrdinalIgnoreCase)).Sum(r => r.Count);
            var containing = renderings.Where(r => r.Text.Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();
            var wordUrl = "/strong/" + number + "?" + Query(("corpus", corpus), ("rendered", word));
            urls.Add(wordUrl);
            result["word"] = new JsonObject
            {
                ["word"] = word,
                ["exactly"] = exactly,
                ["containingIt"] = containing.Sum(r => r.Count),
                ["renderingsContainingIt"] = string.Join(", ", containing.Select(r => $"{r.Text} ×{r.Count}")),
                ["url"] = wordUrl,
            };
        }

        return Done(result, $"{number} in {corpus}: {Int(json, "occurrences")} occurrences, {renderings.Count} renderings", urls,
            new AiStepResult(AiStepKinds.Renderings) { Number = number, Text = corpus, Occurrences = Int(json, "occurrences"), Count = renderings.Count });
    }

    private async Task<ToolOutcome> WordOriginals(JsonElement input, string language, CancellationToken cancellationToken)
    {
        var text = Required(input, "text");
        var word = Required(input, "word");
        var exact = input.TryGetProperty("exact", out var e) && e.ValueKind == JsonValueKind.True;
        var answer = await api.Get("/v1/renderings", null,
            Query(("corpus", text), ("word", word), ("exact", exact ? "true" : null), ("prose", language)), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var corpus = Str(json, "corpus") ?? text;
        var url = "/concordance?" + Query(("corpus", corpus), ("word", word), ("exact", exact ? "true" : null));
        var urls = new List<string> { url };
        var forms = new JsonArray();
        foreach (var form in Array(json, "forms").Take(15))
        {
            forms.Add($"{Str(form, "text")} ×{Int(form, "count")}");
        }

        var witnesses = new JsonArray();
        foreach (var witness in Array(json, "witnesses").Take(3))
        {
            var originals = new JsonArray();
            foreach (var original in Array(witness, "originals").Take(8))
            {
                var number = Str(original, "strongNumber");
                if (number is not null)
                {
                    urls.Add($"/strong/{number}?" + Query(("corpus", corpus)));
                }

                originals.Add($"{number} {Str(original, "lemma")} ({Cut(Translated(original, "definition") ?? Str(original, "definition"), 80)}) ×{Int(original, "occurrences")}");
            }

            witnesses.Add(new JsonObject
            {
                ["original"] = Str(witness, "corpus"),
                ["occurrencesLinked"] = Int(witness, "reached"),
                ["originals"] = originals,
            });
        }

        var result = new JsonObject
        {
            ["text"] = corpus,
            ["word"] = word,
            ["formsCounted"] = exact ? "only this spelling" : "every form of the word",
            ["occurrences"] = Int(json, "occurrences"),
            ["forms"] = forms,
            ["translates"] = witnesses,
            ["url"] = url,
        };
        return Done(result, $"\"{word}\" in {corpus}: {Int(json, "occurrences")} occurrences", urls,
            new AiStepResult(AiStepKinds.Occurrences) { Text = corpus, Count = Int(json, "occurrences") });
    }

    private async Task<ToolOutcome> VerseWordLinks(JsonElement input, CancellationToken cancellationToken)
    {
        var text = Required(input, "text");
        var address = VerseAddress.Parse(Required(input, "verse")) ?? throw new ToolInputException("Write the verse as book:chapter:verse, as john:3:16.");
        var original = Optional(input, "original") ?? (address.Book <= 39 ? "BHSA" : address.Book <= 66 ? "NESTLE1904" : "GRCBRENT");
        var slug = BookReferences.Slug(address.Book);
        var answer = await api.Get("/v1/parallel/{book}/{chapter}",
            new Dictionary<string, string> { ["book"] = slug, ["chapter"] = address.Chapter.ToString(CultureInfo.InvariantCulture) },
            Query(("corpora", $"{text},{original}")), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var verse = Array(json, "verses").FirstOrDefault(v => Int(v, "number") == address.Verse);
        if (verse.ValueKind != JsonValueKind.Object || !verse.TryGetProperty("texts", out var texts))
        {
            return Refused($"{BookReferences.Name(address.Book)} {address.Chapter}:{address.Verse} is not in {text}.");
        }

        var originalWords = new Dictionary<long, (string Text, string? Strong)>();
        if (TextKey(texts, original) is { } originalKey)
        {
            foreach (var word in Array(texts.GetProperty(originalKey), "words"))
            {
                originalWords[word.GetProperty("id").GetInt64()] = (Str(word, "text") ?? "", Str(word, "strongNo"));
            }
        }

        var words = new JsonArray();
        if (TextKey(texts, text) is { } textKey)
        {
            foreach (var word in Array(texts.GetProperty(textKey), "words"))
            {
                var linked = Array(word, "originalWordIds")
                    .Select(id => originalWords.TryGetValue(id.GetInt64(), out var w) ? w : default)
                    .Where(w => w.Text is not null)
                    .ToList();
                var line = Str(word, "text") ?? "";
                if (linked.Count > 0)
                {
                    var strongs = linked.Select(w => w.Strong).Where(s => s is not null).Distinct();
                    line += " = " + string.Join(" ", linked.Select(w => w.Text)) + $" [{string.Join(",", strongs)}] ({Str(word, "mappingProvenance")})";
                }
                else if (Str(word, "renderedStrong") is { } strong)
                {
                    line += $" [{strong}]";
                }

                words.Add(line);
            }
        }

        var url = PageAddress.SingleVersePath(address.Book, address.Chapter, address.Verse);
        var result = new JsonObject
        {
            ["verse"] = $"{BookReferences.Name(address.Book)} {address.Chapter}:{address.Verse}",
            ["text"] = text,
            ["original"] = original,
            ["words"] = words,
            ["note"] = "each line: the word = the original words a link joins it to [Strong numbers] (how the link was made); a word with no '=' has no link",
            ["url"] = url,
        };
        return Done(result, $"{BookReferences.Name(address.Book)} {address.Chapter}:{address.Verse}: {words.Count} words of {text} against {original}", [url],
            new AiStepResult(AiStepKinds.VerseWords)
            {
                Count = words.Count,
                Text = text,
                Original = original,
                Verse = new AiVerse(address.Book, slug, BookReferences.Name(address.Book), address.Chapter, address.Verse),
            });
    }

    private async Task<ToolOutcome> SearchRecords(JsonElement input, string language, CancellationToken cancellationToken)
    {
        var query = Required(input, "query");
        var kind = Optional(input, "kind");
        var answer = await api.Get("/v1/entities", null,
            Query(("q", query), ("kind", kind), ("language", language), ("sort", "verses"), ("take", "8")), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var records = new JsonArray();
        var urls = new List<string>();
        foreach (var record in Items(json))
        {
            var slug = Str(record, "slug")!;
            var url = PageAddress.TargetPath(Str(record, "kind") ?? "", slug);
            if (url is not null)
            {
                urls.Add(url);
            }

            records.Add(new JsonObject
            {
                ["slug"] = slug,
                ["kind"] = Str(record, "kind"),
                ["name"] = Str(record, "localName") ?? Str(record, "name"),
                ["who"] = Cut(Str(record, "localDistinguisher") ?? Str(record, "distinguisher") ?? LineText(record), 160),
                ["verses"] = Int(record, "references"),
                ["url"] = url,
            });
        }

        var total = Int(json, "total");
        var result = new JsonObject { ["total"] = total, ["records"] = records };
        if (total > records.Count)
        {
            result["more"] = $"{total - records.Count} more records with that name";
        }

        return Done(result, $"\"{query}\": {total} records", urls,
            new AiStepResult(AiStepKinds.Records) { Count = total }, urls.Select(u => new ToolFound(u, AiFoundUnits.Record)).ToList());
    }

    private async Task<ToolOutcome> GetRecord(JsonElement input, string language, CancellationToken cancellationToken)
    {
        var slug = Required(input, "slug");
        var answer = await api.Get("/v1/entities/{slug}", new Dictionary<string, string> { ["slug"] = slug }, Query(("language", language)), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var record = answer.Json();
        slug = Str(record, "slug") ?? slug;
        var kind = Str(record, "kind") ?? "";
        var name = Str(record, "localName") ?? Str(record, "name") ?? slug;
        var url = PageAddress.TargetPath(kind, slug);
        var urls = new List<string>();
        if (url is not null)
        {
            urls.Add(url);
        }

        var result = new JsonObject
        {
            ["slug"] = slug,
            ["kind"] = kind,
            ["name"] = name,
            ["who"] = Cut(Str(record, "localDistinguisher") ?? Str(record, "distinguisher"), 200),
            ["descriptor"] = Cut(Parts(record, "descriptor"), 300),
            ["verses"] = Int(record, "references"),
            ["url"] = url,
        };
        foreach (var field in new[] { "sex", "tribe", "placeKind", "modernEquivalent", "localModernEquivalent" })
        {
            if (Str(record, field) is { } value)
            {
                result[field] = value;
            }
        }

        var names = new JsonArray();
        foreach (var alias in Array(record, "names").Take(6))
        {
            names.Add(string.Join(" / ", new[] { Str(alias, "localLabel") ?? Str(alias, "label"), Str(alias, "hebrew"), Str(alias, "greek") }.Where(s => s is not null))
                + ((Str(alias, "localMeaning") ?? Str(alias, "meaning")) is { } meaning ? $" (meaning: {meaning})" : ""));
        }

        if (names.Count > 0)
        {
            result["names"] = names;
        }

        var relationships = Array(record, "relationships").ToList();
        var lines = new JsonArray();
        foreach (var relation in relationships.Take(40))
        {
            var other = $"{Str(relation, "name")} [{Str(relation, "slug")}]";
            var type = Str(relation, "type");
            lines.Add((relation.TryGetProperty("inward", out var inward) && inward.ValueKind == JsonValueKind.True
                ? $"{other} is {type} {name}"
                : $"{name} is {type} {other}") + Reference(relation));
            if (PageAddress.TargetPath(Str(relation, "kind") ?? "", Str(relation, "slug") ?? "") is { } related)
            {
                urls.Add(related);
            }
        }

        if (lines.Count > 0)
        {
            result["relationships"] = lines;
            if (relationships.Count > lines.Count)
            {
                result["moreRelationships"] = relationships.Count - lines.Count;
            }
        }

        var events = new JsonArray();
        foreach (var happened in Array(record, "events").Take(15))
        {
            var eventSlug = Str(happened, "slug");
            if (eventSlug is not null)
            {
                urls.Add($"/events/{eventSlug}");
            }

            events.Add($"{Str(happened, "name")}{Year(happened)} [{eventSlug}]");
        }

        if (events.Count > 0)
        {
            result["events"] = events;
        }

        var known = new JsonArray();
        foreach (var item in Array(record, "knownFor").Take(8))
        {
            known.Add(Str(item, "text"));
        }

        if (known.Count > 0)
        {
            result["knownFor"] = known;
        }

        if (lines.Count > 0)
        {
            result["relatedPages"] = "a related record's page is /people/<slug> for a person, /places/<slug> for a place, /peoples/<slug> for a people";
        }

        if (kind == "person")
        {
            var tree = "/family-tree?" + Query(("person", slug));
            urls.Add(tree);
            result["familyTreeUrl"] = tree;
        }

        return Done(result, $"{name} ({kind}): {lines.Count} relationships, {events.Count} events", urls,
            new AiStepResult(AiStepKinds.Record) { Name = name, Relationships = relationships.Count, Events = events.Count });
    }

    private async Task<ToolOutcome> Events(JsonElement input, string language, CancellationToken cancellationToken)
    {
        var person = Optional(input, "record");
        var query = Optional(input, "query");
        if (person is null && query is null)
        {
            throw new ToolInputException("Name a record (its slug) or words of the event's name.");
        }

        var answer = await api.Get("/v1/events", null,
            Query(("entity", person), ("q", query), ("language", language), ("take", "15")), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var json = answer.Json();
        var events = new JsonArray();
        var urls = new List<string>();
        foreach (var happened in Items(json))
        {
            var slug = Str(happened, "slug");
            var url = $"/events/{slug}";
            urls.Add(url);
            var dates = string.Join("; ", Array(happened, "dates").Select(d => $"{Str(d, "name")}: {Int(d, "bceYear")} {Str(d, "era")}"));
            events.Add(new JsonObject
            {
                ["slug"] = slug,
                ["name"] = Str(happened, "localName") ?? Str(happened, "name"),
                ["kind"] = Str(happened, "kind"),
                ["where"] = Str(happened, "localLocation") ?? Str(happened, "location"),
                ["verse"] = Reference(happened).Trim(' ', '(', ')'),
                ["dates"] = dates.Length > 0 ? dates : null,
                ["url"] = url,
            });
        }

        var total = Int(json, "total");
        var result = new JsonObject { ["total"] = total, ["events"] = events };
        if (total > events.Count)
        {
            result["more"] = $"{total - events.Count} more events";
        }

        return Done(result, $"events of {person ?? query}: {total}", urls,
            new AiStepResult(AiStepKinds.Events) { Count = total }, urls.Select(u => new ToolFound(u, AiFoundUnits.Event)).ToList());
    }

    private async Task<ToolOutcome> Family(JsonElement input, string language, CancellationToken cancellationToken)
    {
        var slug = Required(input, "record");
        var answer = await api.Get("/v1/entities/family", null, Query(("slugs", slug), ("language", language)), cancellationToken);
        if (!answer.Ok)
        {
            return Refused(answer.Problem());
        }

        var person = Array(answer.Json(), "people").FirstOrDefault();
        if (person.ValueKind != JsonValueKind.Object)
        {
            return Refused($"No person is called \"{slug}\".");
        }

        var ties = Array(person, "ties").ToList();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var others = ties.Select(t => Str(t, "slug")).OfType<string>().Distinct().Take(60).ToList();
        if (others.Count > 0)
        {
            var relatives = await api.Get("/v1/entities/family", null, Query(("slugs", string.Join(',', others)), ("language", language)), cancellationToken);
            if (relatives.Ok)
            {
                foreach (var relative in Array(relatives.Json(), "people"))
                {
                    names[Str(relative, "slug")!] = Str(relative, "localName") ?? Str(relative, "name") ?? "";
                }
            }
        }

        var name = Str(person, "localName") ?? Str(person, "name") ?? slug;
        var lines = new JsonArray();
        foreach (var tie in ties.Take(60))
        {
            var other = Str(tie, "slug") ?? "";
            var named = $"{names.GetValueOrDefault(other, other)} [{other}]";
            var type = Str(tie, "type");
            lines.Add((tie.TryGetProperty("inward", out var inward) && inward.ValueKind == JsonValueKind.True
                ? $"{named} is {type} {name}"
                : $"{name} is {type} {named}") + Reference(tie));
        }

        var url = "/family-tree?" + Query(("person", slug));
        var result = new JsonObject
        {
            ["person"] = name,
            ["slug"] = slug,
            ["ties"] = lines,
            ["url"] = url,
            ["relativePage"] = "/people/<slug>",
        };
        if (ties.Count > lines.Count)
        {
            result["more"] = $"{ties.Count - lines.Count} more ties on the family tree";
        }

        return Done(result, $"{name}: {ties.Count} family ties",
            [url, $"/people/{slug}", .. ties.Take(60).Select(t => Str(t, "slug")).OfType<string>().Select(other => $"/people/{other}")],
            new AiStepResult(AiStepKinds.Family) { Name = name, Count = ties.Count });
    }

    private static ToolOutcome Done(JsonObject result, string summary, IReadOnlyList<string> urls, AiStepResult step, IReadOnlyList<ToolFound>? found = null)
    {
        var text = result.ToJsonString(Compact);
        if (text.Length > MostCharacters)
        {
            text = text[..MostCharacters] + "… [cut here: the result was longer; ask a narrower question]";
        }

        return new ToolOutcome(text, summary, urls.Distinct().ToList(), Result: step, Found: found ?? []);
    }

    /// <summary>A verse as its text numbers it, its book by the canon's ordinal and the frame's name.</summary>
    private static AiVerse Verse(JsonElement json, int chapter, int verse)
    {
        var (slug, name) = Book(json);
        var ordinal = json.TryGetProperty("book", out var book) && Int(book, "ordinal") is > 0 and var given
            ? given
            : BookReferences.ResolveOrdinal(slug) ?? 0;
        return new AiVerse(ordinal, slug, name, chapter, verse);
    }

    private static ToolOutcome Refused(string message) =>
        new(JsonSerializer.Serialize(new { error = message }, Compact), "refused: " + Cut(message, 160), [], IsError: true);

    /// <summary>
    /// Every address a list of verses names, a range within a chapter written out verse by verse: <c>john:3:16-18</c>.
    /// </summary>
    internal static List<string> Expand(string verses)
    {
        var addresses = new List<string>();
        foreach (var part in verses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var range = RangeAddress().Match(part);
            if (range.Success)
            {
                var first = int.Parse(range.Groups["first"].Value, CultureInfo.InvariantCulture);
                var last = int.Parse(range.Groups["last"].Value, CultureInfo.InvariantCulture);
                if (last < first || last - first >= MostVerses)
                {
                    throw new ToolInputException($"A range is at most {MostVerses} verses of one chapter.");
                }

                for (var verse = first; verse <= last; verse++)
                {
                    addresses.Add($"{range.Groups["chapter"].Value}:{verse}");
                }
            }
            else
            {
                addresses.Add(part);
            }

            if (addresses.Count > MostVerses)
            {
                throw new ToolInputException($"Ask for at most {MostVerses} verses at once.");
            }
        }

        return addresses.Count > 0 ? addresses : throw new ToolInputException("Name the verses, as john:3:16-18,genesis:1:1.");
    }

    private static string StrongNumber(JsonElement input) =>
        StrongNumbers.Normalize(Required(input, "number")) ?? throw new ToolInputException("A Strong number is a letter and digits: G26, H430.");

    private static string Required(JsonElement input, string name) =>
        Optional(input, name) ?? throw new ToolInputException($"\"{name}\" is required.");

    private static string? Optional(JsonElement input, string name) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        value.GetString()?.Trim() is { Length: > 0 } text
            ? text
            : null;

    /// <summary>A query string from the pairs whose values are not null, each escaped.</summary>
    internal static string Query(params (string Name, string? Value)[] pairs) =>
        string.Join('&', pairs.Where(p => p.Value is not null).Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}"));

    private static IEnumerable<JsonElement> Items(JsonElement json) => Array(json, "items");

    private static IEnumerable<JsonElement> Array(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray()
            : [];

    private static string? Str(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int Int(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;

    private static string? Translated(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty("translation", out var translation) ? Str(translation, name) : null;

    private static (string Slug, string Name) Book(JsonElement json) =>
        json.TryGetProperty("book", out var book) && book.ValueKind == JsonValueKind.Object
            ? (Str(book, "slug") ?? "", Str(book, "name") ?? "")
            : ("", "");

    private static string Reference(JsonElement json)
    {
        if (!json.TryGetProperty("reference", out var reference) || reference.ValueKind != JsonValueKind.Object)
        {
            return "";
        }

        return $" ({Str(reference, "book")} {Int(reference, "chapter")}:{Int(reference, "verse")})";
    }

    private static string Year(JsonElement happened) =>
        happened.TryGetProperty("bceYear", out var year) && year.ValueKind == JsonValueKind.Number ? $", {year.GetInt32()} BCE" : "";

    private static string? Parts(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? string.Concat(Array(value, "parts").Select(p => Str(p, "text")))
            : null;

    private static string? LineText(JsonElement record) =>
        record.TryGetProperty("line", out var line) && line.ValueKind == JsonValueKind.Object
            ? string.Join(", ", Array(line, "counted").Select(c => Str(c, "text")).Take(6))
            : null;

    private static string? TextKey(JsonElement texts, string text) =>
        texts.EnumerateObject().FirstOrDefault(p => string.Equals(p.Name, text, StringComparison.OrdinalIgnoreCase)).Name;

    private static string? Cut(string? text, int length) =>
        text is null ? null : text.Length <= length ? text : text[..length] + "…";

    private static List<ModelTool> Read(string definitions)
    {
        using var document = JsonDocument.Parse(definitions);
        return document.RootElement.EnumerateArray()
            .Select(tool => new ModelTool(
                tool.GetProperty("name").GetString()!,
                tool.GetProperty("description").GetString()!,
                tool.GetProperty("input_schema").Clone()))
            .ToList();
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"^(?<chapter>.+:\d+):(?<first>\d+)\s*-\s*(?<last>\d+)$")]
    private static partial Regex RangeAddress();

    /// <summary>
    /// The tools as the model is told of them. The order never changes, so the cached prefix holds;
    /// <c>answer</c> is last, and its schema is what the endpoint returns as cards.
    /// </summary>
    private const string ToolDefinitions =
        """
        [
          {"name": "list_texts",
           "description": "The Bible texts the site holds: originals (Hebrew BHSA, Greek NESTLE1904, the Septuagint...) and translations, each with its id, language (ISO 639-3: ukr, rus, eng, deu, spa...) and how many books it has. Call it when the reader names a translation or a language and you do not know the id.",
           "input_schema": {"type": "object", "properties": {"language": {"type": "string", "description": "Only texts in this language, as ukr or eng."}}}},
          {"name": "get_verses",
           "description": "The words of verses in one text. Verses are book:chapter:verse, comma-separated, with ranges inside a chapter: john:3:16-18,genesis:1:1. At most 20 verses.",
           "input_schema": {"type": "object", "properties": {"text": {"type": "string", "description": "The text's id, as UBIO or KJV."}, "verses": {"type": "string"}}, "required": ["text", "verses"]}},
          {"name": "search_verses",
           "description": "Verses of one text holding the words searched for, every form of each word counted (любов finds любові, любов'ю). Returns the total and the first 10 verses. Search in the text's own language.",
           "input_schema": {"type": "object", "properties": {"text": {"type": "string"}, "query": {"type": "string", "description": "Words of the verse, in the text's language."}, "book": {"type": "string", "description": "Only this book, as john or genesis."}}, "required": ["text", "query"]}},
          {"name": "strong_search",
           "description": "Find Strong numbers (the dictionary of the Hebrew and Greek words) by the original word, its transliteration (agape, hesed) or an English meaning (love). Returns numbers with their lemma and definition.",
           "input_schema": {"type": "object", "properties": {"query": {"type": "string"}, "original": {"type": "string", "enum": ["greek", "hebrew"], "description": "Only Greek or only Hebrew words."}}, "required": ["query"]}},
          {"name": "strong_entry",
           "description": "One Strong entry: the lemma, the definition (also in the reader's language), what it comes from and related words.",
           "input_schema": {"type": "object", "properties": {"number": {"type": "string", "description": "G26, H430."}}, "required": ["number"]}},
          {"name": "strong_renderings",
           "description": "How one text translates one Strong number, counted over the original's occurrences: every rendering with its count, and how many occurrences have no rendering. With 'word', also how many renderings are exactly that word and how many contain it (its other forms and phrases with it).",
           "input_schema": {"type": "object", "properties": {"number": {"type": "string"}, "text": {"type": "string", "description": "The translation's id, as UBIO."}, "word": {"type": "string", "description": "A word of the translation to count, as любов."}}, "required": ["number", "text"]}},
          {"name": "word_originals",
           "description": "A word of a translation read backwards: how many times the text prints it (every form, or only this spelling with exact) and which Hebrew and Greek words (Strong numbers) it translates, with counts.",
           "input_schema": {"type": "object", "properties": {"text": {"type": "string"}, "word": {"type": "string"}, "exact": {"type": "boolean"}}, "required": ["text", "word"]}},
          {"name": "verse_word_links",
           "description": "Word by word, which words of the original each word of a translation's verse is linked to, with their Strong numbers and how each link was made.",
           "input_schema": {"type": "object", "properties": {"text": {"type": "string"}, "verse": {"type": "string", "description": "book:chapter:verse"}, "original": {"type": "string", "description": "The original's id; BHSA for the Old Testament and NESTLE1904 for the New unless named."}}, "required": ["text", "verse"]}},
          {"name": "search_records",
           "description": "Find records (people, places, peoples, objects, terms, beings, titles, observances) by a name in any language. Several may share a name: each says who it is. Returns slugs for get_record.",
           "input_schema": {"type": "object", "properties": {"query": {"type": "string"}, "kind": {"type": "string", "enum": ["person", "place", "people", "object", "term", "being", "title", "observance"]}}, "required": ["query"]}},
          {"name": "get_record",
           "description": "One record by its slug: who or what it is, its names, its relationships (parents, children, spouses, birthplace, offices) with the verse that says each, its events and what it is known for.",
           "input_schema": {"type": "object", "properties": {"slug": {"type": "string"}}, "required": ["slug"]}},
          {"name": "events",
           "description": "Events of the timeline with their dates by several chronologies, the place and the verse: those of one record, or those whose name holds the words given.",
           "input_schema": {"type": "object", "properties": {"record": {"type": "string", "description": "A record's slug."}, "query": {"type": "string", "description": "Words of the event's name, in English."}}}},
          {"name": "family",
           "description": "A person's family ties (parents, children, spouses, siblings, ancestors and descendants named in the text) with the verse for each.",
           "input_schema": {"type": "object", "properties": {"record": {"type": "string", "description": "The person's slug."}}, "required": ["record"]}},
          {"name": "answer",
           "description": "Give the reader the result and stop. Call it once, last, after the tools have given what the answer needs.",
           "input_schema": {"type": "object", "properties": {
             "answer": {"type": ["string", "null"], "description": "The direct answer in the reader's language, one to three sentences, every figure and fact from a tool result; null when the reader only searched for something and the cards are the answer."},
             "found": {"type": "boolean", "description": "False when the tools did not hold what was asked."},
             "cards": {"type": "array", "maxItems": 5, "description": "The pages that answer it, best first, each url exactly as a tool gave it.", "items": {"type": "object", "properties": {
               "type": {"type": "string", "enum": ["verse", "chapter", "strong", "concordance", "search", "record", "event", "family", "text"]},
               "title": {"type": "string", "description": "What the page is, in the reader's language: 'John 3:16', 'Joseph', 'G26 ἀγάπη in UBIO'."},
               "url": {"type": "string"},
               "why": {"type": "string", "description": "A few words in the reader's language on why this page."}}, "required": ["type", "title", "url", "why"]}}},
             "required": ["answer", "found", "cards"]}}
        ]
        """;
}

internal sealed class ToolInputException(string message) : Exception(message);

/// <summary>A verse named as <c>book:chapter:verse</c>, the book by any name the canon knows.</summary>
internal readonly record struct VerseAddress(int Book, int Chapter, int Verse)
{
    public static VerseAddress? Parse(string asked)
    {
        var parts = asked.Split(':', StringSplitOptions.TrimEntries);
        return parts.Length == 3
            && BookReferences.ResolveOrdinal(parts[0]) is { } book
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var chapter) && chapter > 0
            && int.TryParse(parts[2], CultureInfo.InvariantCulture, out var verse) && verse >= 0
                ? new VerseAddress(book, chapter, verse)
                : null;
    }
}
