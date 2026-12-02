using Essenthos.Core.Products;

namespace Essenthos.Core.Mapping;

/// <summary>
/// One pair's method files made into its <c>final</c> by the stated precedence (DOC-0224 §6.4):
/// <list type="number">
/// <item>rows citing a verse whose text moved since they were made are stale and stand aside; a model's rows
/// stay out until the pair is aligned again (the owner's D1);</item>
/// <item>a pair's rulings refuse shapes or words and pin shapes;</item>
/// <item>a composed row under the floor the pair sets by hand for its combination of readings, and an aligner row under the
/// floor it sets for its own model, is refused (<see cref="HandFloors"/>);</item>
/// <item>an approved EVIDENTIA verdict that a word has no counterpart takes that word out of a Strong pairing laid from
/// another edition (<see cref="NarrowLaidStrong"/>);</item>
/// <item>rows naming the same words are one link: the top-ranked row is its settled claim, the others its claims;</item>
/// <item>links of different words competing for a word: the higher-ranked keeps it, the lower is withdrawn
/// whole, by the method that won; an absence a source states or a person decides wins its word over any
/// correspondence, an EVIDENTIA verdict's absence only over the aligner's; links of equal rank stand side
/// by side, as one source's own several links on a word do. A word of the second text is held so too, by a
/// sure link that is not all conjunctions or articles, against a link of another method from other words of the
/// first no surer by its own confidence, unless the two are one rendering of it (<see cref="RenderingWords"/>);</item>
/// <item>a machine's link across two verses no verse link joins is withdrawn (<see cref="CrossingRule"/>);</item>
/// <item>where the same texts are paired the other way round too, a word one pair says has no counterpart and the other
/// renders goes to the higher-ranked link (<see cref="WithdrawAgainstReverse"/>);</item>
/// <item>once the links stand, a function word attached to its head word's link joins only beside that link, on words no link
/// names (<see cref="Attach"/>), a row inherited from another edition of the same Greek only on words no link of the pair's
/// own names (<see cref="Inherit"/>), and a settled absence only on words nothing names (<see cref="Settle"/>).</item>
/// </list>
/// Nothing is deleted: every row stays in its method file, and what the merge decided of a row it did not make a claim is
/// in the pair's <c>statuses</c> (<see cref="Output.Methods"/>). The
/// output is a function of the inputs and sorted by key, so a second merge of the same files writes the same bytes; a
/// link's id is derived from its words (<see cref="LinkIds"/>), never carried.
/// </summary>
internal static class MappingMerge
{
    /// <summary>The report's kind for rows a changed verse made stale that no producer from files makes again.</summary>
    public const string NoProducer = "no-producer";

    /// <param name="Hashes">The text hash of each cited verse when the rows were made (<see cref="VerseHashRow"/>).</param>
    /// <param name="Manifests">Each text's verse manifest as it stands, or null where the text has none yet.</param>
    /// <param name="Ordinal">The pair's ordinal in <c>mapping/pairs</c>, the top bits of its links' ids.</param>
    /// <param name="Folds">The fold of each cited verse when the rows were made (<see cref="VerseFold"/>), where it was kept.</param>
    /// <param name="FoldNow">The fold of a verse of a text as its words stand, asked only of a verse whose text hash moved.</param>
    /// <param name="Remade">The method files a producer made from the two texts' words as they stand, each with the sources whose rows it
    /// carried from an earlier file instead (<see cref="MethodFiles.KeptSources"/>): their other rows answer for no verse that moved.</param>
    /// <param name="Producers">The producer that wrote each method file, where one from files did; a moved verse's rows wait for it.</param>
    /// <param name="Verses">The two texts' frames, for <see cref="CrossingRule"/>; null leaves the rule out.</param>
    /// <param name="Yielded">The laid Strong rows the producer left to a stated link (<see cref="MappingProducts.StrongYielded"/>).</param>
    /// <param name="Reverse">The same two texts' pair the other way round, where the corpus has one (<see cref="WithdrawAgainstReverse"/>).</param>
    /// <param name="Floors">The floors the pair sets by hand for its composed rows (<see cref="HandFloors"/>).</param>
    /// <param name="Words">The first text's words, which tell one rendering of a word of the second from two (<see cref="RenderingWords"/>).</param>
    public sealed record Input(
        string Pair,
        string FromText,
        string ToText,
        IReadOnlyDictionary<string, List<MappingRow>> Methods,
        IReadOnlyList<RulingRow> Rulings,
        IReadOnlyDictionary<(string Text, VerseKey Verse), string> Hashes,
        IReadOnlyDictionary<string, IReadOnlyDictionary<VerseKey, string>?> Manifests,
        long Ordinal,
        IReadOnlyDictionary<(string Text, VerseKey Verse), string>? Folds = null,
        Func<string, VerseKey, string?>? FoldNow = null,
        PairFrames? Verses = null,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? Remade = null,
        IReadOnlyDictionary<string, string>? Producers = null,
        IReadOnlyList<MappingRow>? Yielded = null,
        Input? Reverse = null,
        IReadOnlyList<HandFloor>? Floors = null,
        RenderingWords? Words = null,
        HandHold? Hold = null);

    /// <param name="Methods">Every method file's rows with the status the merge gave them.</param>
    public sealed record Output(List<FinalRow> Final, Dictionary<string, List<MappingRow>> Methods, List<ReportRow> Report);

    private sealed class Entry(string file, int index, MappingRow row, bool laidStrong, bool attachedBelowComposed = false)
    {
        public string File { get; } = file;
        public int Index { get; } = index;
        public MappingRow Row { get; set; } = row;
        public string? Status { get; set; }
        public int Rank { get; } = MappingMethods.Rank(row.Method, row.Confidence, row.Evidence, laidStrong, attachedBelowComposed);
    }

    private sealed class Candidate(string shape, List<Entry> rows, Entry top)
    {
        public string Shape { get; } = shape;
        public List<Entry> Rows { get; } = rows;
        public Entry Top { get; } = top;
        public int Rank { get; set; }
        public (int Side, WordKey First) Sort { get; set; }
    }

    /// <summary>What the merge decided of one pair before its statuses and report are written.</summary>
    private sealed class Decision(
        List<Entry> entries, List<ReportRow> report, HashSet<string> stale, Dictionary<(string File, string Method, string Source), int> lost,
        List<Candidate> accepted, List<FinalRow> final, int refinements, (int Kept, int Bare, int Left) orphans, int collisions, int heldOriginals)
    {
        public List<Entry> Entries { get; } = entries;
        public List<ReportRow> Report { get; } = report;
        public HashSet<string> Stale { get; } = stale;
        public Dictionary<(string File, string Method, string Source), int> Lost { get; } = lost;
        public List<Candidate> Accepted { get; } = accepted;
        public List<FinalRow> Final { get; set; } = final;
        public int Refinements { get; } = refinements;
        public (int Kept, int Bare, int Left) Orphans { get; } = orphans;
        public int Collisions { get; } = collisions;
        public int HeldOriginals { get; } = heldOriginals;

        /// <summary>The links that stand once the crossing rule has run: every claim of each is still unmarked.</summary>
        public IEnumerable<Candidate> Standing => Accepted.Where(c => c.Rows.All(r => r.Status is null));
    }

