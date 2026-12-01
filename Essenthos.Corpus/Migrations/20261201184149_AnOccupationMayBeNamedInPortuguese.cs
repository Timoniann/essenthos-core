using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Essenthos.Core.Migrations
{
    /// <inheritdoc />
    public partial class AnOccupationMayBeNamedInPortuguese : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_occupation_label_language",
                table: "occupation_label");

            migrationBuilder.AddCheckConstraint(
                name: "ck_occupation_label_language",
                table: "occupation_label",
                sql: "language IN ('eng', 'ukr', 'deu', 'spa', 'por')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_occupation_label_language",
                table: "occupation_label");

            migrationBuilder.AddCheckConstraint(
                name: "ck_occupation_label_language",
                table: "occupation_label",
                sql: "language IN ('eng', 'ukr', 'deu', 'spa')");
        }
    }
}
