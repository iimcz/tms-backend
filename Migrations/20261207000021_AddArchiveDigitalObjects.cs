using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace tms_backend.Migrations
{
    /// <inheritdoc />
    public partial class AddArchiveDigitalObjects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ArchiveObjectId",
                table: "ChatDocuments",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatDocuments_ArchiveObjectId",
                table: "ChatDocuments",
                column: "ArchiveObjectId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChatDocuments_ArchiveObjectId",
                table: "ChatDocuments");

            migrationBuilder.DropColumn(
                name: "ArchiveObjectId",
                table: "ChatDocuments");
        }
    }
}
