using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    // Écran Réseaux · planning automatique : 1 table NEUVE, aucune table existante touchée (R060 : migration additive).
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<SocialPlanningMirrorRow> SocialPlanningMirror { get; set; }

        /// <summary>Appelé en fin de OnSocialCreating (MimiarteDatabaseContext.Social.cs), une ligne ajoutée.</summary>
        private static void OnSocialPlanningMirrorCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<SocialPlanningMirrorRow>(e =>
            {
                e.ToTable("social_planning_mirror");
                e.HasKey(x => x.Key);
                e.Property(x => x.Key).HasMaxLength(40).HasColumnName("key");
                e.Property(x => x.SourceSha256).HasMaxLength(64).IsRequired().HasColumnName("source_sha256");
                e.Property(x => x.ItemsJson).HasColumnType("jsonb").IsRequired().HasColumnName("items_json");
                e.Property(x => x.ItemCount).HasColumnName("item_count");
                e.Property(x => x.GeneratedAtUtc).HasColumnName("generated_at_utc");
                e.Property(x => x.ReceivedAtUtc).HasColumnName("received_at_utc");
            });
        }
    }
}
