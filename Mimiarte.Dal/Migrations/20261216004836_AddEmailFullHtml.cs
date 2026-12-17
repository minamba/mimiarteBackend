using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailFullHtml : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "full_html",
                table: "mailbox_drafts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "html",
                table: "mailbox_drafts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "full_html",
                table: "email_templates",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_full_html",
                table: "email_templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "full_html",
                table: "mailbox_drafts");

            migrationBuilder.DropColumn(
                name: "html",
                table: "mailbox_drafts");

            migrationBuilder.DropColumn(
                name: "full_html",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "is_full_html",
                table: "email_templates");
        }
    }
}
