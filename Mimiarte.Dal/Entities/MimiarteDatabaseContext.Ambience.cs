using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    // Sons d'ambiance des expositions (migration AddAmbientSounds) : tables ambient_sounds, collection_ambient_sounds.
    // Deux tables NEUVES, rien sur les tables existantes.
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<AmbientSound> AmbientSounds { get; set; }
        public virtual DbSet<CollectionAmbientSound> CollectionAmbientSounds { get; set; }

        private static void OnAmbienceCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AmbientSound>(entity =>
            {
                entity.ToTable("ambient_sounds");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Name).HasMaxLength(120).IsRequired().HasColumnName("name");
                entity.Property(e => e.FilePath).HasMaxLength(500).IsRequired().HasColumnName("file_path");
                entity.Property(e => e.ContentType).HasMaxLength(60).IsRequired().HasColumnName("content_type");
                entity.Property(e => e.Bytes).HasColumnName("bytes");
                entity.Property(e => e.Sha256).HasMaxLength(64).IsRequired().HasColumnName("sha256");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                // Même fichier importé deux fois : une seule ligne (le service renvoie l'existante).
                entity.HasIndex(e => e.Sha256).IsUnique();
            });

            modelBuilder.Entity<CollectionAmbientSound>(entity =>
            {
                entity.ToTable("collection_ambient_sounds");
                entity.HasKey(e => e.CollectionId);
                entity.Property(e => e.CollectionId).ValueGeneratedNever().HasColumnName("collection_id");
                entity.Property(e => e.SoundId).HasColumnName("sound_id");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                // L'attribution suit sa collection, et disparaît avec son son (la collection reprend l'ambiance par défaut).
                entity.HasOne(e => e.Collection).WithMany().HasForeignKey(e => e.CollectionId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Sound).WithMany().HasForeignKey(e => e.SoundId).OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}
