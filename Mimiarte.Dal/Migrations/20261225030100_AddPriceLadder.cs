using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddPriceLadder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "price_ladder",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:IdentitySequenceOptions", "'1000', '1', '', '', 'False', '1'")
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ratio = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    support = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    finish = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    size = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    width_cm = table.Column<decimal>(type: "numeric(6,1)", precision: 6, scale: 1, nullable: false),
                    height_cm = table.Column<decimal>(type: "numeric(6,1)", precision: 6, scale: 1, nullable: false),
                    price = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_price_ladder", x => x.id);
                    table.CheckConstraint("ck_price_ladder_finition", "finish IN ('papier-encadre', 'toile-nue', 'toile-cadre')");
                    table.CheckConstraint("ck_price_ladder_prix", "price > 0 AND price % 10 = 9");
                });

            migrationBuilder.CreateTable(
                name: "price_ladder_changes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    entry_id = table.Column<int>(type: "integer", nullable: false),
                    ratio = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    finish = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    size = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    old_price = table.Column<int>(type: "integer", nullable: true),
                    new_price = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_price_ladder_changes", x => x.id);
                });

            migrationBuilder.InsertData(
                table: "price_ladder",
                columns: new[] { "id", "finish", "height_cm", "price", "ratio", "size", "support", "updated_at", "updated_by", "width_cm" },
                values: new object[,]
                {
                    { 1, "papier-encadre", 50m, 259, "1:1", "50x50", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50m },
                    { 2, "papier-encadre", 70m, 389, "1:1", "70x70", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 70m },
                    { 3, "papier-encadre", 100m, 679, "1:1", "100x100", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 100m },
                    { 4, "toile-nue", 20.3m, 79, "1:1", "20x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 20.3m },
                    { 5, "toile-nue", 30.5m, 119, "1:1", "30x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 6, "toile-nue", 50.8m, 209, "1:1", "50x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 7, "toile-nue", 71.1m, 329, "1:1", "70x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 71.1m },
                    { 8, "toile-nue", 81.3m, 339, "1:1", "80x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 9, "toile-nue", 101.6m, 349, "1:1", "100x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 10, "toile-nue", 121.9m, 389, "1:1", "120x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 11, "toile-nue", 134.6m, 399, "1:1", "135x135", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 134.6m },
                    { 12, "toile-cadre", 20.3m, 129, "1:1", "20x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 20.3m },
                    { 13, "toile-cadre", 30.5m, 169, "1:1", "30x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 14, "toile-cadre", 50.8m, 309, "1:1", "50x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 15, "toile-cadre", 71.1m, 399, "1:1", "70x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 71.1m },
                    { 16, "toile-cadre", 81.3m, 419, "1:1", "80x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 17, "toile-cadre", 101.6m, 449, "1:1", "100x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 18, "toile-cadre", 121.9m, 519, "1:1", "120x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 19, "toile-cadre", 134.6m, 549, "1:1", "135x135", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 134.6m },
                    { 20, "papier-encadre", 30.5m, 119, "2:3", "30.5x20.3", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 20.3m },
                    { 21, "papier-encadre", 20.3m, 119, "3:2", "30.5x20.3", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 22, "papier-encadre", 91.4m, 419, "2:3", "91.4x61", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 23, "papier-encadre", 61m, 419, "3:2", "91.4x61", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 91.4m },
                    { 24, "toile-nue", 30.5m, 89, "2:3", "30x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 20.3m },
                    { 25, "toile-nue", 20.3m, 89, "3:2", "30x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 26, "toile-nue", 45.7m, 149, "2:3", "45x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 27, "toile-nue", 30.5m, 149, "3:2", "45x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 45.7m },
                    { 28, "toile-nue", 61m, 209, "2:3", "60x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 40.6m },
                    { 29, "toile-nue", 40.6m, 209, "3:2", "60x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 30, "toile-nue", 76.2m, 269, "2:3", "75x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 31, "toile-nue", 50.8m, 269, "3:2", "75x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 76.2m },
                    { 32, "toile-nue", 83.8m, 289, "2:3", "85x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 55.9m },
                    { 33, "toile-nue", 55.9m, 289, "3:2", "85x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 83.8m },
                    { 34, "toile-nue", 91.4m, 309, "2:3", "90x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 35, "toile-nue", 61m, 309, "3:2", "90x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 91.4m },
                    { 36, "toile-nue", 106.7m, 339, "2:3", "105x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 71.1m },
                    { 37, "toile-nue", 71.1m, 339, "3:2", "105x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 106.7m },
                    { 38, "toile-nue", 121.9m, 349, "2:3", "120x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 39, "toile-nue", 81.3m, 349, "3:2", "120x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 40, "toile-nue", 152.4m, 389, "2:3", "150x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 41, "toile-nue", 101.6m, 389, "3:2", "150x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 152.4m },
                    { 42, "toile-cadre", 30.5m, 139, "2:3", "30x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 20.3m },
                    { 43, "toile-cadre", 20.3m, 139, "3:2", "30x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 44, "toile-cadre", 45.7m, 209, "2:3", "45x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 45, "toile-cadre", 30.5m, 209, "3:2", "45x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 45.7m },
                    { 46, "toile-cadre", 61m, 279, "2:3", "60x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 40.6m },
                    { 47, "toile-cadre", 40.6m, 279, "3:2", "60x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 48, "toile-cadre", 76.2m, 359, "2:3", "75x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 49, "toile-cadre", 50.8m, 359, "3:2", "75x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 76.2m },
                    { 50, "toile-cadre", 83.8m, 379, "2:3", "85x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 55.9m },
                    { 51, "toile-cadre", 55.9m, 379, "3:2", "85x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 83.8m },
                    { 52, "toile-cadre", 91.4m, 389, "2:3", "90x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 53, "toile-cadre", 61m, 389, "3:2", "90x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 91.4m },
                    { 54, "toile-cadre", 106.7m, 439, "2:3", "105x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 71.1m },
                    { 55, "toile-cadre", 71.1m, 439, "3:2", "105x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 106.7m },
                    { 56, "toile-cadre", 121.9m, 459, "2:3", "120x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 57, "toile-cadre", 81.3m, 459, "3:2", "120x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 58, "toile-cadre", 152.4m, 539, "2:3", "150x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 59, "toile-cadre", 101.6m, 539, "3:2", "150x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 152.4m },
                    { 60, "papier-encadre", 40m, 169, "3:4", "40x30", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30m },
                    { 61, "papier-encadre", 30m, 169, "4:3", "40x30", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 40m },
                    { 62, "papier-encadre", 40.6m, 179, "3:4", "40.6x30.5", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 63, "papier-encadre", 30.5m, 179, "4:3", "40.6x30.5", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 40.6m },
                    { 64, "papier-encadre", 61m, 279, "3:4", "61x45.7", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 45.7m },
                    { 65, "papier-encadre", 45.7m, 279, "4:3", "61x45.7", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 66, "toile-nue", 40.6m, 139, "3:4", "40x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 67, "toile-nue", 30.5m, 139, "4:3", "40x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 40.6m },
                    { 68, "toile-nue", 50.8m, 179, "3:4", "50x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 38.1m },
                    { 69, "toile-nue", 38.1m, 179, "4:3", "50x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 70, "toile-nue", 71.1m, 269, "3:4", "70x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 53.3m },
                    { 71, "toile-nue", 53.3m, 269, "4:3", "70x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 71.1m },
                    { 72, "toile-nue", 81.3m, 309, "3:4", "80x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 73, "toile-nue", 61m, 309, "4:3", "80x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 74, "toile-nue", 91.4m, 319, "3:4", "90x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 68.6m },
                    { 75, "toile-nue", 68.6m, 319, "4:3", "90x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 91.4m },
                    { 76, "toile-nue", 101.6m, 329, "3:4", "100x75", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 76.2m },
                    { 77, "toile-nue", 76.2m, 329, "4:3", "100x75", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 78, "toile-nue", 142.2m, 389, "3:4", "140x105", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 106.7m },
                    { 79, "toile-nue", 106.7m, 389, "4:3", "140x105", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 142.2m },
                    { 80, "toile-nue", 162.6m, 429, "3:4", "165x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 81, "toile-nue", 121.9m, 429, "4:3", "165x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 162.6m },
                    { 82, "toile-cadre", 40.6m, 199, "3:4", "40x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 30.5m },
                    { 83, "toile-cadre", 30.5m, 199, "4:3", "40x30", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 40.6m },
                    { 84, "toile-cadre", 50.8m, 259, "3:4", "50x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 38.1m },
                    { 85, "toile-cadre", 38.1m, 259, "4:3", "50x40", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 86, "toile-cadre", 71.1m, 359, "3:4", "70x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 53.3m },
                    { 87, "toile-cadre", 53.3m, 359, "4:3", "70x55", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 71.1m },
                    { 88, "toile-cadre", 81.3m, 399, "3:4", "80x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 89, "toile-cadre", 61m, 399, "4:3", "80x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 90, "toile-cadre", 91.4m, 419, "3:4", "90x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 68.6m },
                    { 91, "toile-cadre", 68.6m, 419, "4:3", "90x70", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 91.4m },
                    { 92, "toile-cadre", 101.6m, 439, "3:4", "100x75", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 76.2m },
                    { 93, "toile-cadre", 76.2m, 439, "4:3", "100x75", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 94, "toile-cadre", 142.2m, 529, "3:4", "140x105", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 106.7m },
                    { 95, "toile-cadre", 106.7m, 529, "4:3", "140x105", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 142.2m },
                    { 96, "toile-cadre", 162.6m, 629, "3:4", "165x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 97, "toile-cadre", 121.9m, 629, "4:3", "165x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 162.6m },
                    { 98, "papier-encadre", 50m, 229, "4:5", "50x40", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 40m },
                    { 99, "papier-encadre", 40m, 229, "5:4", "50x40", "papier", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50m },
                    { 100, "toile-nue", 25.4m, 79, "4:5", "25x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 20.3m },
                    { 101, "toile-nue", 20.3m, 79, "5:4", "25x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 25.4m },
                    { 102, "toile-nue", 63.5m, 239, "4:5", "65x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 103, "toile-nue", 50.8m, 239, "5:4", "65x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 63.5m },
                    { 104, "toile-nue", 76.2m, 299, "4:5", "75x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 105, "toile-nue", 61m, 299, "5:4", "75x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 76.2m },
                    { 106, "toile-nue", 101.6m, 319, "4:5", "100x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 107, "toile-nue", 81.3m, 319, "5:4", "100x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 108, "toile-nue", 127m, 369, "4:5", "125x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 109, "toile-nue", 101.6m, 369, "5:4", "125x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 127m },
                    { 110, "toile-nue", 152.4m, 409, "4:5", "150x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 111, "toile-nue", 121.9m, 409, "5:4", "150x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 152.4m },
                    { 112, "toile-cadre", 25.4m, 139, "4:5", "25x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 20.3m },
                    { 113, "toile-cadre", 20.3m, 139, "5:4", "25x20", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 25.4m },
                    { 114, "toile-cadre", 63.5m, 329, "4:5", "65x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 115, "toile-cadre", 50.8m, 329, "5:4", "65x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 63.5m },
                    { 116, "toile-cadre", 76.2m, 379, "4:5", "75x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 61m },
                    { 117, "toile-cadre", 61m, 379, "5:4", "75x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 76.2m },
                    { 118, "toile-cadre", 101.6m, 439, "4:5", "100x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 81.3m },
                    { 119, "toile-cadre", 81.3m, 439, "5:4", "100x80", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 120, "toile-cadre", 127m, 499, "4:5", "125x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 121, "toile-cadre", 101.6m, 499, "5:4", "125x100", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 127m },
                    { 122, "toile-cadre", 152.4m, 579, "4:5", "150x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 123, "toile-cadre", 121.9m, 579, "5:4", "150x120", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 152.4m },
                    { 124, "toile-nue", 25.4m, 139, "2:1", "50x25", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 125, "toile-nue", 50.8m, 309, "2:1", "100x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 126, "toile-nue", 61m, 329, "2:1", "120x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 127, "toile-nue", 63.5m, 339, "2:1", "125x65", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 127m },
                    { 128, "toile-nue", 76.2m, 369, "2:1", "150x75", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 152.4m },
                    { 129, "toile-cadre", 25.4m, 199, "2:1", "50x25", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 50.8m },
                    { 130, "toile-cadre", 50.8m, 399, "2:1", "100x50", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 101.6m },
                    { 131, "toile-cadre", 61m, 429, "2:1", "120x60", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 121.9m },
                    { 132, "toile-cadre", 63.5m, 469, "2:1", "125x65", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 127m },
                    { 133, "toile-cadre", 76.2m, 479, "2:1", "150x75", "toile", new DateTime(2026, 12, 24, 4, 51, 0, 0, DateTimeKind.Utc), "echelle-premium", 152.4m }
                });

            migrationBuilder.CreateIndex(
                name: "ux_price_ladder_cle",
                table: "price_ladder",
                columns: new[] { "ratio", "finish", "size" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_ladder_changes_at",
                table: "price_ladder_changes",
                column: "at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "price_ladder");

            migrationBuilder.DropTable(
                name: "price_ladder_changes");
        }
    }
}
