using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Descriptions;

/// <summary>
/// The line under a record's name in a reader's language. A line this corpus wrote is rendered as its
/// own line (<c>entity_distinguisher</c>); a dataset's line is rendered as a text the dataset gave
/// (<c>text_translation</c>, keyed by the English it renders), and stays the dataset's line.
/// </summary>
internal static class EntityDistinguishers
{
    /// <summary>
    /// The rendered lines of a set of entities, keyed by entity id, holding only those that have one
    /// and whose English is still the line it renders: the corpus's own rendering first, else the
    /// rendering of the dataset's line.
    /// </summary>
    public static async Task<Dictionary<int, string>> Of(
        AppDbContext db,
        IReadOnlyCollection<int> entities,
        string? language,
        CancellationToken cancellationToken)
    {
        var local = EntityNames.Local(language);
        if (local is null || entities.Count == 0)
        {
            return [];
        }

        var lines = await Own(db, entities, local, cancellationToken);
        if (lines.Count == entities.Count)
        {
            return lines;
        }

        var said = await db.Entities
            .Where(e => entities.Contains(e.Id) && e.Distinguisher != null)
            .Select(e => new { e.Id, Line = e.Distinguisher! })
            .ToListAsync(cancellationToken);
        var rendered = await Rendered(db, said.Where(e => !lines.ContainsKey(e.Id)).Select(e => e.Line), local, cancellationToken);
        foreach (var entity in said)
        {
            if (!lines.ContainsKey(entity.Id) && rendered.TryGetValue(entity.Line, out var text))
            {
                lines[entity.Id] = text;
            }
        }

        return lines;
    }

    /// <summary>The corpus's own rendered lines only, keyed by entity id. One indexed read.</summary>
    public static async Task<Dictionary<int, string>> Own(
        AppDbContext db,
        IReadOnlyCollection<int> entities,
        string? language,
        CancellationToken cancellationToken)
    {
        var local = EntityNames.Local(language);
        if (local is null || entities.Count == 0)
        {
            return [];
        }

        return await db.EntityDistinguishers
            .Where(d => entities.Contains(d.EntityId) && d.Language == local && d.English == d.Entity!.Distinguisher)
            .ToDictionaryAsync(d => d.EntityId, d => d.Text, cancellationToken);
    }

    /// <summary>
    /// Whether an entity's English line is this corpus's own: a line it wrote is rendered into the
    /// reader's languages, and a rendering of the line as it stands now says so. A dataset's line is
    /// rendered as the dataset's text and is never own.
    /// </summary>
    public static Task<bool> IsOwn(AppDbContext db, int entity, CancellationToken cancellationToken) =>
        db.EntityDistinguishers.AnyAsync(
            d => d.EntityId == entity && d.English == d.Entity!.Distinguisher, cancellationToken);

    /// <summary>The same as <see cref="Of"/>, keyed by slug, for rows that name their records by address.</summary>
    public static async Task<Dictionary<string, string>> OfSlugs(
        AppDbContext db,
        IReadOnlyCollection<string> slugs,
        string? language,
        CancellationToken cancellationToken)
    {
        var local = EntityNames.Local(language);
        if (local is null || slugs.Count == 0)
        {
            return [];
        }

        var lines = await db.EntityDistinguishers
            .Where(d => slugs.Contains(d.Entity!.Slug) && d.Language == local && d.English == d.Entity!.Distinguisher)
            .Select(d => new { d.Entity!.Slug, d.Text })
            .ToDictionaryAsync(d => d.Slug, d => d.Text, StringComparer.Ordinal, cancellationToken);
        if (lines.Count == slugs.Count)
        {
            return lines;
        }

        var said = await db.Entities
            .Where(e => slugs.Contains(e.Slug) && e.Distinguisher != null)
            .Select(e => new { e.Slug, Line = e.Distinguisher! })
            .ToListAsync(cancellationToken);
        var rendered = await Rendered(db, said.Where(e => !lines.ContainsKey(e.Slug)).Select(e => e.Line), local, cancellationToken);
        foreach (var entity in said)
        {
            if (!lines.ContainsKey(entity.Slug) && rendered.TryGetValue(entity.Line, out var text))
            {
                lines[entity.Slug] = text;
            }
        }

        return lines;
    }

    /// <summary>Each English line that has a rendering as a dataset's text in the language, beside it. One indexed read.</summary>
    private static async Task<Dictionary<string, string>> Rendered(
        AppDbContext db,
        IEnumerable<string> english,
        string local,
        CancellationToken cancellationToken)
    {
        var bySha = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in english)
        {
            bySha.TryAdd(EnglishNotes.Digest(line), line);
        }

        if (bySha.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var shas = bySha.Keys.ToList();
        return await db.TextTranslations
            .Where(t => t.Language == local && shas.Contains(t.EnglishSha256))
            .ToDictionaryAsync(t => bySha[t.EnglishSha256], t => t.Text, StringComparer.Ordinal, cancellationToken);
    }
}
