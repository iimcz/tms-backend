using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace tms_backend.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantUploadRemoval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "ChatDocuments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OriginalRemovedAt",
                table: "ChatDocuments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemovedAt",
                table: "ChatDocuments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClosedChatConversations",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClosedChatConversations", x => new { x.UserId, x.ConversationId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatDocuments_DeletedAt_RemovedAt",
                table: "ChatDocuments",
                columns: new[] { "DeletedAt", "RemovedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClosedChatConversations");

            migrationBuilder.DropIndex(
                name: "IX_ChatDocuments_DeletedAt_RemovedAt",
                table: "ChatDocuments");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "ChatDocuments");

            migrationBuilder.DropColumn(
                name: "OriginalRemovedAt",
                table: "ChatDocuments");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "ChatDocuments");
        }
    }
}
