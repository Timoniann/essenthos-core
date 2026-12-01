using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Essenthos.Core.Accounts.Migrations
{
    /// <inheritdoc />
    public partial class AiConversations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "context_tokens",
                table: "ai_question",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "conversation_id",
                table: "ai_question",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "turn",
                table: "ai_question",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateIndex(
                name: "ix_ai_question_conversation_id_turn",
                table: "ai_question",
                columns: new[] { "conversation_id", "turn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_ai_question_conversation_id_turn",
                table: "ai_question");

            migrationBuilder.DropColumn(
                name: "context_tokens",
                table: "ai_question");

            migrationBuilder.DropColumn(
                name: "conversation_id",
                table: "ai_question");

            migrationBuilder.DropColumn(
                name: "turn",
                table: "ai_question");
        }
    }
}
