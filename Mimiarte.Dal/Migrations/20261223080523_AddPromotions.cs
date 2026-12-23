using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddPromotions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "price_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    artwork_id = table.Column<int>(type: "integer", nullable: false),
                    variant = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_price_history", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "promo_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    entity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    entity_id = table.Column<int>(type: "integer", nullable: false),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    details = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_promo_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "promo_offers",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    mention = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    value = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    target = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_keys_json = table.Column<string>(type: "jsonb", nullable: false),
                    starts_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ends_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    show_countdown = table.Column<bool>(type: "boolean", nullable: false),
                    activated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_promo_offers", x => x.id);
                    table.CheckConstraint("ck_promo_offers_kind", "kind IN ('percent', 'amount')");
                    table.CheckConstraint("ck_promo_offers_target", "target IN ('site', 'collections', 'artworks', 'supports', 'sizes')");
                    table.CheckConstraint("ck_promo_offers_value", "value > 0");
                });

            migrationBuilder.CreateTable(
                name: "promo_visuals",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    media_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    desktop_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    mobile_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    poster_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    mobile_poster_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    width = table.Column<int>(type: "integer", nullable: true),
                    height = table.Column<int>(type: "integer", nullable: true),
                    mobile_width = table.Column<int>(type: "integer", nullable: true),
                    mobile_height = table.Column<int>(type: "integer", nullable: true),
                    texts_json = table.Column<string>(type: "jsonb", nullable: false),
                    starts_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ends_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_shown = table.Column<bool>(type: "boolean", nullable: false),
                    is_visible = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_promo_visuals", x => x.id);
                    table.CheckConstraint("ck_promo_visuals_kind", "media_kind IN ('image', 'video')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_price_history_artwork_variant_at",
                table: "price_history",
                columns: new[] { "artwork_id", "variant", "at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_promo_events_at",
                table: "promo_events",
                column: "at_utc");

            migrationBuilder.CreateIndex(
                name: "ux_promo_visuals_shown",
                table: "promo_visuals",
                column: "is_shown",
                unique: true,
                filter: "is_shown");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "price_history");

            migrationBuilder.DropTable(
                name: "promo_events");

            migrationBuilder.DropTable(
                name: "promo_offers");

            migrationBuilder.DropTable(
                name: "promo_visuals");
        }
    }
}
