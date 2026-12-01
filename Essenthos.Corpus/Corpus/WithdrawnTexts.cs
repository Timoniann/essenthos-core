using System.Globalization;

namespace Essenthos.Core.Corpus;

/// <summary>A text withdrawn from publication: who withdrew it under which work, since when, and why in a sentence.</summary>
internal sealed record WithdrawnText(string Slug, string Ticket, DateOnly Since, string Why);

/// <summary>
/// The texts kept in this machine's corpus but never published: their rights holders grant nothing we can read from them, so
/// they stay loaded and mapped here, marked as withdrawn wherever a text is shown, and a release is made from a copy of the
/// corpus without them and without anything counted or composed from them (<c>forge release</c>).
///
/// <para>
/// The list is <c>WithdrawnTexts.tsv</c>, embedded here so that the Forge, which leaves the texts out of a release, and the API
/// and the console, which mark them, read the same file.
/// </para>
/// </summary>
internal static class WithdrawnTexts
{
    /// <summary>The embedded list's resource name.</summary>
    public const string Resource = "WithdrawnTexts.tsv";

    private static readonly Lazy<IReadOnlyDictionary<string, WithdrawnText>> Listed = new(() => Read(Open()));

    /// <summary>Every text withdrawn, in slug order.</summary>
    public static IReadOnlyList<WithdrawnText> All => [.. Listed.Value.Values.OrderBy(t => t.Slug, StringComparer.Ordinal)];

    /// <summary>The slugs of every text withdrawn, in order.</summary>
    public static IReadOnlyList<string> Slugs => [.. All.Select(t => t.Slug)];

    /// <summary>The text's withdrawal, or null where it is published.</summary>
    public static WithdrawnText? Of(string slug) => Listed.Value.GetValueOrDefault(slug);

    public static bool IsWithdrawn(string slug) => Listed.Value.ContainsKey(slug);

    public static Stream Open() =>
        typeof(WithdrawnTexts).Assembly.GetManifestResourceStream(Resource)
        ?? throw new InvalidOperationException($"{Resource} is not embedded in the Corpus assembly.");

    /// <summary>The list as a file holds it: <c>#</c> lines are comments, the first other line the header, then a text a line.</summary>
    internal static IReadOnlyDictionary<string, WithdrawnText> Read(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var texts = new Dictionary<string, WithdrawnText>(StringComparer.OrdinalIgnoreCase);
        var header = false;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var fields = line.Split('\t');
            if (!header)
            {
                if (!fields.SequenceEqual(["text", "ticket", "since", "why"]))
                {
                    throw new InvalidDataException($"{Resource} begins with \"{line}\", not text, ticket, since, why");
                }

                header = true;
                continue;
            }

            if (fields.Length != 4 || fields.Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidDataException($"{Resource}: \"{line}\" is not four fields");
            }

            var text = new WithdrawnText(fields[0], fields[1], DateOnly.ParseExact(fields[2], "yyyy-MM-dd", CultureInfo.InvariantCulture), fields[3]);
            if (!texts.TryAdd(text.Slug, text))
            {
                throw new InvalidDataException($"{Resource} names {text.Slug} twice");
            }
        }

        return texts;
    }
}
