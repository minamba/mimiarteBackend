using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    // Avis clients (migration AddReviews) : tables reviews, review_photos, review_reports, review_events.
    // Partie séparée du contexte : appelée depuis OnModelCreating.
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<Review> Reviews { get; set; }
        public virtual DbSet<ReviewPhoto> ReviewPhotos { get; set; }
        public virtual DbSet<ReviewReport> ReviewReports { get; set; }
        public virtual DbSet<ReviewEvent> ReviewEvents { get; set; }

        private static void OnReviewsCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Review>(entity =>
            {
                entity.ToTable("reviews", t => t.HasCheckConstraint("ck_reviews_rating", "rating BETWEEN 1 AND 5"));
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.OrderId).HasColumnName("order_id");
                entity.Property(e => e.OrderNumber).HasMaxLength(20).IsRequired().HasColumnName("order_number");
                entity.Property(e => e.CustomerId).HasColumnName("customer_id");
                entity.Property(e => e.UserId).HasMaxLength(450).HasColumnName("user_id");
                entity.Property(e => e.Email).HasMaxLength(256).IsRequired().HasColumnName("email");
                entity.Property(e => e.ArtworkId).HasColumnName("artwork_id");
                entity.Property(e => e.ArtworkSlug).HasMaxLength(180).IsRequired().HasColumnName("artwork_slug");
                entity.Property(e => e.ArtworkTitle).HasMaxLength(150).IsRequired().HasColumnName("artwork_title");
                entity.Property(e => e.ArtworkImage).HasMaxLength(500).HasColumnName("artwork_image");
                entity.Property(e => e.FinishLabel).HasMaxLength(200).HasColumnName("finish_label");
                entity.Property(e => e.SizeLabel).HasMaxLength(40).HasColumnName("size_label");
                entity.Property(e => e.Rating).HasColumnName("rating");
                entity.Property(e => e.Title).HasMaxLength(120).HasColumnName("title");
                entity.Property(e => e.Body).HasMaxLength(2000).IsRequired().HasColumnName("body");
                entity.Property(e => e.AuthorFirstName).HasMaxLength(100).IsRequired().HasColumnName("author_first_name");
                entity.Property(e => e.AuthorLastInitial).HasMaxLength(2).HasColumnName("author_last_initial");
                entity.Property(e => e.City).HasMaxLength(80).HasColumnName("city");
                entity.Property(e => e.PublicationConsent).HasColumnName("publication_consent");
                entity.Property(e => e.ConsentAt).HasColumnName("consent_at");
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
                entity.Property(e => e.RejectReason).HasMaxLength(40).HasColumnName("reject_reason");
                entity.Property(e => e.RejectNote).HasMaxLength(500).HasColumnName("reject_note");
                entity.Property(e => e.ModeratedAt).HasColumnName("moderated_at");
                entity.Property(e => e.ModeratedBy).HasMaxLength(256).HasColumnName("moderated_by");
                entity.Property(e => e.PublishedAt).HasColumnName("published_at");
                entity.Property(e => e.Reply).HasMaxLength(2000).HasColumnName("reply");
                entity.Property(e => e.ReplyAt).HasColumnName("reply_at");
                entity.Property(e => e.ReplyBy).HasMaxLength(256).HasColumnName("reply_by");
                entity.Property(e => e.ExperienceAt).HasColumnName("experience_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                // UN AVIS PAR ŒUVRE ET PAR COMMANDE.
                entity.HasIndex(e => new { e.OrderId, e.ArtworkId }).IsUnique();
                entity.HasIndex(e => new { e.Status, e.CreatedAt });
                entity.HasIndex(e => new { e.ArtworkId, e.Status });
                entity.HasIndex(e => e.CustomerId);

                entity.HasOne(e => e.Order)
                    .WithMany()
                    .HasForeignKey(e => e.OrderId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_reviews_order");
            });

            modelBuilder.Entity<ReviewPhoto>(entity =>
            {
                entity.ToTable("review_photos");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ReviewId).HasColumnName("review_id");
                entity.Property(e => e.Url).HasMaxLength(500).IsRequired().HasColumnName("url");
                entity.Property(e => e.Hidden).HasDefaultValue(false).HasColumnName("hidden");
                entity.Property(e => e.SortOrder).HasColumnName("sort_order");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");

                entity.HasIndex(e => e.ReviewId);

                entity.HasOne(e => e.Review)
                    .WithMany(r => r.Photos)
                    .HasForeignKey(e => e.ReviewId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_review_photos_review");
            });

            modelBuilder.Entity<ReviewReport>(entity =>
            {
                entity.ToTable("review_reports");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ReviewId).HasColumnName("review_id");
                entity.Property(e => e.Reason).HasMaxLength(40).IsRequired().HasColumnName("reason");
                entity.Property(e => e.Details).HasMaxLength(1000).HasColumnName("details");
                entity.Property(e => e.Email).HasMaxLength(256).HasColumnName("email");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.HandledAt).HasColumnName("handled_at");
                entity.Property(e => e.HandledBy).HasMaxLength(256).HasColumnName("handled_by");
                entity.Property(e => e.Resolution).HasMaxLength(500).HasColumnName("resolution");

                entity.HasIndex(e => new { e.ReviewId, e.HandledAt });

                entity.HasOne(e => e.Review)
                    .WithMany(r => r.Reports)
                    .HasForeignKey(e => e.ReviewId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_review_reports_review");
            });

            modelBuilder.Entity<ReviewEvent>(entity =>
            {
                entity.ToTable("review_events");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ReviewId).HasColumnName("review_id");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.Action).HasMaxLength(40).IsRequired().HasColumnName("action");
                entity.Property(e => e.Message).HasMaxLength(1000).IsRequired().HasColumnName("message");
                entity.Property(e => e.Author).HasMaxLength(256).IsRequired().HasColumnName("author");

                entity.HasIndex(e => new { e.ReviewId, e.CreatedAt });

                entity.HasOne(e => e.Review)
                    .WithMany(r => r.Events)
                    .HasForeignKey(e => e.ReviewId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_review_events_review");
            });
        }
    }
}
