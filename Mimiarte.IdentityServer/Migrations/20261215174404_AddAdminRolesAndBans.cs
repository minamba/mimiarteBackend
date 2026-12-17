using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.IdentityServer.Migrations
{
    /// <inheritdoc />
    public partial class AddAdminRolesAndBans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AdminRoleId",
                schema: "identity",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AdminRoles",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Permissions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    SystemKey = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmailBans",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    UserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    BannedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    BannedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    BannedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LiftedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LiftedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    LiftedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailBans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserAuditLog",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ActorUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    ActorEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    TargetUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    TargetEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Details = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAuditLog", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_AdminRoleId",
                schema: "identity",
                table: "AspNetUsers",
                column: "AdminRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminRoles_Name",
                schema: "identity",
                table: "AdminRoles",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdminRoles_SystemKey",
                schema: "identity",
                table: "AdminRoles",
                column: "SystemKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailBans_NormalizedEmail",
                schema: "identity",
                table: "EmailBans",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "IX_EmailBans_UserId",
                schema: "identity",
                table: "EmailBans",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserAuditLog_At",
                schema: "identity",
                table: "UserAuditLog",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_UserAuditLog_TargetUserId_At",
                schema: "identity",
                table: "UserAuditLog",
                columns: new[] { "TargetUserId", "At" });

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_AdminRoles_AdminRoleId",
                schema: "identity",
                table: "AspNetUsers",
                column: "AdminRoleId",
                principalSchema: "identity",
                principalTable: "AdminRoles",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_AdminRoles_AdminRoleId",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "AdminRoles",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "EmailBans",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "UserAuditLog",
                schema: "identity");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_AdminRoleId",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AdminRoleId",
                schema: "identity",
                table: "AspNetUsers");
        }
    }
}
