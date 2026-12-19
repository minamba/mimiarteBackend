using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    // Expositions virtuelles (migration AddExhibitions) : tables exhibitions, collection_exhibition_settings.
    // Deux tables NEUVES, rien sur les tables existantes (pas de colonne ajoutée à collections).
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<Exhibition> Exhibitions { get; set; }
        public virtual DbSet<CollectionExhibitionSettings> CollectionExhibitionSettings { get; set; }

        private static void OnExhibitionsCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Exhibition>(entity =>
            {
                entity.ToTable("exhibitions", t =>
                {
                    t.HasCheckConstraint("ck_exhibitions_status", "status IN ('Draft', 'Published', 'Withdrawn')");
                    t.HasCheckConstraint("ck_exhibitions_scene_kind", "scene_kind IN ('Procedural', 'Glb')");
                    // L'exposition par défaut n'a jamais de collection.
                    t.HasCheckConstraint("ck_exhibitions_default_sans_collection", "NOT is_default OR collection_id IS NULL");
                });
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Code).HasMaxLength(60).IsRequired().HasColumnName("code");
                entity.Property(e => e.Slug).HasMaxLength(80).IsRequired().HasColumnName("slug");
                entity.Property(e => e.TitleJson).HasColumnType("text").IsRequired().HasColumnName("title_json");
                entity.Property(e => e.CollectionId).HasColumnName("collection_id");
                entity.Property(e => e.IsDefault).HasColumnName("is_default");
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
                entity.Property(e => e.SceneKind).HasMaxLength(20).IsRequired().HasColumnName("scene_kind");
                entity.Property(e => e.SceneUrl).HasMaxLength(500).HasColumnName("scene_url");
                entity.Property(e => e.ThumbnailPath).HasMaxLength(500).HasColumnName("thumbnail_path");
                entity.Property(e => e.ConfigJson).HasColumnType("text").IsRequired().HasColumnName("config_json");
                entity.Property(e => e.ConfigVersion).HasMaxLength(200).IsRequired().HasColumnName("config_version");
                entity.Property(e => e.SettingsJson).HasColumnType("text").HasColumnName("settings_json");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.Property(e => e.PublishedAt).HasColumnName("published_at");

                entity.HasIndex(e => e.Code).IsUnique();
                entity.HasIndex(e => e.Slug).IsUnique();
                // UNE SEULE exposition par défaut.
                entity.HasIndex(e => e.IsDefault).IsUnique()
                    .HasDatabaseName("ix_exhibitions_un_seul_defaut")
                    .HasFilter("is_default");
                // Au plus UNE exposition dédiée PUBLIÉE par collection.
                entity.HasIndex(e => e.CollectionId).IsUnique()
                    .HasDatabaseName("ix_exhibitions_une_dediee_publiee_par_collection")
                    .HasFilter("status = 'Published' AND collection_id IS NOT NULL");

                // Supprimer une collection qui a une exposition dédiée est interdit (la détacher d'abord).
                entity.HasOne(e => e.Collection)
                    .WithMany()
                    .HasForeignKey(e => e.CollectionId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<CollectionExhibitionSettings>(entity =>
            {
                entity.ToTable("collection_exhibition_settings");
                entity.HasKey(e => e.CollectionId);

                entity.Property(e => e.CollectionId).ValueGeneratedNever().HasColumnName("collection_id");
                entity.Property(e => e.ExhibitionId).HasColumnName("exhibition_id");
                entity.Property(e => e.SettingsJson).HasColumnType("text").IsRequired().HasColumnName("settings_json");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                // Les réglages suivent leur collection.
                entity.HasOne(e => e.Collection)
                    .WithMany()
                    .HasForeignKey(e => e.CollectionId)
                    .OnDelete(DeleteBehavior.Cascade);
                // Exposition choisie : partageable entre collections ; supprimée → retour à la règle automatique.
                entity.HasOne(e => e.Exhibition)
                    .WithMany()
                    .HasForeignKey(e => e.ExhibitionId)
                    .OnDelete(DeleteBehavior.SetNull);
            });
        }
    }
}