    public static Output Merge(Input input)
    {
        var decision = Decide(input);
        if (input.Reverse is { } reverse)
        {
            decision.Final = WithdrawAgainstReverse(input, decision, Decide(reverse with { Reverse = null }));
        }

        var entries = decision.Entries;
        var final = decision.Final;
        var report = decision.Report;
        var methods = new Dictionary<string, List<MappingRow>>(StringComparer.Ordinal);
        foreach (var (file, rows) in input.Methods)
        {
            methods[file] = new List<MappingRow>(rows.Count);
        }

        foreach (var entry in entries.Where(e => e.Index >= 0).OrderBy(e => e.File, StringComparer.Ordinal).ThenBy(e => e.Index))
        {
            methods[entry.File].Add(input.Methods[entry.File][entry.Index] with { Status = entry.Status });
        }

        var (orphans, bare, left) = decision.Orphans;
        report.Add(new ReportRow("refinements", string.Empty, string.Empty, decision.Refinements,
            "links inside a higher-ranked link on both sides, kept as links of their own"));
        report.Add(new ReportRow("orphans", string.Empty, string.Empty, orphans,
            $"links kept because the competition would leave a word of {input.FromText} with none (at least {MappingMethods.OrphanFloor} sure)"));
        report.Add(new ReportRow("bare-words", string.Empty, string.Empty, bare,
            $"words of {input.FromText} the competition alone would leave with no link"));
        report.Add(new ReportRow("bare-words-left", string.Empty, string.Empty, left,
            $"words of {input.FromText} still with no link after the kept ones: their links are under {MappingMethods.OrphanFloor}"));
        report.Add(new ReportRow("held-originals", string.Empty, string.Empty, decision.HeldOriginals,
            $"links withdrawn because a surer link of another method renders their word of {input.ToText} from other words, not one rendering with them"));
        if (decision.Collisions > 0)
        {
            report.Add(new ReportRow("id-collisions", string.Empty, string.Empty, decision.Collisions,
                "links whose words hashed to an id another link of the pair had taken, numbered by hashing again"));
        }

        Report(input, entries, final, decision.Stale, decision.Lost, report);
        return new Output(final, methods, report);
    }

    private static Decision Decide(Input input)
    {
        var entries = new List<Entry>();
        var laid = MappingMethods.LaysStrong(input.FromText, input.ToText);
        var attachedBelow = MappingMethods.AttachedBelowComposed(input.Pair);
        foreach (var (file, rows) in input.Methods.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            for (var i = 0; i < rows.Count; i++)
            {
                entries.Add(new Entry(file, i, rows[i] with { Status = null }, laid, attachedBelow));
            }
        }

        var report = new List<ReportRow>();
        var (stale, lost) = Stale(input, entries, report);
        var pinned = Rule(input, entries);
        Floor(input, entries);
        Supersede(entries);
        Pin(input, entries);
        if (laid)
        {
            NarrowLaidStrong(entries, pinned, input.Yielded ?? [], report);
        }

        var active = entries.Where(e => e.Status is null && !FillsSilence(e.Row.Method)).ToList();
        var candidates = active
            .GroupBy(e => e.Row.Shape, StringComparer.Ordinal)
            .Select(group =>
            {
                var rows = group.OrderBy(e => e, TopFirst).ToList();
                return new Candidate(group.Key, rows, rows[0]);
            })
            .ToList();

        foreach (var candidate in candidates)
        {
            foreach (var row in candidate.Rows.Where(r => r.Row.Relation != candidate.Top.Row.Relation))
            {
                row.Status = MappingStatus.WithdrawnBy(candidate.Top.Row.Method);
            }

            candidate.Rows.RemoveAll(r => r.Status is not null);
            candidate.Rank = pinned.Contains(candidate.Shape)
                ? MappingMethods.Pinned
                : !MappingMethods.IsAbsence(candidate.Top.Row.Relation)
                    ? candidate.Top.Rank
                    : MappingMethods.StatesAbsence(candidate.Top.Row.Method)
                        ? Math.Max(MappingMethods.StatedAbsence, candidate.Top.Rank)
                        : candidate.Top.Row.Method == MappingMethods.Evidentia
                            ? MappingMethods.EvidentiaAbsence
                            : candidate.Top.Rank;
            candidate.Sort = MappingText.SortKey(candidate.Top.Row.From, candidate.Top.Row.To, input.FromText, input.ToText);
        }

        WithdrawUnsupported(candidates, pinned, report);
        GiveWay(candidates, pinned);

        candidates.Sort((a, b) =>
        {
            var order = b.Rank.CompareTo(a.Rank);
            return order != 0 ? order : CompareBySort(a, b);
        });

        var held = new Held(input.Words);
        var (accepted, withdrawn, refinements, heldOriginals) = Compete(candidates, held);
        if (input.Hold is { } hold)
        {
            HoldComposed(hold, accepted, withdrawn, held, report);
        }

        var orphans = KeepOrphans(accepted, withdrawn, pinned, held);
        Attach(input, entries, accepted);
        Inherit(input, entries, accepted);
        Settle(input, entries, accepted);
        accepted.Sort(CompareBySort);
        var (final, collisions) = Finalise(input, accepted);
        if (input.Verses is { } verses)
        {
            final = WithdrawCrossings(verses, accepted, final);
        }

        return new Decision(entries, report, stale, lost, accepted, final, refinements, orphans, collisions, heldOriginals);
    }

    /// <summary>
    /// Two pairs of the same texts the other way round are merged apart, but the reader takes a word's links from both: a word
    /// one of them says has no counterpart and the other renders would be shown supplied and rendered at once. Where the two
    /// pairs' standing links meet so, the higher-ranked keeps the word and the other is withdrawn whole, a correspondence
    /// before an absence of the same rank; a link that loses to a link which itself lost does not lose. Both pairs' merges
    /// decide the same contest from the same inputs, so each withdraws its own losers and neither keeps a word the other lost.
    /// No other link is put in a withdrawn one's place.
    /// </summary>
    private static List<FinalRow> WithdrawAgainstReverse(Input input, Decision own, Decision reverse)
    {
        var pair = input.Pair;
        var reversePair = input.Reverse!.Pair;

        // A word is named by whether it is a word of this pair's FROM text, and its key.
        static IEnumerable<(bool FromText, string Key)> Words(Candidate link, bool isOwn, bool absent)
        {
            var relation = link.Top.Row.Relation;
            var from = MappingText.Split(link.Top.Row.From).Select(k => (isOwn, k));
            var to = MappingText.Split(link.Top.Row.To).Select(k => (!isOwn, k));
            if (MappingMethods.IsAbsence(relation) != absent)
            {
                return [];
            }

            return !absent ? from.Concat(to) : relation == "expands" ? from : to;
        }

        var links = own.Standing.Select(c => (Pair: pair, Link: c, Own: true))
            .Concat(reverse.Standing.Select(c => (Pair: reversePair, Link: c, Own: false))).ToList();
        var rendered = new Dictionary<(bool, string), List<int>>();
        var absent = new Dictionary<(bool, string), List<int>>();
        for (var i = 0; i < links.Count; i++)
        {
            foreach (var (index, words) in new[] { (rendered, Words(links[i].Link, links[i].Own, false)), (absent, Words(links[i].Link, links[i].Own, true)) })
            {
                foreach (var word in words)
                {
                    if (!index.TryGetValue(word, out var list))
                    {
                        index[word] = list = [];
                    }

                    list.Add(i);
                }
            }
        }

        var opponents = new Dictionary<int, HashSet<int>>();
        foreach (var (word, absences) in absent)
        {
            if (!rendered.TryGetValue(word, out var renderings))
            {
                continue;
            }

            foreach (var a in absences)
            {
                foreach (var r in renderings.Where(r => links[r].Own != links[a].Own))
                {
                    (opponents.TryGetValue(a, out var mine) ? mine : opponents[a] = []).Add(r);
                    (opponents.TryGetValue(r, out var theirs) ? theirs : opponents[r] = []).Add(a);
                }
            }
        }

        if (opponents.Count == 0)
        {
            return own.Final;
        }

        var order = opponents.Keys.ToList();
        order.Sort((a, b) =>
        {
            var (x, y) = (links[a], links[b]);
            var compare = y.Link.Rank.CompareTo(x.Link.Rank);
            if (compare == 0) compare = MappingMethods.IsAbsence(x.Link.Top.Row.Relation).CompareTo(MappingMethods.IsAbsence(y.Link.Top.Row.Relation));
            if (compare == 0) compare = string.CompareOrdinal(x.Pair, y.Pair);
            return compare != 0 ? compare : CompareBySort(x.Link, y.Link);
        });

        var place = order.Select((link, at) => (link, at)).ToDictionary(p => p.link, p => p.at);
        var kept = new HashSet<int>();
        var withdrawn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in order)
        {
            var winners = opponents[link].Where(kept.Contains).ToList();
            if (winners.Count == 0)
            {
                kept.Add(link);
                continue;
            }

            if (!links[link].Own)
            {
                continue;
            }

            var winner = links[winners.MinBy(w => place[w])];
            foreach (var row in links[link].Link.Rows)
            {
                row.Status = MappingStatus.WithdrawnBy($"{winner.Link.Top.Row.Method} in {winner.Pair}");
            }

            withdrawn.Add(links[link].Link.Top.Row.From + "|" + links[link].Link.Top.Row.To);
        }

