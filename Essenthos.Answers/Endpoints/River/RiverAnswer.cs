using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Endpoints.River;

/// <summary>
/// <c>/v1/timeline/river</c>: <see cref="RiverFile"/> in one language, its anchors resolved against the corpus's events and
/// periods in every reckoning, its signed years counted from each reckoning's creation, and the timeline's scripture events
/// typed and weighed by the file's rules.
/// </summary>
internal static class RiverAnswer
{
    private const string English = "eng";

    private const string Mainstream = "mainstream";

    public static async Task<RiverResponse> Make(AppDbContext db, string? language, CancellationToken cancellationToken)
    {
        var file = RiverFile.Read();
        var zero = await db.Chronologies.ToDictionaryAsync(c => c.Slug, c => c.LastYearBeforeTheCommonEra, cancellationToken);
        zero[file.Eusebius.Slug] = file.Eusebius.Last;
        var events = await db.Events
            .Where(e => e.Realm == Realms.Scripture)
            .Select(e => new Row(
                e.Id, e.Slug, e.Kind, e.Source, e.Description, e.Notes, e.EntityId != null, e.CanonicalBook, e.CanonicalChapter, e.CanonicalVerse))
            .ToListAsync(cancellationToken);
        var years = await ChronologySpans.EventYears(db, db.EventDates, cancellationToken);
        var periods = await EncyclopediaEndpoints.Periods(db, years, cancellationToken);
        var context = new Context(
            file,
            EntityNames.Local(language) ?? English,
            zero,
            events.ToDictionary(e => e.Slug, e => years.GetValueOrDefault(e.Id) ?? [], StringComparer.Ordinal),
            periods.ToDictionary(p => p.Slug, p => p.Years, StringComparer.Ordinal),
            await Leaders(db, file, language, cancellationToken));
        return context.Answer(events, years);
    }

    /// <summary>The judges' names in the reader's language, the record's own where the corpus has no form in it.</summary>
    private static async Task<Dictionary<string, string>> Leaders(
        AppDbContext db, RiverFile file, string? language, CancellationToken cancellationToken)
    {
        var slugs = file.Judges.Select(j => j.Entity).ToList();
        var people = await db.Entities
            .Where(e => slugs.Contains(e.Slug))
            .Select(e => new { e.Id, e.Slug, e.Name })
            .ToListAsync(cancellationToken);
        var local = await EntityNames.Of(db, [.. people.Select(p => p.Id)], language, cancellationToken);
        return people.ToDictionary(p => p.Slug, p => local.GetValueOrDefault(p.Id) ?? p.Name, StringComparer.Ordinal);
    }

    private sealed record Row(
        int Id, string Slug, string? Kind, string Source, string? Description, string? Notes, bool HasPerson, int? Book, int? Chapter, int? Verse);

