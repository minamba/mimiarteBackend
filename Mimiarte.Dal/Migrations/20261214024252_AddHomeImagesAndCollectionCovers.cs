using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddHomeImagesAndCollectionCovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cover_alt",
                table: "collections",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cover_image_path",
                table: "collections",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "home_images",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    image_path = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    alt_text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_home_images", x => x.id);
                });

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 1,
                columns: new[] { "cover_alt", "cover_image_path" },
                values: new object[] { null, null });

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 2,
                columns: new[] { "cover_alt", "cover_image_path" },
                values: new object[] { null, null });

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 3,
                columns: new[] { "cover_alt", "cover_image_path" },
                values: new object[] { null, null });

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 4,
                columns: new[] { "cover_alt", "cover_image_path" },
                values: new object[] { null, null });

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 5,
                columns: new[] { "cover_alt", "cover_image_path" },
                values: new object[] { null, null });

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 6,
                columns: new[] { "cover_alt", "cover_image_path" },
                values: new object[] { null, null });

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 7,
                columns: new[] { "cover_alt", "cover_image_path" },
                values: new object[] { null, null });

            migrationBuilder.CreateIndex(
                name: "IX_home_images_key",
                table: "home_images",
                column: "key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "home_images");

            migrationBuilder.DropColumn(
                name: "cover_alt",
                table: "collections");

            migrationBuilder.DropColumn(
                name: "cover_image_path",
                table: "collections");
        }
    }
}
