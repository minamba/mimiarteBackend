using Microsoft.EntityFrameworkCore;
using Mimiarte.Domain.Pricing;

namespace Mimiarte.Dal.Entities
{
    // Grille de prix par format (migration AddPriceLadder) : deux tables NEUVES, rien sur les tables existantes (R060).
    // price_ladder (proportion × finition × format, 133 lignes de l'échelle R064 par InsertData), price_ladder_changes (historique).
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<PriceLadderEntry> PriceLadder { get; set; }
        public virtual DbSet<PriceLadderChange> PriceLadderChanges { get; set; }

        /// <summary>Date fixe du seed (une date variable ferait changer la migration à chaque « migrations add »).</summary>
        public static readonly DateTime PriceLadderSeedAt = new(2026, 12, 24, 4, 51, 0, DateTimeKind.Utc);

        private static void OnPriceLadderCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<PriceLadderEntry>(entity =>
            {
                entity.ToTable("price_ladder", t =>
                {
                    t.HasCheckConstraint("ck_price_ladder_prix", "price > 0 AND price % 10 = 9");
                    t.HasCheckConstraint("ck_price_ladder_finition", "finish IN ('papier-encadre', 'toile-nue', 'toile-cadre')");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.Ratio, e.Finish, e.Size }).IsUnique().HasDatabaseName("ux_price_ladder_cle");
                entity.Ignore(e => e.AreaCm2);
                // Seed à id 1…133 (HasData n'avance pas la séquence) : l'identité démarre à 1000 pour qu'une ligne ajoutée
                // par l'import CSV ne reprenne jamais un id pris (clé en double). Reste dans le CreateTable : additif, sans Sql().
                entity.Property(e => e.Id).HasColumnName("id").UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 1000);
                entity.Property(e => e.Ratio).HasMaxLength(5).IsRequired().HasColumnName("ratio");
                entity.Property(e => e.Support).HasMaxLength(20).IsRequired().HasColumnName("support");
                entity.Property(e => e.Finish).HasMaxLength(20).IsRequired().HasColumnName("finish");
                entity.Property(e => e.Size).HasMaxLength(20).IsRequired().HasColumnName("size");
                entity.Property(e => e.WidthCm).HasPrecision(6, 1).HasColumnName("width_cm");
                entity.Property(e => e.HeightCm).HasPrecision(6, 1).HasColumnName("height_cm");
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.Property(e => e.UpdatedBy).HasMaxLength(200).IsRequired().HasColumnName("updated_by");
                // Seed : l'échelle validée (PriceLadderSeedData, généré par donnees/generer_echelle.py). Pour la remplacer
                // (échelle R065, reco d'Ismail…) : régénérer le fichier puis une NOUVELLE migration, ou l'import CSV de l'admin.
                entity.HasData(PriceLadderSeed.Entries(PriceLadderSeedAt));
            });

            modelBuilder.Entity<PriceLadderChange>(entity =>
            {
                entity.ToTable("price_ladder_changes");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.At).HasDatabaseName("ix_price_ladder_changes_at");
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.EntryId).HasColumnName("entry_id");
                entity.Property(e => e.Ratio).HasMaxLength(5).IsRequired().HasColumnName("ratio");
                entity.Property(e => e.Finish).HasMaxLength(20).IsRequired().HasColumnName("finish");
                entity.Property(e => e.Size).HasMaxLength(20).IsRequired().HasColumnName("size");
                entity.Property(e => e.OldPrice).HasColumnName("old_price");
                entity.Property(e => e.NewPrice).HasColumnName("new_price");
                entity.Property(e => e.Reason).HasMaxLength(30).IsRequired().HasColumnName("reason");
                entity.Property(e => e.Detail).HasMaxLength(500).IsRequired().HasColumnName("detail");
                entity.Property(e => e.At).HasColumnName("at");
                entity.Property(e => e.Actor).HasMaxLength(200).IsRequired().HasColumnName("actor");
            });
        }
    }
}
