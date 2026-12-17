using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddMailboxes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_email_signature_assignments_signature",
                table: "email_signature_assignments");

            migrationBuilder.AlterColumn<int>(
                name: "signature_id",
                table: "email_signature_assignments",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "display_email",
                table: "email_signature_assignments",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "title",
                table: "email_signature_assignments",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "mailbox_accounts",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    address = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    encrypted_password = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mailbox_accounts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "mailbox_drafts",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    mailbox = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    origin_id = table.Column<long>(type: "bigint", nullable: true),
                    to_address = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    cc = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    bcc = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    body = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mailbox_drafts", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_mailbox_accounts_user_id",
                table: "mailbox_accounts",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mailbox_drafts_user_id_mailbox_origin_id",
                table: "mailbox_drafts",
                columns: new[] { "user_id", "mailbox", "origin_id" });

            migrationBuilder.CreateIndex(
                name: "IX_mailbox_drafts_user_id_mailbox_updated_at",
                table: "mailbox_drafts",
                columns: new[] { "user_id", "mailbox", "updated_at" });

            migrationBuilder.AddForeignKey(
                name: "fk_email_signature_assignments_signature",
                table: "email_signature_assignments",
                column: "signature_id",
                principalTable: "email_signatures",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_email_signature_assignments_signature",
                table: "email_signature_assignments");

            migrationBuilder.DropTable(
                name: "mailbox_accounts");

            migrationBuilder.DropTable(
                name: "mailbox_drafts");

            // Les lignes sans modèle (fonction ou adresse saisie seule) n'existaient pas avant : retirées.
            migrationBuilder.Sql("DELETE FROM email_signature_assignments WHERE signature_id IS NULL;");

            migrationBuilder.DropColumn(
                name: "display_email",
                table: "email_signature_assignments");

            migrationBuilder.DropColumn(
                name: "title",
                table: "email_signature_assignments");

            migrationBuilder.AlterColumn<int>(
                name: "signature_id",
                table: "email_signature_assignments",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "fk_email_signature_assignments_signature",
                table: "email_signature_assignments",
                column: "signature_id",
                principalTable: "email_signatures",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
