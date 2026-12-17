using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "collections",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: true, defaultValue: 0),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_collections", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "themes",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    collection_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    slug = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    style_prompt = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    palette = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    technique = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    avoid_prompt = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    directives = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    artwork_count = table.Column<int>(type: "integer", nullable: true, defaultValue: 12),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_themes", x => x.id);
                    table.ForeignKey(
                        name: "FK_themes_collections_collection_id",
                        column: x => x.collection_id,
                        principalTable: "collections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "collections",
                columns: new[] { "id", "description", "name", "slug", "sort_order" },
                values: new object[,]
                {
                    { 1, null, "Abstrait", "abstrait", 1 },
                    { 2, null, "Portraits", "portraits", 2 },
                    { 3, null, "Nature", "nature", 3 },
                    { 4, null, "Urbain", "urbain", 4 },
                    { 5, null, "Minimaliste", "minimaliste", 5 },
                    { 6, null, "Coloré", "colore", 6 },
                    { 7, null, "Horizons", "horizons", 7 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_collections_slug",
                table: "collections",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_themes_collection_id",
                table: "themes",
                column: "collection_id");

            migrationBuilder.CreateIndex(
                name: "IX_themes_slug",
                table: "themes",
                column: "slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "themes");

            migrationBuilder.DropTable(
                name: "collections");
        }
    }
}
