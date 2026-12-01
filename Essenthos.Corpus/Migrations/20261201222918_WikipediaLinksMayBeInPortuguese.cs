using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Essenthos.Core.Migrations
{
    /// <inheritdoc />
    public partial class WikipediaLinksMayBeInPortuguese : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_event_wikipedia_language",
                table: "event_wikipedia");

            migrationBuilder.DropCheckConstraint(
                name: "ck_entity_wikipedia_language",
                table: "entity_wikipedia");

            migrationBuilder.AddCheckConstraint(
                name: "ck_event_wikipedia_language",
                table: "event_wikipedia",
                sql: "language IN ('en', 'uk', 'de', 'es', 'pt')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_entity_wikipedia_language",
                table: "entity_wikipedia",
                sql: "language IN ('en', 'uk', 'de', 'es', 'pt')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_event_wikipedia_language",
                table: "event_wikipedia");

            migrationBuilder.DropCheckConstraint(
                name: "ck_entity_wikipedia_language",
                table: "entity_wikipedia");

            migrationBuilder.AddCheckConstraint(
                name: "ck_event_wikipedia_language",
                table: "event_wikipedia",
                sql: "language IN ('en', 'uk', 'de', 'es')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_entity_wikipedia_language",
                table: "entity_wikipedia",
                sql: "language IN ('en', 'uk', 'de', 'es')");
        }
    }
}
