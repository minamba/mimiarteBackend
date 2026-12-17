using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddArtworkPrintFile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "print_bytes",
                table: "artworks",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "print_file_path",
                table: "artworks",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "print_height",
                table: "artworks",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "print_width",
                table: "artworks",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "print_bytes",
                table: "artworks");

            migrationBuilder.DropColumn(
                name: "print_file_path",
                table: "artworks");

            migrationBuilder.DropColumn(
                name: "print_height",
                table: "artworks");

            migrationBuilder.DropColumn(
                name: "print_width",
                table: "artworks");
        }
    }
}