    private sealed class Context(
        RiverFile file,
        string language,
        Dictionary<string, int> zero,
        Dictionary<string, Dictionary<string, int>> eventYears,
        Dictionary<string, IDictionary<string, int[]>> periodYears,
        Dictionary<string, string> leaders)
    {
        private readonly string _eusebius = file.Eusebius.Slug;

        private IEnumerable<string> Reckonings => zero.Keys;

        public RiverResponse Answer(List<Row> events, Dictionary<int, Dictionary<string, int>> years)
        {
            var landmarks = file.Landmarks.Select(m => Landmark(m, events)).ToList();
            return new RiverResponse(
                new RiverReckoningResponse(
                    _eusebius, Say(file.Eusebius.Name), Say(file.Eusebius.Note), Say(file.Eusebius.Basis), file.Eusebius.Last),
                Say(file.Scholars),
                [.. file.Types.Select(t => new RiverTypeResponse(t.Id, Say(t.Name), t.Base))],
                Eras(),
                Events(events, years, file.Landmarks.Select(m => m.Event).OfType<string>().ToHashSet(StringComparer.Ordinal)),
                landmarks,
                [.. file.Nt.Select(Nt)],
                [.. file.Periods.Select(p => Span(p, "count")), .. file.NtSpans.Select(NtSpan)],
                [.. file.Dominions.Select(d => Span(d, null))],
                [.. file.Lives.Select(Life), .. file.NtFigures.Select(NtFigure)],
                [.. file.Judges.Select(Judge)],
                file.FigureLandmarks);
        }

        private string Say(Dictionary<string, string> names) =>
            names.TryGetValue(language, out var said) ? said : names[English];

        private string? SayOrNull(Dictionary<string, string>? names) => names is null ? null : Say(names);

        private int Count(int signed, string reckoning) => zero[reckoning] + (signed < 0 ? signed + 1 : signed);

        /// <summary>A value's year in a reckoning: the live year of the site's event it was read from, else its own.</summary>
        private int Year(FileValue value, string reckoning) =>
            value.S?.E is { } slug && eventYears.TryGetValue(slug, out var live) && live.TryGetValue(reckoning, out var year)
                ? year
                : Count(value.Y, reckoning);

        private RiverSourceResponse? Source(FileSource? source) =>
            source is null ? null : new RiverSourceResponse(source.R, Work(source.W), source.E);

        /// <summary>
        /// A note in the reader's language: the whole note where the file says it, else the work it opens with and the
        /// rest as written (a paragraph or page), else the sentence it opens with.
        /// </summary>
        private string? Work(string? note)
        {
            if (note is null)
            {
                return null;
            }

            if (file.Notes.FirstOrDefault(n => n.En == note) is { } whole)
            {
                return Say(whole.Name);
            }

            if (file.Works.Where(w => note.StartsWith(w.En, StringComparison.Ordinal)).MaxBy(w => w.En.Length) is { } work)
            {
                return Say(work.Name) + note[work.En.Length..];
            }

            return file.Sentences.FirstOrDefault(s => note.StartsWith(s.En, StringComparison.Ordinal)) is { } sentence
                ? Say(sentence.Name)
                : note;
        }

        // ---- eras ----

        private List<RiverEraResponse> Eras()
        {
            var eras = file.Eras.Select(Era).ToList();

            // An era whose first year in a reckoning falls after the next era's start is not dated as an era there; the next
            // begins where it would have begun.
            foreach (var reckoning in Reckonings)
            {
                for (var i = 1; i < eras.Count; i++)
                {
                    var (before, after) = (eras[i - 1], eras[i]);
                    if (before.Years.TryGetValue(reckoning, out var a) && after.Years.TryGetValue(reckoning, out var b) && b[0] < a[0])
                    {
                        b[0] = a[0];
                        before.Years.Remove(reckoning);
                        before.Undated[reckoning] = "after-next";
                    }
                }
            }

            return eras;
        }

        private RiverEraResponse Era(FileEra era)
        {
            var years = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var late = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var how = new Dictionary<string, RiverAnchorResponse[]>(StringComparer.Ordinal);
            foreach (var reckoning in Reckonings)
            {
                var start = Boundary(era.Start, reckoning);
                var end = Boundary(era.End, reckoning);
                if (start is not { } s || end is not { } e)
                {
                    continue;
                }

                years[reckoning] = [s.Late, e.Early];
                if (s.Early != s.Late || e.Early != e.Late)
                {
                    late[reckoning] = [s.Early, e.Late];
                }

                how[reckoning] = [s.How, e.How];
            }

            return new RiverEraResponse(
                era.Id,
                Say(era.Name),
                [.. (era.Alt ?? []).Select(Say)],
                SayOrNull(era.Note),
                [Say(era.Start.Why), Say(era.End.Why)],
                era.Fixed,
                years,
                late,
                how,
                new Dictionary<string, string>(StringComparer.Ordinal))
            {
                Variant = era.Variant is { } v ? new RiverVariantResponse(v.Years, Say(v.Why)) : null,
                Inner = era.Inner?.Select(i => new RiverInnerResponse(Say(i.Name), i.From, i.To, i.ToLate, Say(i.Why))).ToList(),
                Marks = era.Marks?.Select(m => new RiverEraMarkResponse(Say(m.Name), Placed(m.At))).ToList(),
                Split = era.Split is { } split ? new RiverSplitResponse(split.At, Say(split.First), Say(split.Second)) : null,
                Books = era.Books,
            };
        }

        private Dictionary<string, int> Placed(FileAnchor anchor)
        {
            var placed = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var reckoning in Reckonings)
            {
                if (Anchor(anchor, reckoning) is { } year)
                {
                    placed[reckoning] = year;
                }
            }

            return placed;
        }

        private (int Early, int Late, RiverAnchorResponse How)? Boundary(FileBoundary boundary, string reckoning)
        {
            if (boundary.Range is [var first, var second])
            {
                return Anchor(first, reckoning) is { } early && Anchor(second, reckoning) is { } late
                    ? (early, late, new RiverAnchorResponse("range", null, null, null, null, false))
                    : null;
            }

            if (reckoning == _eusebius)
            {
                return boundary.Eusebius is { } year
                    ? (Count(year, reckoning), Count(year, reckoning), new RiverAnchorResponse(_eusebius, null, null, null, null, false))
                    : null;
            }

            var tries = boundary.Try ?? [];
            for (var i = 0; i < tries.Count; i++)
            {
                if (Anchor(tries[i], reckoning) is { } year)
                {
                    return (year, year, Described(tries[i], i > 0));
                }
            }

            return null;
        }

