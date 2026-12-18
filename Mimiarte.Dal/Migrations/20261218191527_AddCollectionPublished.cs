using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddCollectionPublished : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_published",
                table: "collections",
                type: "boolean",
                nullable: false,
                defaultValue: true);   // collections existantes : restent en ligne
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_published",
                table: "collections");
        }
    }
}
