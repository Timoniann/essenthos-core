using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Essenthos.Core.Database.Entities;

/// <summary>What a stated year is counted from, as a <see cref="VerseDate"/> reads it.</summary>
public static class VerseDateCounts
{
    /// <summary>The ruler's year, his first year being the year he began: <em>the ninth year of Zedekiah</em>.</summary>
    public const string Reign = "reign";

    /// <summary>
    /// A foreign king's year counted from his first full year, the year he took the throne being his accession year
    /// and not his first: Nebuchadnezzar, Darius, Artaxerxes.
    /// </summary>
    public const string Accession = "accession";

    /// <summary>The year of Jehoiachin's captivity, by which Ezekiel dates, the year he was carried away being the first.</summary>
    public const string Captivity = "captivity";

    /// <summary>The year the ruler died: <em>in the year that king Uzziah died</em>. No year is given.</summary>
    public const string Death = "death";

    /// <summary>In the ruler's days, without a year: <em>in the days of Josiah</em>. The whole reign.</summary>
    public const string Days = "days";

    /// <summary>The year of an event being the first: <em>the four hundred and eightieth year after the Exodus</em>.</summary>
    public const string Event = "event";

    /// <summary>So many years after an event: <em>the fourteenth year after that the city was smitten</em>.</summary>
    public const string After = "after";

    public static readonly IReadOnlyList<string> All = [Reign, Accession, Captivity, Death, Days, Event, After];
}

/// <summary>What the stated year is to the passage.</summary>
public static class VerseDateStands
{
    /// <summary>The passage stands in that year.</summary>
    public const string Date = "date";

    /// <summary>The year opens a span the verse names: <em>from the thirteenth year of Josiah</em>.</summary>
    public const string From = "from";

    /// <summary>The year closes a span the verse names: <em>unto the end of the eleventh year of Zedekiah</em>.</summary>
    public const string Until = "until";

    public static readonly IReadOnlyList<string> All = [Date, From, Until];
}

/// <summary>
/// A verse that dates itself: <em>in the fourteenth year of king Hezekiah</em> (2KI 18:13), <em>in the fifth year of king
/// Jehoiachin's captivity</em> (EZK 1:2), <em>in the days of Josiah</em> (JER 3:6).
///
/// <para>
/// **The verse's statement, not a year.** A row holds whose year the verse names and which, and what it is counted from;
/// the year it comes to is worked out in each reckoning from that ruler's reign or that event as the reckoning dates
/// them, so the same verse stands where each reckoning puts it and moves when a reckoning does. A ruler or an event no
/// reckoning dates leaves the verse undated, never guessed.
/// </para>
/// </summary>
[Index(nameof(CanonicalBook), nameof(CanonicalChapter))]
public class VerseDate
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int CanonicalBook { get; set; }

    public int CanonicalChapter { get; set; }

    public int CanonicalVerse { get; set; }

    /// <summary>The last verse, where it takes more than one to say it.</summary>
    public int? EndVerse { get; set; }

    /// <summary>Whose year it is; none where the year is counted from an event alone.</summary>
    public int? RulerEntityId { get; set; }

    public Entity? Ruler { get; set; }

    /// <summary>The year the verse gives; none for <see cref="VerseDateCounts.Death"/> and <see cref="VerseDateCounts.Days"/>.</summary>
    public int? Year { get; set; }

    /// <summary>One of <see cref="VerseDateCounts"/>.</summary>
    public required string CountedFrom { get; set; }

    /// <summary>The event the year is counted from, for <see cref="VerseDateCounts.Event"/>, <see cref="VerseDateCounts.After"/> and <see cref="VerseDateCounts.Captivity"/>.</summary>
    public int? EventId { get; set; }

    public Event? Event { get; set; }

    /// <summary>One of <see cref="VerseDateStands"/>.</summary>
    public required string Stands { get; set; }

    public required string Source { get; set; }

    public override string ToString() => $"VerseDate({CanonicalBook}.{CanonicalChapter}:{CanonicalVerse} {CountedFrom} {Year})";
}