        private int? Anchor(FileAnchor anchor, string reckoning)
        {
            if (anchor.Year is { } year)
            {
                return Count(year, reckoning);
            }

            if (anchor.Of is { } of)
            {
                return Anchor(of, reckoning) + anchor.Plus;
            }

            if (anchor.Event is { } slug)
            {
                return eventYears.TryGetValue(slug, out var dated) && dated.TryGetValue(reckoning, out var at) ? at : null;
            }

            return anchor.Period is { } period && periodYears.TryGetValue(period, out var spans) && spans.TryGetValue(reckoning, out var span)
                ? span[anchor.Edge == "end" ? 1 : 0]
                : null;
        }

        private RiverAnchorResponse Described(FileAnchor anchor, bool fallback) =>
            anchor switch
            {
                { Of: { } of } => Described(of, fallback) with { Kind = "plus", Plus = anchor.Plus, Why = SayOrNull(anchor.Why) },
                { Year: not null } => new RiverAnchorResponse("year", null, null, null, null, fallback),
                { Event: { } slug } => new RiverAnchorResponse("event", slug, null, null, null, fallback),
                _ => new RiverAnchorResponse("period", anchor.Period, anchor.Edge, null, null, fallback),
            };

        // ---- events ----

        private string TypeOf(string slug, string? kind) =>
            file.BySlug.GetValueOrDefault(slug) ?? (kind is null ? null : file.ByKind.GetValueOrDefault(kind)) ?? "wonder";

        private List<RiverEventResponse> Events(List<Row> events, Dictionary<int, Dictionary<string, int>> years, HashSet<string> landmarks)
        {
            var bases = file.Types.ToDictionary(t => t.Id, t => (double)t.Base, StringComparer.Ordinal);
            var drop = file.DropEvents.ToHashSet(StringComparer.Ordinal);
            var markers = file.LifeMarkers.ToHashSet(StringComparer.Ordinal);
            var kept = file.KeepBoundaries.ToHashSet(StringComparer.Ordinal);
            var chosen = file.EventLandmarks.ToHashSet(StringComparer.Ordinal);
            var answered = new List<RiverEventResponse>();
            foreach (var e in events)
            {
                if (!years.TryGetValue(e.Id, out var dated) || dated.Count == 0 || drop.Contains(e.Slug) || landmarks.Contains(e.Slug)
                    || (e.Kind is not null && markers.Contains(e.Kind) && !kept.Contains(e.Slug)))
                {
                    continue;
                }

                var type = TypeOf(e.Slug, e.Kind);
                var quoted = QuotedVerses.Read(e.Slug, e.Source, e.Description).Passages.Count;
                var mark = EventMarks.Of(e.Notes);
                var parts = new Dictionary<string, double>(StringComparer.Ordinal)
                {
                    ["type"] = bases.GetValueOrDefault(type),
                    ["verses"] = Math.Min(3, quoted) * 0.5,
                    ["person"] = e.HasPerson ? 0.5 : 0,
                    ["reckonings"] = dated.Count >= 4 ? 0.5 : 0,
                    ["hypothesis"] = mark == EventMarks.Hypothesis ? -1.5 : 0,
                    ["outside"] = mark == EventMarks.OutsideScripture ? -1 : 0,
                };
                var landmark = chosen.Contains(e.Slug);
                answered.Add(new RiverEventResponse(
                    e.Slug,
                    type,
                    landmark ? 10 : Math.Round(parts.Values.Sum(), 1),
                    landmark
                        ? new Dictionary<string, double> { ["landmark"] = 10 }
                        : parts.Where(p => p.Value != 0).ToDictionary(p => p.Key, p => p.Value),
                    e is { Book: { } book, Chapter: { } chapter } ? [book, chapter, e.Verse ?? 0] : null,
                    quoted,
                    file.EventLabels.TryGetValue(e.Slug, out var label) ? Say(label) : null));
            }

            return answered;
        }

        // ---- landmarks and the New Testament ----

