using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AllowFullPromoCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_promo_codes_value",
                table: "promo_codes");

            migrationBuilder.AddCheckConstraint(
                name: "ck_promo_codes_value",
                table: "promo_codes",
                sql: "value > 0 AND (kind <> 'percent' OR value <= 100)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_promo_codes_value",
                table: "promo_codes");

            migrationBuilder.AddCheckConstraint(
                name: "ck_promo_codes_value",
                table: "promo_codes",
                sql: "value > 0 AND (kind <> 'percent' OR value <= 90)");
        }
    }
}
