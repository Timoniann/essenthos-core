using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Essenthos.Core.Products;

namespace Essenthos.Core.Lexicons;

/// <summary>
/// One form dictionary a language model wrote: what each written form of an original means in one language, filed under the
/// form's key (<see cref="FormKeys"/>), in <c>Resources/Essenthos/lexicon/&lt;file&gt;</c> as one JSON object of key and meaning.
/// Declared by hand in <c>lexicon/forms.tsv</c>, so a new language or a new run is a line there.
/// </summary>
/// <param name="File">The file under <c>Resources/Essenthos/lexicon/</c>.</param>
/// <param name="Original">The text whose forms it renders: <c>BHSA</c> or <c>NESTLE1904</c>.</param>
/// <param name="Language">The language it renders them in, one of <see cref="FormDictionaries.Languages"/>.</param>
/// <param name="Model">The model that wrote it, as its maker names it: <c>claude-haiku-5-5</c>.</param>
/// <param name="Run">The run it came from, under <c>Resources/Essenthos/generation/</c>.</param>
internal sealed record FormDictionary(string File, string Original, string Language, string Model, DateOnly Made, string Run)
{
    public static readonly ProductSchema<FormDictionary> Schema = new ProductSchema<FormDictionary>()
        .Text("file", d => d.File)
        .Text("original", d => d.Original)
        .Text("language", d => d.Language)
        .Text("model", d => d.Model)
        .Text("made", d => d.Made.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
        .Text("run", d => d.Run)
        .Reads(row => new FormDictionary(row.Text(0), row.Text(1), row.Text(2), row.Text(3),
            DateOnly.ParseExact(row.Text(4), "yyyy-MM-dd", CultureInfo.InvariantCulture), row.Text(5)));

    /// <summary>The file as an input path under Resources/.</summary>
    public string Path => $"{ProductStore.EssenthosFolder}/{FormDictionaries.Folder}/{File}";
}

internal static partial class FormDictionaries
{
    /// <summary>The declaration, a hand file.</summary>
    public const string Product = "lexicon/forms";

    public const string Folder = "lexicon";

    /// <summary>The originals whose forms have keys, and how a key is made for each.</summary>
    public static readonly string[] Originals = ["BHSA", "NESTLE1904"];

    /// <summary>The languages a meaning can be in, in the order of <c>form_meaning</c>'s columns.</summary>
    public static readonly string[] Languages = ["uk", "en", "ru", "de", "es", "el"];

    /// <summary>
    /// Every dictionary declared, each checked: a known original and language, one file per original and language, and every
    /// dictionary of an original by one model, run and day, since a form's row names one. Empty where the store has no
    /// declaration.
    /// </summary>
    public static List<FormDictionary> Declared(ProductStore store)
    {
        if (!store.Exists(Product))
        {
            return [];
        }

        using var reader = store.Open(Product, FormDictionary.Schema);
        var declared = reader.ReadAll();
        var wrong = declared.Where(d => !Originals.Contains(d.Original) || !Languages.Contains(d.Language))
            .Select(d => $"{d.File} ({d.Original}, {d.Language})")
            .Concat(declared.GroupBy(d => (d.Original, d.Language)).Where(g => g.Count() > 1).Select(g => $"{g.Key.Original} {g.Key.Language} twice"))
            .Concat(declared.GroupBy(d => d.Original).Where(g => g.Select(d => (d.Model, d.Run, d.Made)).Distinct().Count() > 1)
                .Select(g => $"{g.Key} by more than one model, run or day"))
            .ToList();
        if (wrong.Count > 0)
        {
            throw new InvalidDataException(
                $"{Product}: {string.Join("; ", wrong)}. An original is one of {string.Join(", ", Originals)}, a language one of "
                + $"{string.Join(", ", Languages)}, each pair once, and an original's dictionaries come from one run.");
        }

        return declared;
    }

    /// <summary>The dictionaries the store holds the file of; a declared file that is missing is named in <paramref name="missing"/>.</summary>
    public static List<FormDictionary> Present(ProductStore store, out List<string> missing)
    {
        var declared = Declared(store);
        missing = [.. declared.Where(d => !File.Exists(store.FullPath(d.Path))).Select(d => d.File)];
        var absent = missing.ToHashSet(StringComparer.Ordinal);
        return [.. declared.Where(d => !absent.Contains(d.File))];
    }

    /// <summary>
    /// A dictionary's meanings by key, a meaning that says nothing (the model's "—" for a form that has no word of its own, the
    /// object marker) left out and its key given in <paramref name="silent"/>.
    /// </summary>
    public static Dictionary<string, string> Read(ProductStore store, FormDictionary dictionary, out HashSet<string> silent)
    {
        using var stream = File.OpenRead(store.FullPath(dictionary.Path));
        var meanings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                       ?? throw new InvalidDataException($"{dictionary.Path} holds no object of keys and meanings.");
        silent = [.. meanings.Where(m => !SaysSomething(m.Value)).Select(m => m.Key)];
        return meanings.Where(m => SaysSomething(m.Value)).ToDictionary(m => m.Key, m => Shown(m.Value), StringComparer.Ordinal);
    }

    /// <summary>Whether a meaning holds a word: not empty, and not only dashes and slashes.</summary>
    public static bool SaysSomething(string meaning) => meaning.Any(c => !char.IsWhiteSpace(c) && c is not ('—' or '–' or '-' or '/'));

    /// <summary>
    /// A meaning as a reader is shown it: its renderings (the model separates them by " / ") without the ones that say no
    /// word, the "—" of "— / the", and without a rendering given twice, "Бога / Бога".
    /// </summary>
    public static string Shown(string meaning) =>
        string.Join(" / ", Renderings().Split(meaning.Trim()).Select(r => r.Trim()).Where(SaysSomething).Distinct(StringComparer.Ordinal));

    [GeneratedRegex(@"\s+/\s+")]
    private static partial Regex Renderings();
}
