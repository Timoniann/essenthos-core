using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Essenthos.Core.Database.Entities;

/// <summary>
/// What one written form of an original (a BHSA or Nestle 1904 word as it is spelled, parsed and glossed) means in each
/// language, as a language model rendered it once for every place the form stands: the meaning, the person a verb's ending
/// carries, a pronoun suffix, the number. A machine rendering of the form and nothing more: it is not read in any verse, no
/// person checked the row, and the reader is told so wherever it is shown.
/// </summary>
public class FormMeaning
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    /// <summary>The form as the model was asked about it: <c>בָּרָא|verb qatal qal 3msg|he.created</c>.</summary>
    public required string Form { get; set; }

    public string? Uk { get; set; }

    public string? En { get; set; }

    public string? Ru { get; set; }

    public string? De { get; set; }

    public string? Es { get; set; }

    /// <summary>Koine Greek, as the Septuagint would render a Hebrew form; none for a Greek one.</summary>
    public string? El { get; set; }

    /// <summary>The model that rendered it, as its maker names it: <c>claude-haiku-5-5</c>.</summary>
    public required string Model { get; set; }

    public required string Run { get; set; }

    public required DateOnly Made { get; set; }

    public required string Source { get; set; }

    public override string ToString() => $"FormMeaning({Id} {Form})";
}

/// <summary>Which form of <see cref="FormMeaning"/> a word of an original is; a word whose form no dictionary renders has no row.</summary>
public class FormOccurrence
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public long WordId { get; set; }

    public Word? Word { get; set; }

    public int FormId { get; set; }

    public override string ToString() => $"FormOccurrence(word {WordId} form {FormId})";
}
