using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// The kinds of evidence a hand file switches on for each pair, and in which books: <c>mapping/settled-pairs</c> for the
/// words settled as having no counterpart (<see cref="SettledSource"/>), <c>mapping/attached-pairs</c> for the function words
/// attached to their head word's link (<see cref="AttachedSource"/>). A line is a pair, one kind, the books it holds in
/// (canonical ordinals and ranges, <c>17-20,24</c>; empty for every book) and why. A kind stands on a pair's line only once a
/// blind sample of its words reads at the bar (<c>mapping/measures</c>).
/// </summary>
internal sealed class PairKinds
{
    private readonly Dictionary<string, Dictionary<string, IReadOnlySet<int>?>> _pairs;

    private PairKinds(Dictionary<string, Dictionary<string, IReadOnlySet<int>?>> pairs) => _pairs = pairs;

    public static readonly PairKinds None = new([]);

    /// <summary>Whether the file names the pair at all.</summary>
    public bool Names(string pair) => _pairs.ContainsKey(pair);

    /// <summary>Whether the pair settles or attaches by the kind in some book.</summary>
    public bool Has(string pair, string kind) => _pairs.TryGetValue(pair, out var kinds) && kinds.ContainsKey(kind);

    /// <summary>Whether the kind holds for the pair in the book.</summary>
    public bool Covers(string pair, string kind, int book) =>
        _pairs.TryGetValue(pair, out var kinds) && kinds.TryGetValue(kind, out var books) && (books is null || books.Contains(book));

    /// <summary>The file's lines, every kind one of <paramref name="known"/>; an empty set where the store has no such file.</summary>
    public static PairKinds Read(ProductStore store, string product, IReadOnlyCollection<string> known)
    {
        if (!store.Exists(product))
        {
            return None;
        }

        using var reader = store.Open(product, PairKindRow.Schema);
        var pairs = new Dictionary<string, Dictionary<string, IReadOnlySet<int>?>>(StringComparer.Ordinal);
        foreach (var row in reader.Rows())
        {
            if (!known.Contains(row.Kind))
            {
                throw new InvalidDataException(
                    $"{product}: {row.Pair} names the kind '{row.Kind}'; the kinds are {string.Join(", ", known)}.");
            }

            _ = MappingProducts.Split(row.Pair);
            if (!pairs.TryGetValue(row.Pair, out var kinds))
            {
                pairs[row.Pair] = kinds = new Dictionary<string, IReadOnlySet<int>?>(StringComparer.Ordinal);
            }

            if (!kinds.TryAdd(row.Kind, Books(product, row.Pair, row.Kind, row.Books)))
            {
                throw new InvalidDataException($"{product}: {row.Pair} names {row.Kind} on two lines; give it one, with every book it holds in.");
            }
        }

        return new PairKinds(pairs);
    }

    /// <summary>The books a line names, canonical ordinals and ranges (<c>17-20,24</c>); null for every book.</summary>
    internal static IReadOnlySet<int>? Books(string product, string pair, string kind, string written)
    {
        if (written.Length == 0)
        {
            return null;
        }

        var books = new HashSet<int>();
        foreach (var part in written.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var range = part.Split('-');
            if (range.Length is < 1 or > 2 || !int.TryParse(range[0], out var first) || !int.TryParse(range[^1], out var last) || last < first)
            {
                throw new InvalidDataException(
                    $"{product}: {pair} {kind} names the books '{written}'; write canonical ordinals and ranges, as 17-20,24.");
            }

            for (var book = first; book <= last; book++)
            {
                books.Add(book);
            }
        }

        return books;
    }
}

/// <summary>A line of a pair-kinds hand file: a pair, one kind, the books it holds in, and why.</summary>
internal sealed record PairKindRow(string Pair, string Kind, string Books, string Note)
{
    public static readonly ProductSchema<PairKindRow> Schema = new ProductSchema<PairKindRow>()
        .Text("pair", r => r.Pair)
        .Text("kind", r => r.Kind)
        .Text("books", r => r.Books)
        .Text("note", r => r.Note)
        .Reads(row => new PairKindRow(row.Text(0), row.Text(1), row.Text(2), row.Text(3)));
}
