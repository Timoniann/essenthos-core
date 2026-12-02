using Essenthos.Core.Corpus;
using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// A Septuagint's links to the Hebrew taken from another edition of the same Greek, through the words the two print alike: the
/// <c>inherited</c> rows. The hand file <c>mapping/inherited-pairs</c> names, line by line, the pair, the edition it inherits
/// through, one kind and its books. The edition's words reach the other's by the pair of the two editions (the letters both
/// print, <see cref="GreekLetterSource"/>), and the other's words reach the Hebrew by that edition's own pair, as its final holds it.
///
/// <para>
/// **What travels.** <see cref="Link"/>: a correspondence of the other edition carried to the words identical or linked to its
/// own (a variant spelling is the same word). <see cref="Absence"/>: a word the other edition's pair says has no counterpart,
/// carried only to a word identical to it, never to a variant, which may be another word. <see cref="Omission"/>: a word of the
/// Hebrew the other edition leaves out, carried only where this edition has no word at that place that the other lacks, since
/// such a word may be the one rendering it. A word linked to words of two links of the other edition is ambiguous and takes
/// neither.
/// </para>
///
/// <para>
/// **A row only fills silence.** The merge sets an inherited row only where no link of the pair's own names any of its words,
/// on either side for a link (<see cref="MappingMerge"/>): it never takes a word from a link and never sets a second Hebrew
/// word beside one the pair's own reading placed. The file reads another pair's final, which is made after it, so no line of the
/// declared graph makes it: the store build draws it again with the compositions when what it reads moved (<see cref="Redraws"/>),
/// and <c>forge inherited-pairs &lt;pair&gt;</c> draws it by hand.
/// </para>
/// </summary>
internal sealed class InheritedSource : IPairSource
{
    /// <summary>The hand file naming each pair, the edition it inherits through, the kinds and their books.</summary>
    public const string PairsProduct = MappingProducts.Folder + "/inherited-pairs";

    /// <summary>A correspondence carried to the words identical or linked to the other edition's.</summary>
    public const string Link = "link";

    /// <summary>A word the other edition's pair says has no counterpart, carried to the word identical to it.</summary>
    public const string Absence = "absence";

    /// <summary>A word of the other text the other edition leaves out, where this edition has no word there the other lacks.</summary>
    public const string Omission = "omission";

    public static readonly string[] Kinds = [Link, Absence, Omission];

    /// <summary>How sure an inherited row is: the bar its kind passed in a blind sample before the hand file switched it on.</summary>
    public const double Confidence = 0.95;

    public string Method => MappingMethods.Inherited;

    public string Name => "inherited";

    public bool States(string pair) => false;

    public bool States(ProductStore store, string pair) =>
        Declared(store).ContainsKey(pair) || store.Exists(MappingProducts.Of(pair, MappingMethods.Inherited));

    public bool Makes(string source) => source.StartsWith(Sources.InheritedCredit, StringComparison.Ordinal);

    /// <summary>The pairs the hand file names, before their first file: the store build draws them then.</summary>
    public IEnumerable<string> Founds(ProductTexts texts) =>
        Declared(texts.Store).Keys.Where(pair => MappingProducts.Split(pair) is var (from, to) && texts.Holds(from) && texts.Holds(to));

    public IEnumerable<string> Inputs(ProductStore store, string pair)
    {
        var inputs = new List<string?> { store.Find(PairsProduct) };
        if (Declared(store).TryGetValue(pair, out var line))
        {
            var (from, to) = MappingProducts.Split(pair);
            inputs.Add(store.Find(MappingProducts.Of(MappingProducts.Pair(from, line.Through), MappingProducts.Final)));
            inputs.Add(store.Find(MappingProducts.Of(MappingProducts.Pair(line.Through, to), MappingProducts.Final)));
            inputs.AddRange(ProductText.Products(line.Through).Select(store.Find));
        }

        return inputs.OfType<string>();
    }

