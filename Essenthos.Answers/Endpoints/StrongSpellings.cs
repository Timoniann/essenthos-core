using Essenthos.Core.Strong;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// Everyday spellings of Hebrew words that no folding of Strong's transliterations reaches, each with
/// the entries it names: <em>melech</em> is H4428, though Strong spells it <em>melek</em> and a
/// <em>ch</em> is a cheth everywhere else. Read from <c>StrongSpellings.tsv</c>, embedded beside this
/// class.
/// </summary>
internal static class StrongSpellings
{
    /// <summary>The embedded list's resource name.</summary>
    public const string Resource = "StrongSpellings.tsv";

    private static readonly Lazy<IReadOnlyDictionary<string, string[]>> Spellings = new(Read);

    /// <summary>The entries a typed word names by its everyday spelling; empty for any other word.</summary>
    public static string[] Named(string? term)
    {
        return term is { Length: > 0 } && Spellings.Value.TryGetValue(term.Trim().ToLowerInvariant(), out var numbers)
            ? numbers
            : [];
    }

    /// <summary>Every spelling in the list, with the entries it names.</summary>
    public static IReadOnlyDictionary<string, string[]> All => Spellings.Value;

    private static IReadOnlyDictionary<string, string[]> Read()
    {
        using var stream = typeof(StrongSpellings).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The API was built without Endpoints/{Resource}.");
        using var reader = new StreamReader(stream);
        var spellings = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var row = 0;
        while (reader.ReadLine() is { } line)
        {
            row++;
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var fields = line.Split('\t', StringSplitOptions.TrimEntries);
            var numbers = fields.Length == 2
                ? fields[1].Split(',', StringSplitOptions.TrimEntries).Select(StrongNumbers.Normalize).ToArray()
                : [];
            if (numbers.Length == 0 || numbers.Any(n => n is null) || fields[0] != fields[0].ToLowerInvariant()
                || !spellings.TryAdd(fields[0], [.. numbers.OfType<string>()]))
            {
                throw new FormatException(
                    $"{Resource} line {row}: write a spelling not listed before, in lower case, a tab and Strong numbers, as «melech\tH4428».");
            }
        }

        return spellings;
    }
}