        return withdrawn.Count == 0 ? own.Final : [.. own.Final.Where(r => !withdrawn.Contains(r.From + "|" + r.To))];
    }

    /// <summary>
    /// The rows citing a verse whose text moved, or which is gone, since they were made. A verse whose text hash moved but
    /// whose words still read the same (its fold then and now agree) has not moved for its rows: only marks or punctuation
    /// changed, and every cited key still names the word it named.
    /// </summary>
    private static (HashSet<string> Drawn, Dictionary<(string File, string Method, string Source), int> Lost) Stale(
        Input input, List<Entry> entries, List<ReportRow> report)
    {
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        var lost = new Dictionary<(string File, string Method, string Source), int>();
        var fromManifest = input.Manifests.GetValueOrDefault(input.FromText);
        var toManifest = input.Manifests.GetValueOrDefault(input.ToText);
        foreach (var (text, manifest) in new[] { (input.FromText, fromManifest), (input.ToText, toManifest) })
        {
            if (manifest is null)
            {
                report.Add(new ReportRow("unchecked", string.Empty, string.Empty, 0, $"{text} has no verse manifest yet: its changed verses cannot be told"));
            }
        }

        if (fromManifest is null && toManifest is null)
        {
            return (drawn, lost);
        }

        var verdicts = new Dictionary<(bool From, string Verse), bool>();
        var readSame = 0;
        bool Moved(bool from, string key)
        {
            var verse = key[..key.LastIndexOf('.')];
            if (verdicts.TryGetValue((from, verse), out var moved))
            {
                return moved;
            }

            var (text, manifest) = from ? (input.FromText, fromManifest) : (input.ToText, toManifest);
            var verseKey = VerseKey.Parse(verse);
            moved = manifest is not null
                    && (!manifest.TryGetValue(verseKey, out var now)
                        || (input.Hashes.TryGetValue((text, verseKey), out var then) && then != now));
            if (moved && manifest!.ContainsKey(verseKey) && input.Folds?.TryGetValue((text, verseKey), out var foldThen) == true
                && input.FoldNow?.Invoke(text, verseKey) == foldThen)
            {
                moved = false;
                readSame++;
            }

            verdicts[(from, verse)] = moved;
            return moved;
        }

        foreach (var entry in entries)
        {
            if (input.Remade?.TryGetValue(entry.File, out var kept) == true && !kept.Contains(entry.Row.Source))
            {
                continue;
            }

            if (MappingText.Split(entry.Row.From).Any(k => Moved(true, k)) || MappingText.Split(entry.Row.To).Any(k => Moved(false, k)))
            {
                entry.Status = MappingStatus.Stale;
                if (MappingMethods.Drawn(entry.Row.Method))
                {
                    drawn.Add(entry.Row.Method);
                }
                else
                {
                    var key = (entry.File, entry.Row.Method, entry.Row.Source);
                    lost[key] = lost.GetValueOrDefault(key) + 1;
                }
            }
        }

        if (readSame > 0)
        {
            report.Add(new ReportRow("read-same", string.Empty, string.Empty, readSame,
                "cited verses whose text moved but whose words read the same, only marks or punctuation otherwise: their rows stand"));
        }

        return (drawn, lost);
    }

    /// <summary>
    /// A newer EVIDENTIA run replaces an older one within what it covers: the books it gave verdicts in, in
    /// the tiers it gave them in (a run applied for the attached tier alone decided nothing about the safe
    /// tier). An older run's claim there is superseded; outside it, the older run stands. Runs are ordered
    /// by their number.
    /// </summary>
    private static void Supersede(List<Entry> entries)
    {
        static int Book(MappingRow row)
        {
            var key = MappingText.Split(row.From.Length > 0 ? row.From : row.To).First();
            return int.Parse(key[..key.IndexOf('.')], System.Globalization.CultureInfo.InvariantCulture);
        }

        var verdicts = entries
            .Where(e => e.Status is null && e.Row.Method == MappingMethods.Evidentia)
            .Select(e => (Entry: e, Run: MappingMethods.EvidentiaRun(e.Row.Source), Tier: MappingMethods.Tier(e.Row.Evidence) ?? string.Empty))
            .Where(v => v.Run is not null)
            .Select(v => (v.Entry, Run: v.Run!.Value, v.Tier, Book: Book(v.Entry.Row)))
            .ToList();
        var newest = new Dictionary<(string Tier, int Book), int>();
        foreach (var verdict in verdicts)
        {
            if (!newest.TryGetValue((verdict.Tier, verdict.Book), out var run) || run < verdict.Run)
            {
                newest[(verdict.Tier, verdict.Book)] = verdict.Run;
            }
        }

        foreach (var verdict in verdicts)
        {
            var run = newest[(verdict.Tier, verdict.Book)];
            if (run > verdict.Run)
            {
                verdict.Entry.Status = MappingStatus.SupersededBy(run);
            }
        }
    }

    /// <summary>
    /// An approved EVIDENTIA verdict that a word has no counterpart outranks a Strong pairing laid onto the text from another
    /// edition (the owner's order, NOT-0218: a verdict ranks below a text's own numbers and above numbers laid from elsewhere,
    /// which pair a supplied word with the phrase it stands in, "el Cristo"). The absent word is taken out of the laid link, as a
    /// ruling takes a word out of a source's rows, and the rest of the link stands as drawn; a link left with no word on that
    /// side is withdrawn by the verdict. The verdict narrows the laid link whatever else claims the word: against every other
    /// method its absence still gives way (<see cref="GiveWay"/>). A pinned shape is never narrowed. A laid row the producer left
    /// to a stated link because its words were not the link's (<paramref name="yielded"/>) is narrowed the same way and becomes a
    /// claim on that link where it then names exactly the link's words.
    /// </summary>
    private static void NarrowLaidStrong(List<Entry> entries, HashSet<string> pinned, IReadOnlyList<MappingRow> yielded, List<ReportRow> report)
    {
        var absentFrom = new HashSet<string>(StringComparer.Ordinal);
        var absentTo = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in entries.Where(e => e.Status is null && e.Row.Method == MappingMethods.Evidentia && MappingMethods.IsAbsence(e.Row.Relation))
                     .Select(e => e.Row))
        {
            if (row.Relation == "omits")
            {
                absentTo.UnionWith(MappingText.Split(row.To));
            }
            else
            {
                absentFrom.UnionWith(MappingText.Split(row.From));
            }
        }

        if (absentFrom.Count == 0 && absentTo.Count == 0)
        {
            return;
        }

        (string From, string To)? Narrowed(MappingRow row)
        {
            var from = MappingText.Split(row.From).Where(k => !absentFrom.Contains(k)).ToList();
            var to = MappingText.Split(row.To).Where(k => !absentTo.Contains(k)).ToList();
            return from.Count == 0 || to.Count == 0 ? null : (string.Join(' ', from), string.Join(' ', to));
        }

        foreach (var entry in entries.Where(e => e.Status is null && e.Row.Method == MappingMethods.Strong
                                                 && !MappingMethods.IsAbsence(e.Row.Relation) && !pinned.Contains(e.Row.Shape)).ToList())
        {
            var narrowed = Narrowed(entry.Row);
            if (narrowed is { } same && same.From == entry.Row.From && same.To == entry.Row.To)
            {
                continue;
            }

            if (narrowed is not { } left)
            {
                entry.Status = MappingStatus.WithdrawnBy(MappingMethods.Evidentia);
                continue;
            }

            entry.Status = MappingStatus.NarrowedByEvidentia;
            entries.Add(new Entry(entry.File, -1, entry.Row with
            {
                From = left.From,
                To = left.To,
                Roles = KeptRoles(entry.Row.Roles, MappingText.Split(left.From).ToHashSet(StringComparer.Ordinal)),
            }, laidStrong: true));
        }

        var stated = entries.Where(e => e.Status is null && MappingMethods.StatesAbsence(e.Row.Method) && !MappingMethods.IsAbsence(e.Row.Relation))
            .Select(e => e.Row.Shape).ToHashSet(StringComparer.Ordinal);
        var regained = 0;
        foreach (var row in yielded)
        {
            if (Narrowed(row) is { } narrowed && (narrowed.From != row.From || narrowed.To != row.To)
                && stated.Contains(narrowed.From + "|" + narrowed.To))
            {
                entries.Add(new Entry(MappingMethods.Strong, -1, row with
                {
                    From = narrowed.From,
                    To = narrowed.To,
                    Roles = KeptRoles(row.Roles, MappingText.Split(narrowed.From).ToHashSet(StringComparer.Ordinal)),
                    Evidence = Loading.Links.TaggedTextLinkLoader.CorroborationNote,
                    Status = null,
                }, laidStrong: true));
                regained++;
            }
        }

        if (regained > 0)
        {
            report.Add(new ReportRow("regained", MappingMethods.Strong, MappingMethods.Evidentia, regained,
                "laid Strong rows the producer left to a stated link, claims on it once EVIDENTIA's absent words are out"));
        }
    }

    /// <summary>The roles of a link's FROM words that name only words still in it, or null when none is left.</summary>
    private static string? KeptRoles(string? roles, HashSet<string> from)
    {
        if (roles is null)
        {
            return null;
        }

        var kept = roles.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(role =>
        {
            var equals = role.IndexOf('=');
            var at = role.LastIndexOf('@');
            return equals > 0 && from.Contains(role[..equals]) && (at < 0 || from.Contains(role[(at + 1)..]));
        }).ToList();
        return kept.Count == 0 ? null : string.Join(' ', kept);
    }

    /// <summary>
    /// A link every claim of which may only support another method's (<see cref="MappingMethods.OnlySupports"/>) is
    /// withdrawn before the competition, so it neither takes a word nor is kept for one the competition leaves bare.
    /// </summary>
    private static void WithdrawUnsupported(List<Candidate> candidates, HashSet<string> pinned, List<ReportRow> report)
    {
        var withdrawn = candidates.RemoveAll(candidate =>
        {
            if (pinned.Contains(candidate.Shape) || !candidate.Rows.All(r => MappingMethods.OnlySupports(r.Row.Evidence)))
            {
                return false;
            }

            foreach (var row in candidate.Rows)
            {
                row.Status = MappingStatus.Unsupported;
            }

            return true;
        });

        if (withdrawn > 0)
        {
            report.Add(new ReportRow("unsupported", string.Empty, string.Empty, withdrawn,
                "links whose every claim may only support another method's link, and no other method's row stands in their shape"));
        }
    }

    /// <summary>
    /// An EVIDENTIA absence on a word that a correspondence claimed by anything but the aligner names gives
    /// way to it (<see cref="MappingMethods.EvidentiaAbsence"/>): on the TO side for an omission, on the FROM
    /// side for an expansion.
    /// </summary>
    private static void GiveWay(List<Candidate> candidates, HashSet<string> pinned)
    {
        var from = new HashSet<string>(StringComparer.Ordinal);
        var to = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (!MappingMethods.IsAbsence(candidate.Top.Row.Relation) && !MappingMethods.OnlyTheAligner(candidate.Rows.Select(r => r.Row.Method)))
            {
                from.UnionWith(MappingText.Split(candidate.Top.Row.From));
                to.UnionWith(MappingText.Split(candidate.Top.Row.To));
            }
        }

        foreach (var candidate in candidates)
        {
            var row = candidate.Top.Row;
            if (row.Method != MappingMethods.Evidentia || !MappingMethods.IsAbsence(row.Relation) || pinned.Contains(candidate.Shape))
            {
                continue;
            }

            var contested = row.Relation == "omits" ? MappingText.Split(row.To).Any(to.Contains) : MappingText.Split(row.From).Any(from.Contains);
            if (contested)
            {
                candidate.Rank = MappingMethods.GivesWay;
            }
        }
    }

    /// <summary>The methods whose rows take part in no competition: they only fill words the standing links leave silent.</summary>
    private static bool FillsSilence(string method) => method is MappingMethods.Settled or MappingMethods.Attached or MappingMethods.Inherited;

    /// <summary>
    /// Whether the correspondence a row hangs on (<see cref="AttachedSource.Head"/>) stands: a standing link renders both its
    /// words. True for a row that hangs on none.
    /// </summary>
    private static bool HeadStands(MappingRow row, List<Candidate> accepted, Dictionary<string, List<Candidate>> byFrom)
    {
        if (AttachedSource.Head(row.Evidence) is not var (from, to))
        {
            return true;
        }

        var toKeys = MappingText.Split(to).ToList();
        return MappingText.Split(from).FirstOrDefault() is { } first && byFrom.TryGetValue(first, out var links)
               && links.Any(link => MappingText.Split(from).All(MappingText.Split(link.Top.Row.From).Contains)
                                    && toKeys.All(MappingText.Split(link.Top.Row.To).Contains));
    }

    /// <summary>The standing correspondences by each word of the first text they name.</summary>
    private static Dictionary<string, List<Candidate>> ByFrom(List<Candidate> accepted)
    {
        var byFrom = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
        foreach (var candidate in accepted.Where(c => !MappingMethods.IsAbsence(c.Top.Row.Relation)))
        {
            foreach (var key in MappingText.Split(candidate.Top.Row.From))
            {
                if (!byFrom.TryGetValue(key, out var list))
                {
                    byFrom[key] = list = [];
                }

                list.Add(candidate);
            }
        }

        return byFrom;
    }

    /// <summary>
    /// The attached words (<see cref="AttachedSource"/>), once every other link has stood or fallen: an attached row stands only
    /// where the correspondence it was read from stands, none of its words of the first text is named by a standing link or an
    /// attached row set before it, and each of its words of the second text is either that correspondence's own (the word carrying
    /// the suffix a pronoun renders) or named by nothing. It takes no word from a link; one that finds its head gone is
    /// <see cref="MappingStatus.Unheaded"/>, one that finds a word named is withdrawn by the method naming it.
    /// </summary>
    private static void Attach(Input input, List<Entry> entries, List<Candidate> accepted)
    {
        var attached = entries
            .Where(e => e.Status is null && e.Row.Method == MappingMethods.Attached)
            .GroupBy(e => e.Row.Shape, StringComparer.Ordinal)
            .Select(group =>
            {
                var rows = group.OrderBy(e => e, TopFirst).ToList();
                return new Candidate(group.Key, rows, rows[0])
                {
                    Rank = MappingMethods.GivesWay,
                    Sort = MappingText.SortKey(rows[0].Row.From, rows[0].Row.To, input.FromText, input.ToText),
                };
            })
            .ToList();
        if (attached.Count == 0)
        {
            return;
        }

        attached.Sort(CompareBySort);
        var byFrom = ByFrom(accepted);
        var from = new Dictionary<string, string>(StringComparer.Ordinal);
        var to = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var candidate in accepted)
        {
            foreach (var key in MappingText.Split(candidate.Top.Row.From))
            {
                from.TryAdd(key, candidate.Top.Row.Method);
            }

            foreach (var key in MappingText.Split(candidate.Top.Row.To))
            {
                to.TryAdd(key, candidate.Top.Row.Method);
            }
        }

        foreach (var candidate in attached)
        {
            var row = candidate.Top.Row;
            string? status = null;
            if (!HeadStands(row, accepted, byFrom))
            {
                status = MappingStatus.Unheaded;
            }
            else
            {
                var head = MappingText.Split(AttachedSource.Head(row.Evidence)?.To ?? string.Empty).ToHashSet(StringComparer.Ordinal);
                var holder = MappingText.Split(row.From).Select(key => from.GetValueOrDefault(key)).FirstOrDefault(m => m is not null)
                             ?? MappingText.Split(row.To).Where(key => !head.Contains(key)).Select(key => to.GetValueOrDefault(key)).FirstOrDefault(m => m is not null);
                status = holder is null ? null : MappingStatus.WithdrawnBy(holder);
            }

            if (status is not null)
            {
                foreach (var entry in candidate.Rows)
                {
                    entry.Status = status;
                }

                continue;
            }

            foreach (var key in MappingText.Split(row.From))
            {
                from[key] = MappingMethods.Attached;
            }

            foreach (var key in MappingText.Split(row.To))
            {
                to.TryAdd(key, MappingMethods.Attached);
            }

            accepted.Add(candidate);
        }
    }

    /// <summary>
    /// The rows inherited from another edition of the same Greek (<see cref="InheritedSource"/>), once the pair's own links and
    /// attached words have stood or fallen. An inherited link stands only where no link of the pair's own names any of its words,
    /// of either text: it fills a silence both sides share and never sets a second word beside one the pair's own reading placed.
    /// Inherited links do not hold words against each other, so the other edition's phrase and its refinements inside it stand
    /// together as they stood there. An inherited absence stands only where nothing, an inherited link included, names its words
    /// on its own side. One that finds a word named is withdrawn by the method naming it.
    /// </summary>
    private static void Inherit(Input input, List<Entry> entries, List<Candidate> accepted)
    {
        var inherited = entries
            .Where(e => e.Status is null && e.Row.Method == MappingMethods.Inherited)
            .GroupBy(e => e.Row.Shape, StringComparer.Ordinal)
            .Select(group =>
            {
                var rows = group.OrderBy(e => e, TopFirst).ToList();
                return new Candidate(group.Key, rows, rows[0])
                {
                    Rank = MappingMethods.GivesWay,
                    Sort = MappingText.SortKey(rows[0].Row.From, rows[0].Row.To, input.FromText, input.ToText),
                };
            })
            .ToList();
        if (inherited.Count == 0)
        {
            return;
        }

        inherited.Sort(CompareBySort);
        var from = new Dictionary<string, string>(StringComparer.Ordinal);
        var to = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var candidate in accepted)
        {
            foreach (var key in MappingText.Split(candidate.Top.Row.From))
            {
                from.TryAdd(key, candidate.Top.Row.Method);
            }

            foreach (var key in MappingText.Split(candidate.Top.Row.To))
            {
                to.TryAdd(key, candidate.Top.Row.Method);
            }
        }

        static void Withdraw(Candidate candidate, string holder)
        {
            foreach (var entry in candidate.Rows)
            {
                entry.Status = MappingStatus.WithdrawnBy(holder);
            }
        }

        var links = new List<Candidate>();
        foreach (var candidate in inherited.Where(c => !MappingMethods.IsAbsence(c.Top.Row.Relation)))
        {
            var row = candidate.Top.Row;
            var holder = MappingText.Split(row.From).Select(key => from.GetValueOrDefault(key))
                .Concat(MappingText.Split(row.To).Select(key => to.GetValueOrDefault(key)))
                .FirstOrDefault(method => method is not null);
            if (holder is not null)
            {
                Withdraw(candidate, holder);
                continue;
            }

            links.Add(candidate);
        }

        foreach (var candidate in links)
        {
            foreach (var key in MappingText.Split(candidate.Top.Row.From))
            {
                from.TryAdd(key, MappingMethods.Inherited);
            }

            foreach (var key in MappingText.Split(candidate.Top.Row.To))
            {
                to.TryAdd(key, MappingMethods.Inherited);
            }

            accepted.Add(candidate);
        }

        foreach (var candidate in inherited.Where(c => MappingMethods.IsAbsence(c.Top.Row.Relation)))
        {
            var row = candidate.Top.Row;
            var (named, words) = row.Relation == "expands" ? (from, MappingText.Split(row.From).ToList()) : (to, MappingText.Split(row.To).ToList());
            if (words.Select(key => named.GetValueOrDefault(key)).FirstOrDefault(method => method is not null) is { } holder)
            {
                Withdraw(candidate, holder);
                continue;
            }

            foreach (var key in words)
            {
                named[key] = MappingMethods.Inherited;
            }

            accepted.Add(candidate);
        }
    }

    /// <summary>
    /// The settled absences (<see cref="SettledSource"/>), once every other link has stood or fallen: a settled row stands only
    /// where no standing link names any of its words on its own side, the TO side for an omission and the FROM side for an
    /// expansion, and no settled row set before it does. It takes no word from a link and keeps none from being made; one
    /// that finds its word named is withdrawn by that link's method.
    /// </summary>
    private static void Settle(Input input, List<Entry> entries, List<Candidate> accepted)
    {
        var from = new Dictionary<string, string>(StringComparer.Ordinal);
        var to = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var candidate in accepted)
        {
            var method = candidate.Top.Row.Method;
            foreach (var key in MappingText.Split(candidate.Top.Row.From))
            {
                from.TryAdd(key, method);
            }

            foreach (var key in MappingText.Split(candidate.Top.Row.To))
            {
                to.TryAdd(key, method);
            }
        }

        var settled = entries
            .Where(e => e.Status is null && e.Row.Method == MappingMethods.Settled)
            .GroupBy(e => e.Row.Shape, StringComparer.Ordinal)
            .Select(group =>
            {
                var rows = group.OrderBy(e => e, TopFirst).ToList();
                return new Candidate(group.Key, rows, rows[0])
                {
                    Rank = MappingMethods.GivesWay,
                    Sort = MappingText.SortKey(rows[0].Row.From, rows[0].Row.To, input.FromText, input.ToText),
                };
            })
            .ToList();
        settled.Sort(CompareBySort);
        var byFrom = settled.Any(c => AttachedSource.Head(c.Top.Row.Evidence) is not null) ? ByFrom(accepted) : [];

        foreach (var candidate in settled)
        {
            var row = candidate.Top.Row;
            if (!HeadStands(row, accepted, byFrom))
            {
                foreach (var entry in candidate.Rows)
                {
                    entry.Status = MappingStatus.Unheaded;
                }

                continue;
            }

            var (named, words) = row.Relation switch
            {
                "expands" => (from, MappingText.Split(row.From).ToList()),
                "omits" => (to, MappingText.Split(row.To).ToList()),
                _ => throw new InvalidDataException(
                    $"{input.Pair}: a settled row states an absence, expands or omits, not '{row.Relation}' ({row.From}|{row.To})."),
            };

            if (words.Select(key => named.GetValueOrDefault(key)).FirstOrDefault(method => method is not null) is { } holder)
            {
                foreach (var entry in candidate.Rows)
                {
                    entry.Status = MappingStatus.WithdrawnBy(holder);
                }

                continue;
            }

            foreach (var key in words)
            {
                named[key] = MappingMethods.Settled;
            }

            accepted.Add(candidate);
        }
    }

    /// <summary>
    /// An accepted shape no standing claim proposes becomes a link of method ruling. Run after the steps that withdraw
    /// claims (floors, supersession), so a shape proposed only by a claim they withdraw still stands.
    /// </summary>
    private static void Pin(Input input, List<Entry> entries)
    {
        foreach (var ruling in input.Rulings.Where(r => r.Action == RulingRow.Accept))
        {
            var from = Normal(ruling.From, input.FromText);
            var to = Normal(ruling.To, input.ToText);
            var shape = from + "|" + to;
            if (!entries.Any(e => e.Status is null && e.Row.Shape == shape && !FillsSilence(e.Row.Method)))
            {
                entries.Add(new Entry(MappingMethods.Ruling, -1, new MappingRow(from, to,
                    ruling.Relation.Length == 0 ? "renders" : ruling.Relation, MappingMethods.Ruling, null,
                    "a ruling of this project: " + ruling.Reason, null, null, null), false));
            }
        }
    }

    /// <summary>Applies the rulings; returns the pinned shapes.</summary>
    private static HashSet<string> Rule(Input input, List<Entry> entries)
    {
        var pinned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ruling in input.Rulings)
        {
            var from = Normal(ruling.From, input.FromText);
            var to = Normal(ruling.To, input.ToText);
            bool Sourced(Entry e) => ruling.Source.Length == 0 || e.Row.Source.StartsWith(ruling.Source, StringComparison.Ordinal);
            bool Related(Entry e) => ruling.Relation.Length == 0 || e.Row.Relation == ruling.Relation;
            if (ruling.Action == RulingRow.Accept)
            {
                pinned.Add(from + "|" + to);
                continue;
            }

            if (ruling.Action != RulingRow.Refuse)
            {
                throw new InvalidDataException($"{input.Pair}: a ruling is refuse or accept, not '{ruling.Action}'.");
            }

            if (from.Length > 0 && to.Length > 0)
            {
                foreach (var entry in entries.Where(e => e.Status is null && e.Row.From == from && e.Row.To == to && Sourced(e) && Related(e)))
                {
                    entry.Status = MappingStatus.RefusedByRuling;
                }

                continue;
            }

            if (ruling.Source.Length == 0)
            {
                throw new InvalidDataException($"{input.Pair}: a ruling on one side's words names the source whose rows lose them.");
            }

            var onFrom = from.Length > 0;
            var words = MappingText.Split(onFrom ? from : to).ToHashSet(StringComparer.Ordinal);
            foreach (var entry in entries.Where(e => e.Status is null && Sourced(e) && Related(e)).ToList())
            {
                var side = MappingText.Split(onFrom ? entry.Row.From : entry.Row.To).ToList();
                if (!side.Any(words.Contains))
                {
                    continue;
                }

                var left = string.Join(' ', side.Where(k => !words.Contains(k)));
                if (left.Length == 0)
                {
                    entry.Status = MappingStatus.RefusedByRuling;
                    continue;
                }

                entry.Status = MappingStatus.NarrowedByRuling;
                entries.Add(new Entry(entry.File, -1, onFrom ? entry.Row with { From = left } : entry.Row with { To = left },
                    MappingMethods.LaysStrong(input.FromText, input.ToText)));
            }
        }

        return pinned;
    }

    /// <summary>
    /// Refuses the composed rows under the floor the pair sets by hand for their combination of readings, and the aligner rows
    /// under the floor it sets for its own model, before the competition. Nothing is made for the words they leave: a link of
    /// another method that the refused one would have withdrawn stands in the competition as it would have without it, and a
    /// word nothing else claims stays bare until EVIDENTIA reads it.
    /// </summary>
    private static void Floor(Input input, List<Entry> entries)
    {
        if (input.Floors is not { Count: > 0 } floors)
        {
            return;
        }

        var aligner = HandFloors.ForAligner(floors);
        foreach (var entry in entries.Where(e => e.Status is null && e.Row.Method is MappingMethods.Composed or MappingMethods.Aligner))
        {
            var floor = entry.Row.Method == MappingMethods.Aligner ? aligner : HandFloors.For(floors, entry.Row.Source);
            if (floor is not null && floor.Refuses(entry.Row.Confidence))
            {
                entry.Status = floor.Status;
            }
        }
    }

    private static string Normal(string keys, string text) =>
        keys.Length == 0 ? string.Empty : MappingText.Keys(MappingText.Split(keys).Select(k => WordKey.Parse(k, text)));

    /// <summary>The standing correspondences, by each word of the first text and of the second they name.</summary>
    private sealed class Held(RenderingWords? words)
    {
        private sealed record Holder(
            Candidate Link, List<string> From, HashSet<string> FromSet, HashSet<string> To, int Rank, string Method, bool Sure, double Certainty);

        private readonly Dictionary<string, List<Holder>> _byFrom = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Holder>> _byTo = new(StringComparer.Ordinal);

        /// <summary>Takes a link that stood out of the standing ones again.</summary>
        public void Withdraw(Candidate candidate)
        {
            foreach (var (index, keys) in new[] { (_byFrom, candidate.Top.Row.From), (_byTo, candidate.Top.Row.To) })
            {
                foreach (var key in MappingText.Split(keys))
                {
                    if (index.TryGetValue(key, out var list))
                    {
                        list.RemoveAll(holder => ReferenceEquals(holder.Link, candidate));
                    }
                }
            }
        }

        public void Stand(Candidate candidate, List<string> from, List<string> to, bool sure)
        {
            var holder = new Holder(candidate, from, from.ToHashSet(StringComparer.Ordinal), to.ToHashSet(StringComparer.Ordinal), candidate.Rank,
                candidate.Top.Row.Method, sure && words?.Slight(from) != true, Certainty(candidate));
            foreach (var (index, keys) in new[] { (_byFrom, from), (_byTo, to) })
            {
                foreach (var key in keys)
                {
                    if (!index.TryGetValue(key, out var list))
                    {
                        index[key] = list = [];
                    }

                    list.Add(holder);
                }
            }
        }

        /// <summary>Whether a standing link names every word of a candidate on both sides.</summary>
        public bool Inside(List<string> from, List<string> to) =>
            from.Count > 0 && to.Count > 0 && _byFrom.TryGetValue(from[0], out var holders)
            && holders.Any(h => from.All(h.FromSet.Contains) && to.All(h.To.Contains));

        /// <summary>
        /// The highest-ranked standing link that holds a word of the second text against a correspondence of lower rank and
        /// another method from other words of the first, with which it is not one rendering; null where none does. Only a
        /// sure link holds a word so (<see cref="MappingMethods.HoldsOriginal"/>), and only against a correspondence no surer
        /// by its own confidence than the link is, unless that correspondence's words are all conjunctions or articles.
        /// </summary>
        public (int Rank, string Method)? Original(List<string> from, List<string> to, int rank, string method, double certainty)
        {
            (int Rank, string Method)? best = null;
            var slight = words?.Slight(from) == true;
            foreach (var key in to)
            {
                if (!_byTo.TryGetValue(key, out var holders))
                {
                    continue;
                }

                foreach (var holder in holders)
                {
                    if (!holder.Sure || holder.Rank <= rank || holder.Method == method || (best is { } known && known.Rank >= holder.Rank)
                        || (!slight && certainty > holder.Certainty)
                        || RenderingWords.OneRendering(words, holder.From, from, between => GivenElsewhere(between, rank, holder.To, to)))
                    {
                        continue;
                    }

                    best = (holder.Rank, holder.Method);
                }
            }

            return best;
        }

        private bool GivenElsewhere(string key, int rank, HashSet<string> holderTo, List<string> to) =>
            _byFrom.TryGetValue(key, out var holders)
            && holders.Any(h => h.Rank > rank && !h.To.All(t => holderTo.Contains(t) || to.Contains(t)));
    }

    /// <summary>
    /// The greedy competition, highest rank first. A candidate that loses a word to a higher-ranked link
    /// but lies inside a standing link on both sides is a refinement of it and stands as a link of its own.
    /// Returns the candidates that stand, those withdrawn, how many stood as refinements, and how many were
    /// withdrawn for a word of the second text (<see cref="Held.Original"/>).
    /// </summary>
    private static (List<Candidate> Accepted, List<Candidate> Withdrawn, int Refinements, int HeldOriginals) Compete(List<Candidate> ordered, Held held)
    {
        var withdrawn = new List<Candidate>();
        var refinements = 0;
        var heldOriginals = 0;
        var fromHeld = new Dictionary<string, (int Rank, string Method)>(StringComparer.Ordinal);
        var toRendered = new Dictionary<string, (int Rank, string Method)>(StringComparer.Ordinal);
        var toAbsent = new Dictionary<string, (int Rank, string Method)>(StringComparer.Ordinal);
        var accepted = new List<Candidate>(ordered.Count);

        static void Strongest(Dictionary<string, (int Rank, string Method)> held, IEnumerable<string> keys, ref (int Rank, string Method) best)
        {
            foreach (var key in keys)
            {
                if (held.TryGetValue(key, out var holder) && holder.Rank > best.Rank)
                {
                    best = holder;
                }
            }
        }

        static void Hold(Dictionary<string, (int Rank, string Method)> held, IEnumerable<string> keys, int rank, string method)
        {
            foreach (var key in keys)
            {
                if (!held.TryGetValue(key, out var holder) || holder.Rank < rank)
                {
                    held[key] = (rank, method);
                }
            }
        }

        foreach (var candidate in ordered)
        {
            var from = MappingText.Split(candidate.Top.Row.From).ToList();
            var to = MappingText.Split(candidate.Top.Row.To).ToList();
            var relation = candidate.Top.Row.Relation;
            var method = candidate.Top.Row.Method;
            var best = (Rank: int.MinValue, Method: string.Empty);
            var byOriginal = false;
            switch (relation)
            {
                case "omits":
                    Strongest(toRendered, to, ref best);
                    Strongest(toAbsent, to, ref best);
                    break;
                case "expands":
                    Strongest(fromHeld, from, ref best);
                    break;
                default:
                    Strongest(fromHeld, from, ref best);
                    Strongest(toAbsent, to, ref best);
                    if (from.Count > 0 && held.Original(from, to, candidate.Rank, method, Certainty(candidate)) is { } original && original.Rank > best.Rank)
                    {
                        best = original;
                        byOriginal = true;
                    }

                    break;
            }

            if (best.Rank > candidate.Rank)
            {
                if (!MappingMethods.IsAbsence(relation) && held.Inside(from, to))
                {
                    refinements++;
                    accepted.Add(candidate);
                    continue;
                }

                foreach (var row in candidate.Rows)
                {
                    row.Status = MappingStatus.WithdrawnBy(best.Method);
                }

                withdrawn.Add(candidate);
                heldOriginals += byOriginal ? 1 : 0;
                continue;
            }

            switch (relation)
            {
                case "omits":
                    Hold(toAbsent, to, candidate.Rank, method);
                    break;
                case "expands":
                    Hold(fromHeld, from, candidate.Rank, method);
                    break;
                default:
                    Hold(fromHeld, from, candidate.Rank, method);
                    Hold(toRendered, to, candidate.Rank, method);
                    held.Stand(candidate, from, to, Sure(candidate));
                    break;
            }

            accepted.Add(candidate);
        }

        return (accepted, withdrawn, refinements, heldOriginals);
    }

    /// <summary>
    /// The pair's hold (<see cref="HandHold"/>), once the competition has decided which links stand: a standing composed link under
    /// the hold's confidence is refused where a standing composed link of at least that confidence, and surer than it, renders a
    /// word of the second text it names from words of the first it does not share. Two compositions are one method, so
    /// <see cref="Held.Original"/> never sets them against each other; and a word beside its holder is held too, since most
    /// such links stand next to the word that renders the original. The words it frees keep whatever else the merge
    /// gives them; a refused link is never kept as an orphan, being under <see cref="MappingMethods.OrphanFloor"/>.
    /// </summary>
    private static void HoldComposed(HandHold hold, List<Candidate> accepted, List<Candidate> withdrawn, Held held, List<ReportRow> report)
    {
        static bool Composed(Candidate c) => c.Top.Row.Method == MappingMethods.Composed && !MappingMethods.IsAbsence(c.Top.Row.Relation);
        static double Sureness(Candidate c) => c.Top.Row.Confidence ?? 1;

        var holders = new Dictionary<string, List<(HashSet<string> From, double Confidence)>>(StringComparer.Ordinal);
        foreach (var candidate in accepted.Where(c => Composed(c) && Sureness(c) >= hold.From))
        {
            var from = MappingText.Split(candidate.Top.Row.From).ToHashSet(StringComparer.Ordinal);
            foreach (var key in MappingText.Split(candidate.Top.Row.To))
            {
                if (!holders.TryGetValue(key, out var list))
                {
                    holders[key] = list = [];
                }

                list.Add((from, Sureness(candidate)));
            }
        }

        var refused = accepted
            .Where(c => Composed(c) && Sureness(c) < hold.From)
            .Where(c =>
            {
                var from = MappingText.Split(c.Top.Row.From).ToList();
                return MappingText.Split(c.Top.Row.To).Any(key => holders.TryGetValue(key, out var list)
                    && list.Any(h => h.Confidence > Sureness(c) && !from.Any(h.From.Contains)));
            })
            .ToList();

        foreach (var candidate in refused)
        {
            foreach (var row in candidate.Rows)
            {
                row.Status = hold.Status;
            }

            held.Withdraw(candidate);
        }

        accepted.RemoveAll(refused.Contains);
        withdrawn.AddRange(refused);
        report.Add(new ReportRow("held-composed", string.Empty, string.Empty, refused.Count,
            $"composed links under {HandFloor.Number(hold.From)} refused because a surer composed link renders their original word from other words"));
    }

    private static bool Sure(Candidate candidate) => MappingMethods.HoldsOriginal(candidate.Top.Row, candidate.Rank >= MappingMethods.Pinned);

    private static double Certainty(Candidate candidate) =>
        candidate.Rank >= MappingMethods.Pinned ? 1 : candidate.Top.Row.Confidence ?? 1;

    /// <summary>
    /// A word of the FROM text that the competition left with no standing link keeps its best withdrawn
    /// link, highest rank then surest first, if that link is sure enough (<see cref="MappingMethods.KeepsOrphan"/>)
    /// and contradicts no standing link: a correspondence is not put back over a word a standing absence holds,
    /// nor over a word of the second text a surer link holds against it (<see cref="Held.Original"/>), nor an
    /// absence over a word a standing correspondence renders.
    /// Returns how many links were kept so, how many words were bare before, and how many still are.
    /// </summary>
    private static (int Kept, int Bare, int Left) KeepOrphans(List<Candidate> accepted, List<Candidate> withdrawn, HashSet<string> pinned, Held standing)
    {
        var held = accepted.SelectMany(c => MappingText.Split(c.Top.Row.From)).ToHashSet(StringComparer.Ordinal);
        var bare = withdrawn.SelectMany(c => MappingText.Split(c.Top.Row.From)).Where(k => !held.Contains(k)).ToHashSet(StringComparer.Ordinal);
        var absentFrom = new HashSet<string>(StringComparer.Ordinal);
        var absentTo = new HashSet<string>(StringComparer.Ordinal);
        var renderedFrom = new HashSet<string>(StringComparer.Ordinal);
        var renderedTo = new HashSet<string>(StringComparer.Ordinal);
        void Stand(Candidate candidate)
        {
            var (from, to) = (MappingText.Split(candidate.Top.Row.From), MappingText.Split(candidate.Top.Row.To));
            switch (candidate.Top.Row.Relation)
            {
                case "omits":
                    absentTo.UnionWith(to);
                    break;
                case "expands":
                    absentFrom.UnionWith(from);
                    break;
                default:
                    renderedFrom.UnionWith(from);
                    renderedTo.UnionWith(to);
                    break;
            }
        }

        bool Contradicts(Candidate candidate)
        {
            var (from, to) = (MappingText.Split(candidate.Top.Row.From).ToList(), MappingText.Split(candidate.Top.Row.To).ToList());
            return candidate.Top.Row.Relation switch
            {
                "omits" => to.Any(renderedTo.Contains),
                "expands" => from.Any(renderedFrom.Contains),
                _ => from.Any(absentFrom.Contains) || to.Any(absentTo.Contains)
                     || standing.Original(from, to, candidate.Rank, candidate.Top.Row.Method, Certainty(candidate)) is not null,
            };
        }

        foreach (var candidate in accepted)
        {
            Stand(candidate);
        }

        var best = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        foreach (var candidate in withdrawn)
        {
            if (!MappingMethods.KeepsOrphan(candidate.Top.Row, pinned.Contains(candidate.Shape)) || Contradicts(candidate))
            {
                continue;
            }

            foreach (var key in MappingText.Split(candidate.Top.Row.From))
            {
                if (!held.Contains(key) && (!best.TryGetValue(key, out var other) || Better(candidate, other)))
                {
                    best[key] = candidate;
                }
            }
        }

        var kept = 0;
        foreach (var (key, candidate) in best.OrderBy(b => b.Value.Sort.First).ThenBy(b => b.Key, StringComparer.Ordinal))
        {
            if (held.Contains(key) || Contradicts(candidate))
            {
                continue;
            }

            foreach (var row in candidate.Rows)
            {
                row.Status = null;
            }

            Stand(candidate);
            if (!MappingMethods.IsAbsence(candidate.Top.Row.Relation))
            {
                standing.Stand(candidate, [.. MappingText.Split(candidate.Top.Row.From)], [.. MappingText.Split(candidate.Top.Row.To)], Sure(candidate));
            }

            held.UnionWith(MappingText.Split(candidate.Top.Row.From));
            accepted.Add(candidate);
            kept++;
        }

        return (kept, bare.Count, bare.Count(k => !held.Contains(k)));

        static bool Better(Candidate a, Candidate b)
        {
            var order = a.Rank.CompareTo(b.Rank);
            if (order == 0) order = (a.Top.Row.Confidence ?? 2).CompareTo(b.Top.Row.Confidence ?? 2);
            return order > 0 || (order == 0 && CompareBySort(a, b) < 0);
        }
    }

    /// <summary>
    /// <see cref="CrossingRule"/> over the standing links, once the verse links the final makes are known: a link withdrawn
    /// here leaves its words as they are, with no other link put in its place.
    /// </summary>
    private static List<FinalRow> WithdrawCrossings(PairFrames verses, List<Candidate> accepted, List<FinalRow> final)
    {
        var joined = VerseLinks.Joins(verses, final);
        var withdrawn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in accepted)
        {
            if (CrossingRule.Applies(candidate.Rows.Select(r => r.Row.Method))
                && CrossingRule.Withdraws(candidate.Top.Row.From, candidate.Top.Row.To, verses, joined))
            {
                foreach (var row in candidate.Rows)
                {
                    row.Status = MappingStatus.WithdrawnBy(CrossingRule.Name);
                }

                withdrawn.Add(candidate.Top.Row.From + "|" + candidate.Top.Row.To);
            }
        }

        return withdrawn.Count == 0 ? final : [.. final.Where(r => !withdrawn.Contains(r.From + "|" + r.To))];
    }

    /// <summary>The final's rows, links in key order, each numbered from its words.</summary>
    private static (List<FinalRow> Final, int Collisions) Finalise(Input input, List<Candidate> accepted)
    {
        var ids = new LinkIds.Allocator(input.Ordinal, input.Pair);
        var final = new List<FinalRow>(accepted.Count * 5 / 4);
        foreach (var candidate in accepted)
        {
            var top = candidate.Top.Row;
            var id = ids.Next(top.From, top.To);
            // The words' roles are the link's, whichever claim carries them: a source states the words and a verdict their roles.
            var roles = top.Roles ?? candidate.Rows.Select(r => r.Row.Roles).FirstOrDefault(r => r is not null);
            var seen = new HashSet<(Database.Entities.Enums.LinkMethod, string)>();
            foreach (var entry in candidate.Rows)
            {
                var row = entry.Row;
                if (!seen.Add((MappingMethods.DatabaseMethod(row.Method), row.Source)))
                {
                    continue;
                }

                final.Add(new FinalRow(id, top.From, top.To, top.Relation, roles, ReferenceEquals(entry, candidate.Top), row.Method, row.Confidence, row.Source));
            }
        }

        return (final, ids.Collisions);
    }

    private static void Report(Input input, List<Entry> entries, List<FinalRow> final, HashSet<string> drawnStale,
        Dictionary<(string File, string Method, string Source), int> lost, List<ReportRow> report)
    {
        foreach (var group in entries.Where(e => e.Index >= 0).GroupBy(e => e.File).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            report.Add(new ReportRow("rows", group.Key, string.Empty, group.Count(), "rows in the method file"));
            report.Add(new ReportRow("standing", group.Key, string.Empty, group.Count(e => e.Status is null), "rows that are claims of the final"));
        }

        foreach (var group in entries.Where(e => e.Status is not null && e.Index >= 0)
                     .GroupBy(e => (e.Status!, e.Row.Method))
                     .OrderBy(g => g.Key.Item1, StringComparer.Ordinal).ThenBy(g => g.Key.Method, StringComparer.Ordinal))
        {
            var (status, method) = group.Key;
            var (kind, by) = status.StartsWith("withdrawn-by ", StringComparison.Ordinal)
                ? ("withdrawn", status["withdrawn-by ".Length..])
                : status.StartsWith("superseded-by ", StringComparison.Ordinal)
                    ? ("superseded", status["superseded-by ".Length..])
                    : status.StartsWith("narrowed-by ", StringComparison.Ordinal)
                        ? ("narrowed", status["narrowed-by ".Length..])
                        : (status.Split(' ')[0], string.Empty);
            report.Add(new ReportRow(kind, method, by, group.Count(), status));
        }

        foreach (var method in drawnStale.Order(StringComparer.Ordinal))
        {
            report.Add(new ReportRow("needs", method, MappingMethods.Regenerates(method), 0,
                $"verses whose text moved lost their {method} rows; {input.Pair} needs {MappingMethods.Regenerates(method)} again"));
        }

        foreach (var ((file, method, source), rows) in lost.OrderBy(l => l.Key.Method, StringComparer.Ordinal).ThenBy(l => l.Key.Source, StringComparer.Ordinal))
        {
            // In a file a producer made again, the only stale rows are those of the sources it carried over and does not make.
            var producer = input.Remade?.ContainsKey(file) == true ? null : input.Producers?.GetValueOrDefault(file);
            report.Add(producer is not null
                ? new ReportRow("needs", method, producer, rows,
                    $"rows of {source} on verses whose text moved since {producer} wrote the file; {input.Pair} needs it run again")
                : new ReportRow(NoProducer, method, source, rows,
                    $"rows of verses whose text moved, which no producer makes again: {input.Pair} has no {method} rows of this source there"));
        }

        // A crossing is the method's to draw again that drew it: a composed link's is compose, never align.
        foreach (var group in entries.Where(e => e.Index >= 0 && e.Status == MappingStatus.WithdrawnBy(CrossingRule.Name))
                     .GroupBy(e => MappingMethods.Regenerates(e.Row.Method)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            report.Add(new ReportRow("needs", CrossingRule.Name, group.Key, group.Count(),
                $"machine links joining verses no verse link joins were withdrawn; {input.Pair} needs {group.Key} again"));
        }

        report.Add(new ReportRow("links", string.Empty, string.Empty, final.Count(r => r.Settled), "links of the final"));
        report.Add(new ReportRow("claims", string.Empty, string.Empty, final.Count, "claims of the final"));
        foreach (var group in final.Where(r => r.Settled).GroupBy(r => r.Method).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            report.Add(new ReportRow("settled", group.Key, string.Empty, group.Count(), "links whose own claim is this method's"));
        }

        if (input.Manifests.GetValueOrDefault(input.FromText) is { } manifest)
        {
            var linked = final.SelectMany(r => MappingText.Split(r.From)).Select(k => k[..k.LastIndexOf('.')]).ToHashSet(StringComparer.Ordinal);
            var unlinked = manifest.Keys.Count(v => !linked.Contains(v.ToString()));
            report.Add(new ReportRow("unlinked-verses", string.Empty, string.Empty, unlinked, $"verses of {input.FromText} no link of the final names a word of"));
        }
    }

    private static int CompareBySort(Candidate a, Candidate b)
    {
        var order = a.Sort.Side.CompareTo(b.Sort.Side);
        if (order == 0) order = a.Sort.First.CompareTo(b.Sort.First);
        if (order == 0) order = string.CompareOrdinal(a.Top.Row.From, b.Top.Row.From);
        if (order == 0) order = string.CompareOrdinal(a.Top.Row.To, b.Top.Row.To);
        return order;
    }

    /// <summary>Rank, then <see cref="MappingMethods.SettlesBefore"/> between equals: the order a link's claims stand in.</summary>
    private static readonly Comparer<Entry> TopFirst = Comparer<Entry>.Create((a, b) =>
    {
        var order = b.Rank.CompareTo(a.Rank);
        if (order == 0) order = MappingMethods.SettlesBefore(a.Row, b.Row);
        if (order == 0) order = string.CompareOrdinal(a.File, b.File);
        if (order == 0) order = a.Index.CompareTo(b.Index);
        return order;
    });
}
