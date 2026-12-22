using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddSocialPosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "social_follower_snapshots",
                columns: table => new
                {
                    network = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    followers = table.Column<long>(type: "bigint", nullable: false),
                    taken_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_social_follower_snapshots", x => new { x.network, x.day });
                });

            migrationBuilder.CreateTable(
                name: "social_labels",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    color = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_social_labels", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "social_media_snapshots",
                columns: table => new
                {
                    network = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    media_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    product_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    media_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    caption = table.Column<string>(type: "text", nullable: true),
                    permalink = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    published_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    metrics_json = table.Column<string>(type: "jsonb", nullable: false),
                    thumbnail = table.Column<byte[]>(type: "bytea", nullable: true),
                    thumbnail_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    taken_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_social_media_snapshots", x => new { x.network, x.media_id });
                });

            migrationBuilder.CreateTable(
                name: "social_post_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    post_id = table.Column<int>(type: "integer", nullable: false),
                    at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    from_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    to_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    detail = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_social_post_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "social_posts",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    network = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    scheduled_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    artwork_id = table.Column<int>(type: "integer", nullable: true),
                    media_urls_json = table.Column<string>(type: "jsonb", nullable: false),
                    caption = table.Column<string>(type: "text", nullable: false),
                    hashtags = table.Column<string>(type: "text", nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    owner = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    approved_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    approved_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    approved_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    container_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ig_media_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    permalink = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    previous_error = table.Column<string>(type: "text", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    publishing_started_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_social_posts", x => x.id);
                    table.CheckConstraint("ck_social_posts_status", "status IN ('Brouillon', 'AValider', 'ValideParMins', 'Programme', 'PublicationEnCours', 'Publie', 'Annule', 'Echec')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_social_labels_name",
                table: "social_labels",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_social_post_events_post",
                table: "social_post_events",
                column: "post_id");

            migrationBuilder.CreateIndex(
                name: "ix_social_posts_scheduled",
                table: "social_posts",
                column: "scheduled_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_social_posts_status_scheduled",
                table: "social_posts",
                columns: new[] { "status", "scheduled_at_utc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "social_follower_snapshots");

            migrationBuilder.DropTable(
                name: "social_labels");

            migrationBuilder.DropTable(
                name: "social_media_snapshots");

            migrationBuilder.DropTable(
                name: "social_post_events");

            migrationBuilder.DropTable(
                name: "social_posts");
        }
    }
}
