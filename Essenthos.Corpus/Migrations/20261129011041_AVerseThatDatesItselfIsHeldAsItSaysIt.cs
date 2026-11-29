using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Essenthos.Core.Migrations
{
    /// <inheritdoc />
    public partial class AVerseThatDatesItselfIsHeldAsItSaysIt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "verse_date",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    canonical_book = table.Column<int>(type: "integer", nullable: false),
                    canonical_chapter = table.Column<int>(type: "integer", nullable: false),
                    canonical_verse = table.Column<int>(type: "integer", nullable: false),
                    end_verse = table.Column<int>(type: "integer", nullable: true),
                    ruler_entity_id = table.Column<int>(type: "integer", nullable: true),
                    year = table.Column<int>(type: "integer", nullable: true),
                    counted_from = table.Column<string>(type: "text", nullable: false),
                    event_id = table.Column<int>(type: "integer", nullable: true),
                    stands = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_verse_date", x => x.id);
                    table.CheckConstraint("ck_verse_date_counted_from", "counted_from IN ('reign', 'accession', 'captivity', 'death', 'days', 'event', 'after')");
                    table.CheckConstraint("ck_verse_date_end_verse", "end_verse IS NULL OR end_verse > canonical_verse");
                    table.CheckConstraint("ck_verse_date_source_not_empty", "length(btrim(source)) > 0");
                    table.CheckConstraint("ck_verse_date_stands", "stands IN ('date', 'from', 'until')");
                    table.CheckConstraint("ck_verse_date_whose", "ruler_entity_id IS NOT NULL OR event_id IS NOT NULL");
                    table.CheckConstraint("ck_verse_date_year", "year IS NULL OR year >= 1");
                    table.ForeignKey(
                        name: "fk_verse_date_entity_ruler_entity_id",
                        column: x => x.ruler_entity_id,
                        principalTable: "entity",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_verse_date_event_event_id",
                        column: x => x.event_id,
                        principalTable: "event",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_verse_date_canonical_book_canonical_chapter",
                table: "verse_date",
                columns: new[] { "canonical_book", "canonical_chapter" });

            migrationBuilder.CreateIndex(
                name: "ix_verse_date_event_id",
                table: "verse_date",
                column: "event_id");

            migrationBuilder.CreateIndex(
                name: "ix_verse_date_ruler_entity_id",
                table: "verse_date",
                column: "ruler_entity_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "verse_date");
        }
    }
}
