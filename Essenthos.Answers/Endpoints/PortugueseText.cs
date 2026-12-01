using System.Text.Json;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// The Portuguese lines of the per-text copy (<c>Endpoints/Portuguese/*.json</c>, keyed by text), laid
/// over the four languages the copy is written in beside its English.
/// </summary>
internal static class PortugueseText
{
    private const string Language = "pt";

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Merge(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> written, string file)
    {
        using var stream = typeof(PortugueseText).Assembly.GetManifestResourceStream($"Portuguese.{file}.json")
                           ?? throw new InvalidOperationException($"The API was built without Endpoints/Portuguese/{file}.json.");
        var portuguese = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        var merged = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slug, languages) in written)
        {
            var all = new Dictionary<string, string>(languages);
            if (portuguese.TryGetValue(slug, out var text))
            {
                all[Language] = text;
            }

            merged[slug] = all;
        }

        return merged;
    }
}
