using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    // Onglet admin « Réseaux » (migration AddSocialPosts) : 5 tables NEUVES, aucune table existante touchée.
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<SocialPostRow> SocialPosts { get; set; }
        public virtual DbSet<SocialPostEventRow> SocialPostEvents { get; set; }
        public virtual DbSet<SocialLabelRow> SocialLabels { get; set; }
        public virtual DbSet<SocialFollowerSnapshotRow> SocialFollowerSnapshots { get; set; }
        public virtual DbSet<SocialMediaSnapshotRow> SocialMediaSnapshots { get; set; }

        private static void OnSocialCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<SocialPostRow>(e =>
            {
                e.ToTable("social_posts", t => t.HasCheckConstraint("ck_social_posts_status",
                    "status IN ('Brouillon', 'AValider', 'ValideParMins', 'Programme', 'PublicationEnCours', 'Publie', 'Annule', 'Echec')"));
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.Network).HasMaxLength(20).IsRequired().HasColumnName("network");
                e.Property(x => x.Kind).HasMaxLength(20).IsRequired().HasColumnName("kind");
                e.Property(x => x.Title).HasMaxLength(200).IsRequired().HasColumnName("title");
                e.Property(x => x.ScheduledAtUtc).HasColumnName("scheduled_at_utc");
                e.Property(x => x.ArtworkId).HasColumnName("artwork_id");
                e.Property(x => x.MediaUrlsJson).HasColumnType("jsonb").IsRequired().HasColumnName("media_urls_json");
                e.Property(x => x.Caption).HasColumnType("text").IsRequired().HasColumnName("caption");
                e.Property(x => x.Hashtags).HasColumnType("text").IsRequired().HasColumnName("hashtags");
                e.Property(x => x.Label).HasMaxLength(100).HasColumnName("label");
                e.Property(x => x.Owner).HasMaxLength(100).HasColumnName("owner");
                e.Property(x => x.Reference).HasMaxLength(100).HasColumnName("reference");
                e.Property(x => x.Notes).HasColumnType("text").HasColumnName("notes");
                e.Property(x => x.Status).HasMaxLength(30).IsRequired().HasColumnName("status");
                e.Property(x => x.ApprovedBy).HasMaxLength(200).HasColumnName("approved_by");
                e.Property(x => x.ApprovedAtUtc).HasColumnName("approved_at_utc");
                e.Property(x => x.ApprovedHash).HasMaxLength(64).HasColumnName("approved_hash");
                e.Property(x => x.ContainerId).HasMaxLength(100).HasColumnName("container_id");
                e.Property(x => x.IgMediaId).HasMaxLength(100).HasColumnName("ig_media_id");
                e.Property(x => x.Permalink).HasMaxLength(500).HasColumnName("permalink");
                e.Property(x => x.LastError).HasColumnType("text").HasColumnName("last_error");
                e.Property(x => x.PreviousError).HasColumnType("text").HasColumnName("previous_error");
                e.Property(x => x.Attempts).HasColumnName("attempts");
                e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
                e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
                e.Property(x => x.PublishingStartedAtUtc).HasColumnName("publishing_started_at_utc");
                e.HasIndex(x => new { x.Status, x.ScheduledAtUtc }).HasDatabaseName("ix_social_posts_status_scheduled");
                e.HasIndex(x => x.ScheduledAtUtc).HasDatabaseName("ix_social_posts_scheduled");
                // Pas de clé étrangère vers artworks : une œuvre supprimée ne doit pas effacer l'historique du planning.
            });

            modelBuilder.Entity<SocialPostEventRow>(e =>
            {
                e.ToTable("social_post_events");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.PostId).HasColumnName("post_id");
                e.Property(x => x.AtUtc).HasColumnName("at_utc");
                e.Property(x => x.By).HasMaxLength(200).IsRequired().HasColumnName("by");
                e.Property(x => x.FromStatus).HasMaxLength(30).HasColumnName("from_status");
                e.Property(x => x.ToStatus).HasMaxLength(30).HasColumnName("to_status");
                e.Property(x => x.Detail).HasColumnType("text").IsRequired().HasColumnName("detail");
                e.HasIndex(x => x.PostId).HasDatabaseName("ix_social_post_events_post");
                // Journal gardé même si la publication est supprimée (pas de clé étrangère).
            });

            modelBuilder.Entity<SocialLabelRow>(e =>
            {
                e.ToTable("social_labels");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.Name).HasMaxLength(100).IsRequired().HasColumnName("name");
                e.Property(x => x.Color).HasMaxLength(9).IsRequired().HasColumnName("color");
                e.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ix_social_labels_name");
            });

            modelBuilder.Entity<SocialFollowerSnapshotRow>(e =>
            {
                e.ToTable("social_follower_snapshots");
                e.HasKey(x => new { x.Network, x.Day });
                e.Property(x => x.Network).HasMaxLength(20).HasColumnName("network");
                e.Property(x => x.Day).HasColumnName("day");
                e.Property(x => x.Followers).HasColumnName("followers");
                e.Property(x => x.TakenAtUtc).HasColumnName("taken_at_utc");
            });

            modelBuilder.Entity<SocialMediaSnapshotRow>(e =>
            {
                e.ToTable("social_media_snapshots");
                e.HasKey(x => new { x.Network, x.MediaId });
                e.Property(x => x.Network).HasMaxLength(20).HasColumnName("network");
                e.Property(x => x.MediaId).HasMaxLength(100).HasColumnName("media_id");
                e.Property(x => x.ProductType).HasMaxLength(30).HasColumnName("product_type");
                e.Property(x => x.MediaType).HasMaxLength(30).HasColumnName("media_type");
                e.Property(x => x.Caption).HasColumnType("text").HasColumnName("caption");
                e.Property(x => x.Permalink).HasMaxLength(500).HasColumnName("permalink");
                e.Property(x => x.PublishedAtUtc).HasColumnName("published_at_utc");
                e.Property(x => x.MetricsJson).HasColumnType("jsonb").IsRequired().HasColumnName("metrics_json");
                e.Property(x => x.Thumbnail).HasColumnName("thumbnail");
                e.Property(x => x.ThumbnailType).HasMaxLength(50).HasColumnName("thumbnail_type");
                e.Property(x => x.TakenAtUtc).HasColumnName("taken_at_utc");
            });

            OnSocialPlanningMirrorCreating(modelBuilder);
        }
    }
}