    public IEnumerable<MappingRow> Rows(ProductTexts texts, string pair, Action<string> log)
    {
        var store = texts.Store;
        if (!Declared(store).TryGetValue(pair, out var line))
        {
            return [];
        }

        var (fromText, toText) = MappingProducts.Split(pair);
        var sister = MappingProducts.Of(MappingProducts.Pair(fromText, line.Through), MappingProducts.Final);
        var parent = MappingProducts.Of(MappingProducts.Pair(line.Through, toText), MappingProducts.Final);
        if (!store.Exists(sister) || !store.Exists(parent))
        {
            log($"no final of {MappingProducts.Pair(fromText, line.Through)} or of {MappingProducts.Pair(line.Through, toText)}: nothing to inherit");
            return [];
        }

        var daughter = texts[fromText];
        var target = texts[toText];
        var bridge = Bridge.Read(store, sister, PairLinkFiles.Ids(daughter));
        var rows = new List<MappingRow>();
        var shapes = new HashSet<(string, string, string)>();
        var counts = Kinds.ToDictionary(kind => kind, _ => 0, StringComparer.Ordinal);
        void Add(string kind, string from, string to, string relation, string credit, FinalRow source)
        {
            if (shapes.Add((from, to, relation)))
            {
                rows.Add(new MappingRow(from, to, relation, MappingMethods.Inherited, Confidence, credit,
                    $"{line.Through} {source.From}|{source.To} {source.Method}", null, null));
                counts[kind]++;
            }
        }

        string Keys(List<int> ids) => MappingText.Keys(ids.Select(id => daughter.Key(id)));

        using (var reader = store.Open(parent, FinalRow.Schema))
        {
            foreach (var row in reader.Rows().Where(row => row.Settled))
            {
                switch (row.Relation)
                {
                    case "renders" or "equals" when line.Has(Link):
                    {
                        var words = bridge.Counterparts(row.From, identical: false);
                        if (words.Count > 0 && line.Covers(Link, daughter.Words[words[0]].Key.Verse.Book))
                        {
                            Add(Link, Keys(words), row.To, row.Relation, Sources.InheritedLinkCredit, row);
                        }

                        break;
                    }

                    case "expands" when line.Has(Absence):
                    {
                        var words = bridge.Counterparts(row.From, identical: true);
                        if (words.Count > 0 && line.Covers(Absence, daughter.Words[words[0]].Key.Verse.Book))
                        {
                            Add(Absence, Keys(words), string.Empty, "expands", Sources.InheritedAbsenceCredit, row);
                        }

                        break;
                    }

                    case "omits" when line.Has(Omission):
                    {
                        var keys = MappingText.Split(row.To).ToList();
                        if (keys.Count > 0 && line.Covers(Omission, Book(keys[0])) && bridge.LacksNothing(daughter, target, keys))
                        {
                            Add(Omission, string.Empty, row.To, "omits", Sources.InheritedOmissionCredit, row);
                        }

                        break;
                    }
                }
            }
        }

        log($"through {line.Through}: {counts[Link]} links, {counts[Absence]} absences, {counts[Omission]} omissions");
        return rows;
    }

    /// <summary>The pairs of the hand file, each with the edition it inherits through and its kinds; empty where the store has none.</summary>
    public static Dictionary<string, InheritedLine> Declared(ProductStore store)
    {
        var lines = new Dictionary<string, InheritedLine>(StringComparer.Ordinal);
        if (!store.Exists(PairsProduct))
        {
            return lines;
        }

        using var reader = store.Open(PairsProduct, InheritedPairRow.Schema);
        foreach (var row in reader.Rows())
        {
            if (!Kinds.Contains(row.Kind))
            {
                throw new InvalidDataException($"{PairsProduct}: {row.Pair} names the kind '{row.Kind}'; the kinds are {string.Join(", ", Kinds)}.");
            }

            var (from, to) = MappingProducts.Split(row.Pair);
            if (row.Through.Length == 0 || row.Through == from || row.Through == to)
            {
                throw new InvalidDataException($"{PairsProduct}: {row.Pair} inherits through '{row.Through}'; name another edition of {from}'s language.");
            }

            if (!lines.TryGetValue(row.Pair, out var line))
            {
                lines[row.Pair] = line = new InheritedLine(row.Through, new Dictionary<string, IReadOnlySet<int>?>(StringComparer.Ordinal));
            }
            else if (line.Through != row.Through)
            {
                throw new InvalidDataException($"{PairsProduct}: {row.Pair} inherits through {line.Through} and {row.Through}; a pair inherits through one edition.");
            }

            if (!line.Kinds.TryAdd(row.Kind, PairKinds.Books(PairsProduct, row.Pair, row.Kind, row.Books)))
            {
                throw new InvalidDataException($"{PairsProduct}: {row.Pair} names {row.Kind} on two lines; give it one, with every book it holds in.");
            }
        }

        return lines;
    }

