using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddArtworkShowcase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_featured",
                table: "artworks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "published_at",
                table: "artworks",
                type: "timestamp with time zone",
                nullable: true);

            // Œuvres déjà en ligne : date de création comme date de première publication.
            migrationBuilder.Sql("UPDATE artworks SET published_at = COALESCE(created_at, now()) WHERE is_published AND published_at IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_featured",
                table: "artworks");

            migrationBuilder.DropColumn(
                name: "published_at",
                table: "artworks");
        }
    }
}
