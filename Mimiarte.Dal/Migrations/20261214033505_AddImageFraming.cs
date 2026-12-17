using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddImageFraming : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "framing",
                table: "home_images",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cover_framing",
                table: "collections",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 1,
                column: "cover_framing",
                value: null);

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 2,
                column: "cover_framing",
                value: null);

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 3,
                column: "cover_framing",
                value: null);

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 4,
                column: "cover_framing",
                value: null);

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 5,
                column: "cover_framing",
                value: null);

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 6,
                column: "cover_framing",
                value: null);

            migrationBuilder.UpdateData(
                table: "collections",
                keyColumn: "id",
                keyValue: 7,
                column: "cover_framing",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "framing",
                table: "home_images");

            migrationBuilder.DropColumn(
                name: "cover_framing",
                table: "collections");
        }
    }
}
