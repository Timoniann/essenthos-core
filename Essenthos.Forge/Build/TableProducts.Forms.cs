using System.Globalization;
using Essenthos.Core.Conversion;
using Essenthos.Core.Corpus;
using Essenthos.Core.Lexicons;
using Essenthos.Core.Products;

namespace Essenthos.Core.Build;

/// <summary>
/// What each written form of the originals means in the reader's language, from the form dictionaries a language model wrote
/// (<see cref="FormDictionaries"/>): <c>form_meaning</c>, a row per form any word of BHSA or Nestle 1904 carries and some
/// dictionary renders, its meaning in each language; <c>form_occurrence</c>, each such word's form. A word's form is its key
/// (<see cref="FormKeys"/>), so the meaning is the form's wherever it stands, not the word's in its verse.
/// </summary>
internal static partial class TableProducts
{
    private static readonly Table[] Forms =
    [
        new("form_meaning", ["id", "form", .. FormDictionaries.Languages, "model", "run", "made", "source"],
            [FormKeys.HebrewTable, FormKeys.GreekTable], [.. FormDictionaries.Originals.Select(TextWord.ProductOf)],
            store => FormRows(store).Meanings, FormInputs),
        new("form_occurrence", ["word_id", "form_id"],
            [FormKeys.HebrewTable, FormKeys.GreekTable], [.. FormDictionaries.Originals.Select(TextWord.ProductOf), WordIdCollision.Product],
            store => FormRows(store).Words, FormInputs),
    ];

    private static (ProductStore Store, (Rows Meanings, Rows Words) Rows)? _forms;

    /// <summary>The declaration and the dictionary files it names that the store holds.</summary>
    private static IEnumerable<ProductInput> FormInputs(ProductStore store) =>
        store.Find(FormDictionaries.Product) is not { } declaration
            ? []
            : store.Inputs([declaration, .. FormDictionaries.Present(store, out _).Select(d => d.Path)]);

    /// <summary>Both tables, made once per store: every word keyed, every form some dictionary renders numbered in key order.</summary>
    private static (Rows Meanings, Rows Words) FormRows(ProductStore store)
    {
        if (_forms is { } held && ReferenceEquals(held.Store, store))
        {
            return held.Rows;
        }

        var dictionaries = FormDictionaries.Present(store, out var missing);
        var meanings = new List<string?[]>();
        var words = new List<(long Word, int Form)>();
        var notes = new List<string>();
        if (missing.Count > 0)
        {
            notes.Add($"declared but not in the store: {string.Join(", ", missing)}");
        }

        var ids = Ids(store);
        foreach (var original in FormDictionaries.Originals)
        {
            var own = dictionaries.Where(d => d.Original == original).ToList();
            if (own.Count == 0)
            {
                continue;
            }

            var text = WordsOf(store, original);
            var keys = original == Nestle
                ? FormKeys.Greek(text, File.ReadLines(store.FullPath(FormKeys.GreekTable)))
                : FormKeys.Hebrew(text, File.ReadLines(store.FullPath(FormKeys.HebrewTable)));
            var silent = new HashSet<string>(StringComparer.Ordinal);
            var said = own.ToDictionary(d => d.Language, d =>
            {
                var meanings = FormDictionaries.Read(store, d, out var none);
                silent.UnionWith(none);
                return meanings;
            }, StringComparer.Ordinal);
            var forms = keys.Values.Distinct(StringComparer.Ordinal).Where(key => said.Values.Any(d => d.ContainsKey(key)))
                .Order(StringComparer.Ordinal).ToList();
            var first = meanings.Count + 1;
            var formIds = forms.Select((key, at) => (key, at)).ToDictionary(f => f.key, f => first + f.at, StringComparer.Ordinal);
            var by = own[0];
            var source = $"{Sources.FormMeaningPrefix}: {by.Model}, run {by.Run}, {Date(by.Made)}, from "
                         + (original == Nestle ? MaculaGreekCredit : MaculaHebrewAnnotationCredit) + "; CC BY-NC 4.0";
            meanings.AddRange(forms.Select(key => (string?[])
            [
                Int(formIds[key]), key, .. FormDictionaries.Languages.Select(language => said.GetValueOrDefault(language)?.GetValueOrDefault(key)),
                by.Model, by.Run, Date(by.Made), source,
            ]));
            words.AddRange(keys.Where(k => formIds.ContainsKey(k.Value)).Select(k => (ids.Of(k.Key), formIds[k.Value])));
            notes.Add(Coverage(original, keys, said, silent));
        }

        var rows = (new Rows(meanings, string.Join("; ", notes)),
            new Rows(words.OrderBy(w => w.Word).Select(w => new[] { Int(w.Word), Int(w.Form) }), $"{words.Count} words"));
        _forms = (store, rows);
        return rows;
    }

    private const string MaculaHebrewAnnotationCredit = "MACULA Hebrew Linguistic Datasets, available at https://github.com/Clear-Bible/macula-hebrew/";

    private const string MaculaGreekCredit = "MACULA Greek Linguistic Datasets, available at https://github.com/Clear-Bible/macula-greek/";

    /// <summary>
    /// How many of an original's printed words have a meaning in each language, and why the rest have none: the form has no
    /// word of its own in any language (the model wrote "—": the object marker, the Hebrew article), the form was never asked
    /// about (a verse the dictionaries' packets did not hold), or this language's dictionary alone has nothing for it (an
    /// answer refused for letters of another script, or a "—" where another language has a word).
    /// </summary>
    private static string Coverage(string original, Dictionary<WordKey, string> keys, Dictionary<string, Dictionary<string, string>> said,
        HashSet<string> silent)
    {
        var meant = keys.Values.Count(key => said.Values.Any(d => d.ContainsKey(key)));
        var wordless = keys.Values.Count(key => silent.Contains(key) && !said.Values.Any(d => d.ContainsKey(key)));
        var counts = said.OrderBy(d => System.Array.IndexOf(FormDictionaries.Languages, d.Key))
            .Select(d => $"{d.Key} {keys.Values.Count(d.Value.ContainsKey)}");
        return string.Create(CultureInfo.InvariantCulture,
            $"{original}: {keys.Count} printed words, {meant} with a meaning in some language ({string.Join(", ", counts)}); "
            + $"{wordless} whose form has no word of its own, {keys.Count - meant - wordless} whose form was never asked about");
    }
}