    private static int Book(string key) => int.Parse(key.AsSpan(0, key.IndexOf('.')), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The pair of the two editions as its final holds it: for each word of this edition, the other's words it is linked to, and
    /// whether every such link says they are identical.
    /// </summary>
    private sealed class Bridge
    {
        private readonly Dictionary<int, HashSet<string>> _linked = [];
        private readonly Dictionary<int, bool> _identical = [];
        private readonly Dictionary<string, List<int>> _byOther = new(StringComparer.Ordinal);

        public static Bridge Read(ProductStore store, string final, Dictionary<string, int> ids)
        {
            var bridge = new Bridge();
            using (var reader = store.Open(final, FinalRow.Schema))
            {
                foreach (var row in reader.Rows().Where(row => row.Settled && row.Relation is "equals" or "renders"))
                {
                    var others = MappingText.Split(row.To).ToList();
                    foreach (var id in PairLinkFiles.Words(row.From, ids))
                    {
                        if (!bridge._linked.TryGetValue(id, out var linked))
                        {
                            bridge._linked[id] = linked = new HashSet<string>(StringComparer.Ordinal);
                        }

                        linked.UnionWith(others);
                        bridge._identical[id] = bridge._identical.GetValueOrDefault(id, true) && row.Relation == "equals";
                    }
                }
            }

            foreach (var (id, linked) in bridge._linked)
            {
                foreach (var other in linked)
                {
                    if (!bridge._byOther.TryGetValue(other, out var words))
                    {
                        bridge._byOther[other] = words = [];
                    }

                    words.Add(id);
                }
            }

            return bridge;
        }

        /// <summary>
        /// The words of this edition linked only to words among <paramref name="others"/>, in text order; with
        /// <paramref name="identical"/>, only those every link of which says identical.
        /// </summary>
        public List<int> Counterparts(string others, bool identical)
        {
            var keys = MappingText.Split(others).ToHashSet(StringComparer.Ordinal);
            return
            [
                .. keys.SelectMany(key => _byOther.GetValueOrDefault(key) ?? []).Distinct()
                    .Where(id => _linked[id].IsSubsetOf(keys) && (!identical || _identical[id]))
                    .Order(),
            ];
        }

        /// <summary>
        /// Whether this edition has words at the frame addresses of the target words' verses and every one of them is linked to the
        /// other edition: it has nothing there the other lacks, so what the other leaves out it leaves out too.
        /// </summary>
        public bool LacksNothing(ProductText daughter, ProductText target, IEnumerable<string> targetKeys)
        {
            var any = false;
            foreach (var verse in targetKeys.Select(key => VerseKey.Parse(key.AsSpan(0, key.LastIndexOf('.')))).Distinct())
            {
                foreach (var address in target.Addresses(verse))
                {
                    if (!daughter.ByAddress.TryGetValue((address.Book, address.Chapter, address.Verse), out var words))
                    {
                        continue;
                    }

                    any = true;
                    if (words.Any(id => !_linked.ContainsKey(id)))
                    {
                        return false;
                    }
                }
            }

            return any;
        }
    }
}

/// <summary>A pair of the hand file: the edition it inherits through and the books of each kind (null for every book).</summary>
internal sealed record InheritedLine(string Through, Dictionary<string, IReadOnlySet<int>?> Kinds)
{
    public bool Has(string kind) => Kinds.ContainsKey(kind);

    public bool Covers(string kind, int book) => Kinds.TryGetValue(kind, out var books) && (books is null || books.Contains(book));
}

/// <summary>A line of <c>mapping/inherited-pairs</c>: a pair, the edition it inherits through, one kind, its books, and why.</summary>
internal sealed record InheritedPairRow(string Pair, string Through, string Kind, string Books, string Note)
{
    public static readonly ProductSchema<InheritedPairRow> Schema = new ProductSchema<InheritedPairRow>()
        .Text("pair", r => r.Pair)
        .Text("through", r => r.Through)
        .Text("kind", r => r.Kind)
        .Text("books", r => r.Books)
        .Text("note", r => r.Note)
        .Reads(row => new InheritedPairRow(row.Text(0), row.Text(1), row.Text(2), row.Text(3), row.Text(4)));
}
