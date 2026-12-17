using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailAutomations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "activated_at",
                table: "email_templates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "active",
                table: "email_templates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "code",
                table: "email_templates",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "delay_unit",
                table: "email_templates",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "delay_value",
                table: "email_templates",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "frequency",
                table: "email_templates",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_occurrence",
                table: "email_templates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_result",
                table: "email_templates",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_run_at",
                table: "email_templates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "month_day",
                table: "email_templates",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "nature",
                table: "email_templates",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "diffusion");

            migrationBuilder.AddColumn<string>(
                name: "purpose",
                table: "email_templates",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "segments",
                table: "email_templates",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "send_hour",
                table: "email_templates",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "theme",
                table: "email_templates",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "trigger",
                table: "email_templates",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "week_day",
                table: "email_templates",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "email_automation_sends",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    template_id = table.Column<int>(type: "integer", nullable: false),
                    key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_id = table.Column<int>(type: "integer", nullable: true),
                    recipient = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    occurrence = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_email_automation_sends", x => x.id);
                    table.ForeignKey(
                        name: "fk_email_automation_sends_template",
                        column: x => x.template_id,
                        principalTable: "email_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_email_templates_code",
                table: "email_templates",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_email_templates_nature_active",
                table: "email_templates",
                columns: new[] { "nature", "active" });

            migrationBuilder.CreateIndex(
                name: "IX_email_automation_sends_template_id_created_at",
                table: "email_automation_sends",
                columns: new[] { "template_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_email_automation_sends_template_id_key",
                table: "email_automation_sends",
                columns: new[] { "template_id", "key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "email_automation_sends");

            migrationBuilder.DropIndex(
                name: "IX_email_templates_code",
                table: "email_templates");

            migrationBuilder.DropIndex(
                name: "IX_email_templates_nature_active",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "activated_at",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "active",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "code",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "delay_unit",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "delay_value",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "frequency",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "last_occurrence",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "last_result",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "last_run_at",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "month_day",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "nature",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "purpose",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "segments",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "send_hour",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "theme",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "trigger",
                table: "email_templates");

            migrationBuilder.DropColumn(
                name: "week_day",
                table: "email_templates");
        }
    }
}
