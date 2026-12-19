using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddCollectionExhibitionChoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "exhibition_id",
                table: "collection_exhibition_settings",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_collection_exhibition_settings_exhibition_id",
                table: "collection_exhibition_settings",
                column: "exhibition_id");

            migrationBuilder.AddForeignKey(
                name: "FK_collection_exhibition_settings_exhibitions_exhibition_id",
                table: "collection_exhibition_settings",
                column: "exhibition_id",
                principalTable: "exhibitions",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_collection_exhibition_settings_exhibitions_exhibition_id",
                table: "collection_exhibition_settings");

            migrationBuilder.DropIndex(
                name: "IX_collection_exhibition_settings_exhibition_id",
                table: "collection_exhibition_settings");

            migrationBuilder.DropColumn(
                name: "exhibition_id",
                table: "collection_exhibition_settings");
        }
    }
}
