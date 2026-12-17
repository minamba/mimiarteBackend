using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    // Traductions des contenus (migration AddContentTranslations) : table content_translations.
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<ContentTranslation> ContentTranslations { get; set; }

        private static void OnTranslationsCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ContentTranslation>(entity =>
            {
                entity.ToTable("content_translations");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Kind).HasMaxLength(20).IsRequired().HasColumnName("kind");
                entity.Property(e => e.EntityId).HasColumnName("entity_id");
                entity.Property(e => e.Lang).HasMaxLength(5).IsRequired().HasColumnName("lang");
                entity.Property(e => e.Field).HasMaxLength(30).IsRequired().HasColumnName("field");
                entity.Property(e => e.Value).HasMaxLength(4000).IsRequired().HasColumnName("value");
                entity.Property(e => e.IsManual).HasDefaultValue(false).HasColumnName("is_manual");
                entity.Property(e => e.SourceHash).HasMaxLength(64).IsRequired().HasColumnName("source_hash");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.HasIndex(e => new { e.Kind, e.EntityId, e.Lang, e.Field }).IsUnique();
                entity.HasIndex(e => new { e.Kind, e.Lang });
            });
        }
    }
}