        private RiverPointResponse Landmark(FileMark mark, List<Row> events)
        {
            var row = mark.Event is null ? null : events.FirstOrDefault(e => e.Slug == mark.Event);
            var (years, sources) = (new Dictionary<string, int>(StringComparer.Ordinal), new Dictionary<string, RiverSourceResponse>(StringComparer.Ordinal));
            foreach (var reckoning in Reckonings)
            {
                if (mark.Years.TryGetValue(reckoning, out var value))
                {
                    years[reckoning] = Year(value, reckoning);
                    if (Source(value.S) is { } source)
                    {
                        sources[reckoning] = source;
                    }
                }
            }

            return new RiverPointResponse(
                row?.Slug ?? "lm-" + mark.Id,
                Say(mark.Name),
                Say(mark.Short),
                row is null ? mark.Type : TypeOf(row.Slug, row.Kind),
                mark.Weight,
                years,
                sources,
                mark.Text ?? [])
            {
                Event = row?.Slug,
                Historical = mark.Hist,
            };
        }

        /// <summary>Whose year a reckoning shows for the New Testament: Ussher's own, Eusebius's own, else modern scholarship's.</summary>
        private string Column(string reckoning) => reckoning == "ussher" ? "ussher" : reckoning == _eusebius ? _eusebius : Mainstream;

        private (T Value, string By)? Pick<T>(IReadOnlyDictionary<string, T>? columns, string reckoning)
            where T : class
        {
            if (columns is null)
            {
                return null;
            }

            var column = Column(reckoning);
            if (columns.TryGetValue(column, out var value))
            {
                return (value, column);
            }

            return column == "ussher" && columns.TryGetValue(Mainstream, out var mainstream) ? (mainstream, Mainstream) : null;
        }

        private RiverPointResponse Nt(FileNt nt)
        {
            var (years, sources, by) = (new Dictionary<string, int>(StringComparer.Ordinal),
                new Dictionary<string, RiverSourceResponse>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));
            foreach (var reckoning in Reckonings)
            {
                if (Pick(nt.Years, reckoning) is { } picked)
                {
                    years[reckoning] = Year(picked.Value, reckoning);
                    by[reckoning] = picked.By;
                    if (Source(picked.Value.S) is { } source)
                    {
                        sources[reckoning] = source;
                    }
                }
            }

