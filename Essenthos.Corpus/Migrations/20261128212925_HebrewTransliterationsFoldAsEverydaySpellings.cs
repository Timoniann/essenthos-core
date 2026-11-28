using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Essenthos.Core.Migrations
{
    /// <summary>
    /// A trigram index for the lexicon search's loose comparison of Hebrew transliterations: the
    /// transliteration folded as everyday spellings fold (<c>DiacriticFolding.Transliteration</c>),
    /// so that <em>shalom</em> finds shâlôwm. It is an expression index, which the planner uses only
    /// while the search folds with the same text; a test holds the folding to <see cref="Fold"/>, so
    /// a new folding comes with a migration that builds the index again.
    /// </summary>
    public partial class HebrewTransliterationsFoldAsEverydaySpellings : Migration
    {
        /// <summary>The folding the index was built with, over the column <c>{0}</c>.</summary>
        public const string Fold =
            "regexp_replace(translate(regexp_replace(replace(replace(regexp_replace(regexp_replace(translate(" +
            "regexp_replace(regexp_replace(regexp_replace(replace(lower(normalize({0}, NFD)), 'ç', 's'), " +
            "'([ou])̂w', '\\1', 'g'), '([ie])̂y', '\\1', 'g'), '[̀-ͯ]', '', 'g'), " +
            "'ᵉə', 'ee'), '[ʹʺʻʼʽˢ‘’'' -]', '', 'g'), " +
            "'[ck]h', 'h', 'g'), 'ph', 'p'), 'th', 't'), 't[sz]', 's', 'g'), 'jyfqvw', 'iipkbb'), " +
            "'(.)\\1+', '\\1', 'g')";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "CREATE INDEX ix_strong_entry_transliteration_loose ON strong_entry " +
                $"USING gin (({string.Format(Fold, "transliteration")}) gin_trgm_ops);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX ix_strong_entry_transliteration_loose;");
        }
    }
}
