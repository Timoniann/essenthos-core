using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Essenthos.Core.Migrations
{
    /// <inheritdoc />
    public partial class FormsOfTheOriginalsKnowTheirMeaningInTheReadersLanguage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "form_meaning",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    form = table.Column<string>(type: "text", nullable: false),
                    uk = table.Column<string>(type: "text", nullable: true),
                    en = table.Column<string>(type: "text", nullable: true),
                    ru = table.Column<string>(type: "text", nullable: true),
                    de = table.Column<string>(type: "text", nullable: true),
                    es = table.Column<string>(type: "text", nullable: true),
                    el = table.Column<string>(type: "text", nullable: true),
                    model = table.Column<string>(type: "text", nullable: false),
                    run = table.Column<string>(type: "text", nullable: false),
                    made = table.Column<DateOnly>(type: "date", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_meaning", x => x.id);
                    table.CheckConstraint("ck_form_meaning_says_something", "coalesce(uk, en, ru, de, es, el) IS NOT NULL");
                    table.CheckConstraint("ck_form_meaning_source_not_empty", "length(btrim(\"source\")) > 0");
                },
                comment: "What a written form of BHSA or Nestle 1904 (its spelling, MACULA's parsing and gloss) means in Ukrainian, English, Russian, German, Spanish and, for a Hebrew form, Koine Greek, as a language model rendered it once for every place the form stands. A machine rendering of the form, not of the word in its verse.");

            migrationBuilder.CreateTable(
                name: "form_occurrence",
                columns: table => new
                {
                    word_id = table.Column<long>(type: "bigint", nullable: false),
                    form_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_occurrence", x => x.word_id);
                    table.ForeignKey(
                        name: "fk_form_occurrence_word_word_id",
                        column: x => x.word_id,
                        principalTable: "word",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "Which form of form_meaning each word of BHSA and Nestle 1904 is: a word is an occurrence of its form.");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "form_meaning");

            migrationBuilder.DropTable(
                name: "form_occurrence");
        }
    }
}
