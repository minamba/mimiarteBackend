using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddExhibitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "collection_exhibition_settings",
                columns: table => new
                {
                    collection_id = table.Column<int>(type: "integer", nullable: false),
                    settings_json = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_collection_exhibition_settings", x => x.collection_id);
                    table.ForeignKey(
                        name: "FK_collection_exhibition_settings_collections_collection_id",
                        column: x => x.collection_id,
                        principalTable: "collections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "exhibitions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    slug = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title_json = table.Column<string>(type: "text", nullable: false),
                    collection_id = table.Column<int>(type: "integer", nullable: true),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    scene_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    scene_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    thumbnail_path = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    config_json = table.Column<string>(type: "text", nullable: false),
                    config_version = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    settings_json = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    published_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_exhibitions", x => x.id);
                    table.CheckConstraint("ck_exhibitions_default_sans_collection", "NOT is_default OR collection_id IS NULL");
                    table.CheckConstraint("ck_exhibitions_scene_kind", "scene_kind IN ('Procedural', 'Glb')");
                    table.CheckConstraint("ck_exhibitions_status", "status IN ('Draft', 'Published', 'Withdrawn')");
                    table.ForeignKey(
                        name: "FK_exhibitions_collections_collection_id",
                        column: x => x.collection_id,
                        principalTable: "collections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_exhibitions_code",
                table: "exhibitions",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_exhibitions_slug",
                table: "exhibitions",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_exhibitions_un_seul_defaut",
                table: "exhibitions",
                column: "is_default",
                unique: true,
                filter: "is_default");

            migrationBuilder.CreateIndex(
                name: "ix_exhibitions_une_dediee_publiee_par_collection",
                table: "exhibitions",
                column: "collection_id",
                unique: true,
                filter: "status = 'Published' AND collection_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "collection_exhibition_settings");

            migrationBuilder.DropTable(
                name: "exhibitions");
        }
    }
}
