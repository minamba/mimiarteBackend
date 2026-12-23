using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddPromotionsFinitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "mentions_json",
                table: "promo_offers",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<long>(
                name: "promo_discount_cents",
                table: "order_items",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "promo_mention",
                table: "order_items",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "promo_name",
                table: "order_items",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "promo_offer_id",
                table: "order_items",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "mentions_json",
                table: "promo_offers");

            migrationBuilder.DropColumn(
                name: "promo_discount_cents",
                table: "order_items");

            migrationBuilder.DropColumn(
                name: "promo_mention",
                table: "order_items");

            migrationBuilder.DropColumn(
                name: "promo_name",
                table: "order_items");

            migrationBuilder.DropColumn(
                name: "promo_offer_id",
                table: "order_items");
        }
    }
}
