using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    public class PromoVisualRow
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string MediaKind { get; set; } = "image";
        public string? DesktopUrl { get; set; }
        public string? MobileUrl { get; set; }
        public string? PosterUrl { get; set; }
        public string? MobilePosterUrl { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public int? MobileWidth { get; set; }
        public int? MobileHeight { get; set; }
        public string TextsJson { get; set; } = "{}";
        public DateTime? StartsAtUtc { get; set; }
        public DateTime? EndsAtUtc { get; set; }
        public bool IsShown { get; set; }
        public bool IsVisible { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    public class PromoOfferRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Mention { get; set; } = string.Empty;
        /// <summary>Mention traduite { "en": "…", "de": "…" } (migration AddPromotionsFinitions) ; absente = français.</summary>
        public string MentionsJson { get; set; } = "{}";
        public string Kind { get; set; } = "percent";
        public decimal Value { get; set; }
        public string Target { get; set; } = "site";
        public string TargetKeysJson { get; set; } = "[]";
        public DateTime? StartsAtUtc { get; set; }
        public DateTime? EndsAtUtc { get; set; }
        public bool Enabled { get; set; }
        public bool ShowCountdown { get; set; }
        public DateTime? ActivatedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    public class PromoEventRow
    {
        public long Id { get; set; }
        public DateTime AtUtc { get; set; }
        public string By { get; set; } = string.Empty;
        public string Entity { get; set; } = string.Empty;
        public int EntityId { get; set; }
        public string Action { get; set; } = string.Empty;
        public string? Details { get; set; }
    }

    public class PriceHistoryRow
    {
        public long Id { get; set; }
        public int ArtworkId { get; set; }
        public string Variant { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public DateTime AtUtc { get; set; }
    }

    // Onglet admin « Promotions » (migration AddPromotions) : 4 tables NEUVES, aucune table existante touchée.
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<PromoVisualRow> PromoVisuals { get; set; }
        public virtual DbSet<PromoOfferRow> PromoOffers { get; set; }
        public virtual DbSet<PromoEventRow> PromoEvents { get; set; }
        public virtual DbSet<PriceHistoryRow> PriceHistory { get; set; }

        private static void OnPromotionsCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<PromoVisualRow>(e =>
            {
                e.ToTable("promo_visuals", t => t.HasCheckConstraint("ck_promo_visuals_kind", "media_kind IN ('image', 'video')"));
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.Title).HasMaxLength(120).IsRequired().HasColumnName("title");
                e.Property(x => x.MediaKind).HasMaxLength(10).IsRequired().HasColumnName("media_kind");
                e.Property(x => x.DesktopUrl).HasMaxLength(300).HasColumnName("desktop_url");
                e.Property(x => x.MobileUrl).HasMaxLength(300).HasColumnName("mobile_url");
                e.Property(x => x.PosterUrl).HasMaxLength(300).HasColumnName("poster_url");
                e.Property(x => x.MobilePosterUrl).HasMaxLength(300).HasColumnName("mobile_poster_url");
                e.Property(x => x.Width).HasColumnName("width");
                e.Property(x => x.Height).HasColumnName("height");
                e.Property(x => x.MobileWidth).HasColumnName("mobile_width");
                e.Property(x => x.MobileHeight).HasColumnName("mobile_height");
                e.Property(x => x.TextsJson).HasColumnType("jsonb").IsRequired().HasColumnName("texts_json");
                e.Property(x => x.StartsAtUtc).HasColumnName("starts_at_utc");
                e.Property(x => x.EndsAtUtc).HasColumnName("ends_at_utc");
                e.Property(x => x.IsShown).HasColumnName("is_shown");
                e.Property(x => x.IsVisible).HasColumnName("is_visible");
                e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
                e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
                // Un seul visuel « affiché à la place » : garanti aussi par la base.
                e.HasIndex(x => x.IsShown).IsUnique().HasFilter("is_shown").HasDatabaseName("ux_promo_visuals_shown");
            });

            modelBuilder.Entity<PromoOfferRow>(e =>
            {
                e.ToTable("promo_offers", t =>
                {
                    t.HasCheckConstraint("ck_promo_offers_kind", "kind IN ('percent', 'amount')");
                    t.HasCheckConstraint("ck_promo_offers_target", "target IN ('site', 'collections', 'artworks', 'supports', 'sizes')");
                    t.HasCheckConstraint("ck_promo_offers_value", "value > 0");
                });
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.Name).HasMaxLength(120).IsRequired().HasColumnName("name");
                e.Property(x => x.Mention).HasMaxLength(60).IsRequired().HasColumnName("mention");
                e.Property(x => x.MentionsJson).HasColumnType("jsonb").IsRequired().HasDefaultValueSql("'{}'::jsonb").HasColumnName("mentions_json");
                e.Property(x => x.Kind).HasMaxLength(10).IsRequired().HasColumnName("kind");
                e.Property(x => x.Value).HasPrecision(10, 2).HasColumnName("value");
                e.Property(x => x.Target).HasMaxLength(20).IsRequired().HasColumnName("target");
                e.Property(x => x.TargetKeysJson).HasColumnType("jsonb").IsRequired().HasColumnName("target_keys_json");
                e.Property(x => x.StartsAtUtc).HasColumnName("starts_at_utc");
                e.Property(x => x.EndsAtUtc).HasColumnName("ends_at_utc");
                e.Property(x => x.Enabled).HasColumnName("enabled");
                e.Property(x => x.ShowCountdown).HasColumnName("show_countdown");
                e.Property(x => x.ActivatedAtUtc).HasColumnName("activated_at_utc");
                e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
                e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            });

            modelBuilder.Entity<PromoEventRow>(e =>
            {
                e.ToTable("promo_events");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.AtUtc).HasColumnName("at_utc");
                e.Property(x => x.By).HasMaxLength(200).IsRequired().HasColumnName("by");
                e.Property(x => x.Entity).HasMaxLength(20).IsRequired().HasColumnName("entity");
                e.Property(x => x.EntityId).HasColumnName("entity_id");
                e.Property(x => x.Action).HasMaxLength(40).IsRequired().HasColumnName("action");
                e.Property(x => x.Details).HasColumnType("text").HasColumnName("details");
                e.HasIndex(x => x.AtUtc).HasDatabaseName("ix_promo_events_at");
            });

            modelBuilder.Entity<PriceHistoryRow>(e =>
            {
                e.ToTable("price_history");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.ArtworkId).HasColumnName("artwork_id");
                e.Property(x => x.Variant).HasMaxLength(120).IsRequired().HasColumnName("variant");
                e.Property(x => x.Price).HasPrecision(10, 2).HasColumnName("price");
                e.Property(x => x.AtUtc).HasColumnName("at_utc");
                e.HasIndex(x => new { x.ArtworkId, x.Variant, x.AtUtc }).HasDatabaseName("ix_price_history_artwork_variant_at");
                // Pas de clé étrangère : l'historique des prix d'une œuvre supprimée reste une preuve (Omnibus).
            });
        }
    }
}
