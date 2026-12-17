using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerResidenceCountry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "residence_country",
                table: "customers",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "residence_country",
                table: "customers");
        }
    }
}
