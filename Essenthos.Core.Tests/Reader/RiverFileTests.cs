using System.Text.Json;
using System.Text.RegularExpressions;
using Essenthos.Core.Endpoints.River;
using FluentAssertions;
using Xunit;

namespace Essenthos.Core.Tests.Reader;

/// <summary>
/// The River of eras' own data: every name in every language the site speaks, every year with where it comes from, and
/// every era boundary with something to stand on in each reckoning.
/// </summary>
public sealed class RiverFileTests
{
    private static readonly string[] Languages = ["eng", "ukr", "deu", "spa"];

    private static readonly RiverFile File = RiverFile.Read();

    [Fact]
    public void EveryNameIsSaidInEveryLanguage()
    {
        var names = new List<(string What, Dictionary<string, string> Name)>();
        names.AddRange(File.Eras.SelectMany(e => new[] { (e.Id, e.Name), (e.Id + " start", e.Start.Why), (e.Id + " end", e.End.Why) }
            .Concat((e.Alt ?? []).Select(a => (e.Id + " alt", a)))
            .Concat((e.Inner ?? []).SelectMany(i => new[] { (e.Id + " inner", i.Name), (e.Id + " inner why", i.Why) }))));
        names.AddRange(File.Landmarks.SelectMany(l => new[] { (l.Id, l.Name), (l.Id + " short", l.Short) }));
        names.AddRange(File.Periods.Concat(File.Dominions).Concat(File.NtSpans).Select(p => (p.Id, p.Name)));
        names.AddRange(File.Nt.Select(n => (n.Id, n.Name)));
        names.AddRange(File.Types.Select(t => (t.Id, t.Name)));
        names.AddRange(File.Works.Concat(File.Sentences).Concat(File.Notes).Select(w => (w.En, w.Name)));
        names.AddRange(File.Lives.SelectMany(l => (l.Phases ?? []).Values.SelectMany(p => p).Select(p => (l.Entity, p.Name))));

        names.Should().NotBeEmpty();
        names.Where(n => Languages.Any(language => string.IsNullOrWhiteSpace(n.Name.GetValueOrDefault(language))))
            .Select(n => n.What).Should().BeEmpty();
    }

    /// <summary>
    /// A source note reaches a reader in his language: said whole, or a work followed only by where in it (a paragraph,
    /// a page, a chronicle's number), or a sentence the file translates. Anything else would show English on /uk.
    /// </summary>
    [Fact]
    public void EverySourceNoteIsSaidInTheReadersLanguage()
    {
        var whereInTheWork = new Regex(@"^[\s\d.,;:()\-–/¶]*$|^ \(ABC \d+\)$");
        var notes = new HashSet<string>(StringComparer.Ordinal);
        using (var stream = typeof(RiverFile).Assembly.GetManifestResourceStream("River.json")!)
        {
            Collect(JsonDocument.Parse(stream).RootElement, notes);
        }

        bool Said(string note)
        {
            if (File.Notes.Any(n => n.En == note))
            {
                return true;
            }

            var work = File.Works.Where(w => note.StartsWith(w.En, StringComparison.Ordinal)).MaxBy(w => w.En.Length);
            return work is not null
                ? whereInTheWork.IsMatch(note[work.En.Length..])
                : File.Sentences.Any(s => note.StartsWith(s.En, StringComparison.Ordinal));
        }

        notes.Should().NotBeEmpty();
        notes.Where(note => !Said(note)).Should().BeEmpty();
    }

    [Fact]
    public void EachLeaderIsOnePersonAndSaysWhatHeHeld()
    {
        File.Judges.Select(j => j.Entity).Should().OnlyHaveUniqueItems();
        File.Judges.Select(j => j.Kind ?? "judgeship").Should().OnlyContain(kind => kind == "judgeship" || kind == "rule");
        File.Judges.Single(j => j.Period == "period-abimelechrule").Kind.Should().Be("rule");
    }

    [Fact]
    public void EveryYearSaysWhereItComesFrom()
    {
        var unsourced = new List<string>();
        void Check(string what, FileValue? value)
        {
            if (value is not null && value.S is null)
            {
                unsourced.Add(what);
            }
        }

        foreach (var mark in File.Landmarks)
        {
            foreach (var (reckoning, value) in mark.Years)
            {
                Check($"{mark.Id} {reckoning}", value);
            }
        }

        foreach (var nt in File.Nt)
        {
            foreach (var (column, value) in nt.Years)
            {
                Check($"{nt.Id} {column}", value);
            }
        }

        foreach (var span in File.Periods.Concat(File.Dominions))
        {
            foreach (var (reckoning, value) in span.Years ?? [])
            {
                Check($"{span.Id} {reckoning} from", value.From);
                Check($"{span.Id} {reckoning} to", value.To);
            }
        }

        foreach (var life in File.Lives)
        {
            foreach (var (reckoning, value) in life.Birth.Concat(life.Death))
            {
                Check($"{life.Entity} {reckoning}", value);
            }
        }

        unsourced.Should().BeEmpty();
    }

    [Fact]
    public void EveryBoundaryHasAnAnchor()
    {
        foreach (var era in File.Eras)
        {
            foreach (var boundary in new[] { era.Start, era.End })
            {
                ((boundary.Try?.Count ?? 0) + (boundary.Range?.Count ?? 0)).Should().BePositive(era.Id);
                boundary.Eusebius.Should().NotBeNull($"Eusebius dates every boundary of {era.Id}");
            }
        }

        File.Eras.Select(e => e.Id).Should().OnlyHaveUniqueItems().And.HaveCount(14);
    }

    private static void Collect(JsonElement element, HashSet<string> notes)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property is { Name: "w", Value.ValueKind: JsonValueKind.String })
                    {
                        notes.Add(property.Value.GetString()!);
                    }
                    else
                    {
                        Collect(property.Value, notes);
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, notes);
                }

                break;
        }
    }
}