            return new RiverPointResponse("nt-" + nt.Id, Say(nt.Name), null, nt.Type, nt.Weight, years, sources, nt.Text ?? [])
            {
                Event = nt.Event,
                By = by,
                Range = nt.Years.GetValueOrDefault(Mainstream)?.Range,
                Columns = nt.Years.ToDictionary(c => c.Key, c => new RiverColumnResponse(c.Value.Y, Source(c.Value.S), c.Value.Range)),
                Tells = nt.Tells,
            };
        }

        // ---- periods, dominions, judges ----

        private RiverSpanResponse Span(FileSpan span, string? kind)
        {
            var (years, sources) = Spans(span.Years);
            if (span.Hist is { } hist)
            {
                foreach (var reckoning in Reckonings.Where(r => !years.ContainsKey(r)))
                {
                    // A dominion that runs on past the river is drawn to its edge.
                    years[reckoning] = [Count(hist.From.Y, reckoning), Count(hist.To?.Y ?? 100, reckoning)];
                    sources[reckoning] = [Source(hist.From.S), Source(hist.To?.S)];
                }
            }

            return new RiverSpanResponse(span.Id, Say(span.Name), SayOrNull(span.Short), span.Kind ?? kind, years, sources, span.Text ?? [])
            {
                Power = span.Power,
                Variant = span.Variant,
                Historical = span.Hist is { } h ? [h.From.Y, h.To?.Y] : null,
            };
        }

        private (Dictionary<string, int[]> Years, Dictionary<string, RiverSourceResponse?[]> Sources) Spans(
            IReadOnlyDictionary<string, FileSpanValue>? spans)
        {
            var years = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var sources = new Dictionary<string, RiverSourceResponse?[]>(StringComparer.Ordinal);
            foreach (var reckoning in Reckonings)
            {
                if (spans?.GetValueOrDefault(reckoning) is { } span)
                {
                    var to = span.To ?? span.From;
                    years[reckoning] = [Year(span.From, reckoning), Year(to, reckoning)];
                    sources[reckoning] = [Source(span.From.S), Source(to.S)];
                }
            }

            return (years, sources);
        }

        private RiverSpanResponse NtSpan(FileSpan span)
        {
            var (years, sources, by) = (new Dictionary<string, int[]>(StringComparer.Ordinal),
                new Dictionary<string, RiverSourceResponse?[]>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));
            foreach (var reckoning in Reckonings)
            {
                if (Pick(span.Columns, reckoning) is { } picked && picked.Value.To is { } to)
                {
                    years[reckoning] = [Year(picked.Value.From, reckoning), Year(to, reckoning)];
                    sources[reckoning] = [Source(picked.Value.From.S), Source(to.S)];
                    by[reckoning] = picked.By;
                }
            }

            return new RiverSpanResponse(span.Id, Say(span.Name), SayOrNull(span.Short), span.Kind, years, sources, span.Text ?? [])
            {
                Nt = true,
                By = by,
                Tells = span.Tells,
            };
        }

        private RiverSpanResponse Judge(FileJudge judge)
        {
            var (years, sources) = Spans(judge.Years);
            return new RiverSpanResponse(
                judge.Period,
                SayOrNull(judge.Name) ?? leaders.GetValueOrDefault(judge.Entity) ?? judge.Entity,
                null,
                judge.Kind ?? "judgeship",
                years,
                sources,
                judge.Text ?? [])
            {
                Entity = judge.Entity,
            };
        }

        // ---- lives ----

        private RiverLifeResponse Life(FileLife life)
        {
            var whole = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var part = new Dictionary<string, int?[]>(StringComparer.Ordinal);
            var sources = new Dictionary<string, RiverSourceResponse?[]>(StringComparer.Ordinal);
            var uncertain = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var reckoning in Reckonings)
            {
                var birth = life.Birth.GetValueOrDefault(reckoning);
                var death = life.Death.GetValueOrDefault(reckoning);
                if (birth is null && death is null)
                {
                    continue;
                }

                if (birth is not null && death is not null)
                {
                    whole[reckoning] = [Year(birth, reckoning), Year(death, reckoning)];
                }
                else
                {
                    part[reckoning] = [birth is null ? null : Year(birth, reckoning), death is null ? null : Year(death, reckoning)];
                }

                sources[reckoning] = [Source(birth?.S), Source(death?.S)];
                if (birth?.U == 1)
                {
                    uncertain[reckoning] = true;
                }
            }

            return new RiverLifeResponse(life.Entity, null, whole, part, sources, uncertain, [])
            {
                Age = life.Age is { } age ? new RiverAgeResponse(age.Value, Source(age.S)) : null,
                Phases = life.Phases?.Where(p => zero.ContainsKey(p.Key)).ToDictionary(
                    p => p.Key,
                    p => (IList<RiverPhaseResponse>)[.. p.Value.Select(s => new RiverPhaseResponse(
                        Say(s.Name), Count(s.From, p.Key), Count(s.To, p.Key), Source(s.S)))]),
            };
        }

        private RiverLifeResponse NtFigure(FileNtFigure figure)
        {
            var whole = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var sources = new Dictionary<string, RiverSourceResponse?[]>(StringComparer.Ordinal);
            var by = new Dictionary<string, string>(StringComparer.Ordinal);
            if (figure.Life is { } life)
            {
                foreach (var reckoning in Reckonings)
                {
                    if (Pick(life.From, reckoning) is { } from && Pick(life.To, reckoning) is { } to)
                    {
                        whole[reckoning] = [Year(from.Value, reckoning), Year(to.Value, reckoning)];
                        sources[reckoning] = [Source(from.Value.S), Source(to.Value.S)];
                        by[reckoning] = from.By;
                    }
                }
            }

            var acts = new List<RiverActResponse>();
            foreach (var act in figure.Acts)
            {
                var years = new Dictionary<string, int[]>(StringComparer.Ordinal);
                var said = new Dictionary<string, RiverSourceResponse?[]>(StringComparer.Ordinal);
                foreach (var reckoning in Reckonings)
                {
                    if (Pick(act.From, reckoning) is { } from && Pick(act.To, reckoning) is { } to)
                    {
                        years[reckoning] = [Year(from.Value, reckoning), Year(to.Value, reckoning)];
                        said[reckoning] = [Source(from.Value.S), Source(to.Value.S)];
                        by.TryAdd(reckoning, from.By);
                    }
                }

                if (years.Count > 0)
                {
                    acts.Add(new RiverActResponse(act.Kind, years, said));
                }
            }

            return new RiverLifeResponse(
                figure.Entity, Say(figure.Name), whole, new Dictionary<string, int?[]>(), sources, new Dictionary<string, bool>(), acts)
            {
                By = by,
            };
        }
    }
}

/// <summary>
/// The river's answer per language, made once per process: the corpus does not change under a running API.
/// </summary>
internal sealed class RiverLists(IServiceScopeFactory scopes)
{
    private readonly PerRelease<string, RiverResponse> _answers = new(async (language, token) =>
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await RiverAnswer.Make(db, language.Length == 0 ? null : language, token);
    }, StringComparer.Ordinal);

    public Task<RiverResponse> Get(string? language, CancellationToken cancellationToken) =>
        _answers.Get(language ?? "", cancellationToken);
}
