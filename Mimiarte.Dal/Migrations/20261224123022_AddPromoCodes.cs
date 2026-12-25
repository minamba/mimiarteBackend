using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddPromoCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "banner_texts_json",
                table: "promo_offers",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<bool>(
                name: "show_in_banner",
                table: "promo_offers",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "email_key",
                table: "orders",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "promo_code",
                table: "orders",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "promo_code_discount_cents",
                table: "orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "promo_code_id",
                table: "orders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "code_discount_cents",
                table: "order_items",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "promo_codes",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    value = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_keys_json = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    stackable = table.Column<bool>(type: "boolean", nullable: false),
                    first_order_only = table.Column<bool>(type: "boolean", nullable: false),
                    max_uses = table.Column<int>(type: "integer", nullable: true),
                    starts_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ends_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_promo_codes", x => x.id);
                    table.CheckConstraint("ck_promo_codes_code", "code ~ '^[A-Z0-9_-]{3,30}$'");
                    table.CheckConstraint("ck_promo_codes_kind", "kind IN ('percent', 'amount')");
                    table.CheckConstraint("ck_promo_codes_max_uses", "max_uses IS NULL OR max_uses >= 1");
                    table.CheckConstraint("ck_promo_codes_scope", "scope IN ('site', 'collections', 'artworks', 'customers')");
                    table.CheckConstraint("ck_promo_codes_value", "value > 0 AND (kind <> 'percent' OR value <= 90)");
                });

            migrationBuilder.CreateTable(
                name: "promo_code_redemptions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code_id = table.Column<int>(type: "integer", nullable: false),
                    order_id = table.Column<int>(type: "integer", nullable: false),
                    order_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    customer_id = table.Column<int>(type: "integer", nullable: true),
                    email_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    address_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    card_fingerprint = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    discount_cents = table.Column<long>(type: "bigint", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    used_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    flagged = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_promo_code_redemptions", x => x.id);
                    table.CheckConstraint("ck_promo_code_redemptions_status", "status IN ('reserved', 'used', 'released')");
                    table.ForeignKey(
                        name: "fk_promo_code_redemptions_code",
                        column: x => x.code_id,
                        principalTable: "promo_codes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_promo_code_redemptions_order",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_orders_email_key",
                table: "orders",
                column: "email_key");

            migrationBuilder.CreateIndex(
                name: "ix_orders_promo_code_id",
                table: "orders",
                column: "promo_code_id");

            migrationBuilder.CreateIndex(
                name: "ix_promo_code_redemptions_address_key",
                table: "promo_code_redemptions",
                column: "address_key");

            migrationBuilder.CreateIndex(
                name: "ix_promo_code_redemptions_code_status",
                table: "promo_code_redemptions",
                columns: new[] { "code_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_promo_code_redemptions_email_key",
                table: "promo_code_redemptions",
                column: "email_key");

            migrationBuilder.CreateIndex(
                name: "ux_promo_code_redemptions_order_live",
                table: "promo_code_redemptions",
                column: "order_id",
                unique: true,
                filter: "status <> 'released'");

            migrationBuilder.CreateIndex(
                name: "ux_promo_codes_code",
                table: "promo_codes",
                column: "code",
                unique: true);

            // Rattrapage de orders.email_key pour les commandes EXISTANTES (rien d'autre n'est modifié), avec la même règle que
            // PromoIdentity.EmailKey : minuscules, sans espaces autour ; partie avant « + » ; gmail.com / googlemail.com :
            // points retirés, domaine gmail.com. Le domaine est ce qui suit le DERNIER « @ ».
            migrationBuilder.Sql(@"
UPDATE orders AS o
SET email_key = left(k.email_key, 256)
FROM (
    SELECT t.id,
           CASE
               WHEN t.domain IS NULL THEN t.e
               WHEN t.domain IN ('gmail.com', 'googlemail.com') THEN replace(split_part(t.local, '+', 1), '.', '') || '@gmail.com'
               ELSE split_part(t.local, '+', 1) || '@' || t.domain
           END AS email_key
    FROM (
        SELECT s.id, s.e,
               substring(s.e FROM '@([^@]*)$') AS domain,
               regexp_replace(s.e, '@[^@]*$', '') AS local
        FROM (SELECT id, lower(btrim(email)) AS e FROM orders) AS s
    ) AS t
) AS k
WHERE o.id = k.id AND o.email_key IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "promo_code_redemptions");

            migrationBuilder.DropTable(
                name: "promo_codes");

            migrationBuilder.DropIndex(
                name: "ix_orders_email_key",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_orders_promo_code_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "banner_texts_json",
                table: "promo_offers");

            migrationBuilder.DropColumn(
                name: "show_in_banner",
                table: "promo_offers");

            migrationBuilder.DropColumn(
                name: "email_key",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "promo_code",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "promo_code_discount_cents",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "promo_code_id",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "code_discount_cents",
                table: "order_items");
        }
    }
}
