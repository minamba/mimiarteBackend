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
        /// <summary>Texte du bandeau sous la navbar { "fr": "…", "en": "…" } (migration AddPromoCodes).</summary>
        public string BannerTextsJson { get; set; } = "{}";
        public bool ShowInBanner { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    /// <summary>Code promo (table promo_codes, migration AddPromoCodes).</summary>
    public class PromoCodeRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Kind { get; set; } = "percent";
        public decimal Value { get; set; }
        public string Scope { get; set; } = "site";
        public string TargetKeysJson { get; set; } = "[]";
        public bool Stackable { get; set; }
        public bool FirstOrderOnly { get; set; }
        public bool ShowInBanner { get; set; }
        /// <summary>Langues du bandeau « fr,en » (vide = toutes) — migration AddPromoCodeBannerLangs.</summary>
        public string BannerLangs { get; set; } = string.Empty;
        /// <summary>Utilisable plusieurs fois par la même personne — migration AddPromoCodeUnlimitedPerPerson.</summary>
        public bool UnlimitedPerPerson { get; set; }
        public int? MaxUses { get; set; }
        public DateTime? StartsAtUtc { get; set; }
        public DateTime? EndsAtUtc { get; set; }
        public bool Enabled { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    /// <summary>Utilisation d'un code (table promo_code_redemptions) : réservée → utilisée ou libérée.</summary>
    public class PromoCodeRedemptionRow
    {
        public long Id { get; set; }
        public int CodeId { get; set; }
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int? CustomerId { get; set; }
        public string EmailKey { get; set; } = string.Empty;
        public string AddressKey { get; set; } = string.Empty;
        public string? CardFingerprint { get; set; }
        public string Status { get; set; } = "reserved";
        public long DiscountCents { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? UsedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        /// <summary>Carte déjà utilisée pour ce code par une autre commande payée : commande signalée.</summary>
        public bool Flagged { get; set; }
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
    // Codes promo (migration AddPromoCodes) : promo_codes et promo_code_redemptions, colonnes ajoutées à promo_offers / orders / order_items.
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<PromoVisualRow> PromoVisuals { get; set; }
        public virtual DbSet<PromoOfferRow> PromoOffers { get; set; }
        public virtual DbSet<PromoEventRow> PromoEvents { get; set; }
        public virtual DbSet<PriceHistoryRow> PriceHistory { get; set; }
        public virtual DbSet<PromoCodeRow> PromoCodes { get; set; }
        public virtual DbSet<PromoCodeRedemptionRow> PromoCodeRedemptions { get; set; }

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
                // Bandeau sous la navbar (migration AddPromoCodes) : offres existantes sans texte = absentes du bandeau.
                e.Property(x => x.BannerTextsJson).HasColumnType("jsonb").IsRequired().HasDefaultValueSql("'{}'::jsonb").HasColumnName("banner_texts_json");
                e.Property(x => x.ShowInBanner).IsRequired().HasDefaultValue(true).HasColumnName("show_in_banner");
                e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
                e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            });

            // Codes promo (migration AddPromoCodes) : 2 tables NEUVES.
            modelBuilder.Entity<PromoCodeRow>(e =>
            {
                e.ToTable("promo_codes", t =>
                {
                    t.HasCheckConstraint("ck_promo_codes_kind", "kind IN ('percent', 'amount')");
                    t.HasCheckConstraint("ck_promo_codes_scope", "scope IN ('site', 'collections', 'artworks', 'customers')");
                    t.HasCheckConstraint("ck_promo_codes_value", "value > 0 AND (kind <> 'percent' OR value <= 100)");
                    t.HasCheckConstraint("ck_promo_codes_code", "code ~ '^[A-Z0-9_-]{3,30}$'");
                    t.HasCheckConstraint("ck_promo_codes_max_uses", "max_uses IS NULL OR max_uses >= 1");
                });
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.Code).HasMaxLength(30).IsRequired().HasColumnName("code");
                e.Property(x => x.Description).HasMaxLength(200).HasColumnName("description");
                e.Property(x => x.Kind).HasMaxLength(10).IsRequired().HasColumnName("kind");
                e.Property(x => x.Value).HasPrecision(10, 2).HasColumnName("value");
                e.Property(x => x.Scope).HasMaxLength(20).IsRequired().HasColumnName("scope");
                e.Property(x => x.TargetKeysJson).HasColumnType("jsonb").IsRequired().HasDefaultValueSql("'[]'::jsonb").HasColumnName("target_keys_json");
                e.Property(x => x.Stackable).HasColumnName("stackable");
                e.Property(x => x.FirstOrderOnly).HasColumnName("first_order_only");
                e.Property(x => x.ShowInBanner).HasDefaultValue(false).HasColumnName("show_in_banner");
                e.Property(x => x.BannerLangs).HasMaxLength(64).IsRequired().HasDefaultValue("").HasColumnName("banner_langs");
                e.Property(x => x.UnlimitedPerPerson).HasDefaultValue(false).HasColumnName("unlimited_per_person");
                e.Property(x => x.MaxUses).HasColumnName("max_uses");
                e.Property(x => x.StartsAtUtc).HasColumnName("starts_at_utc");
                e.Property(x => x.EndsAtUtc).HasColumnName("ends_at_utc");
                e.Property(x => x.Enabled).HasColumnName("enabled");
                e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
                e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
                e.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_promo_codes_code");
            });

            modelBuilder.Entity<PromoCodeRedemptionRow>(e =>
            {
                e.ToTable("promo_code_redemptions", t =>
                    t.HasCheckConstraint("ck_promo_code_redemptions_status", "status IN ('reserved', 'used', 'released')"));
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasColumnName("id");
                e.Property(x => x.CodeId).HasColumnName("code_id");
                e.Property(x => x.OrderId).HasColumnName("order_id");
                e.Property(x => x.OrderNumber).HasMaxLength(20).IsRequired().HasColumnName("order_number");
                e.Property(x => x.CustomerId).HasColumnName("customer_id");
                e.Property(x => x.EmailKey).HasMaxLength(256).IsRequired().HasColumnName("email_key");
                e.Property(x => x.AddressKey).HasMaxLength(64).IsRequired().HasColumnName("address_key");
                e.Property(x => x.CardFingerprint).HasMaxLength(100).HasColumnName("card_fingerprint");
                e.Property(x => x.Status).HasMaxLength(10).IsRequired().HasColumnName("status");
                e.Property(x => x.DiscountCents).HasColumnName("discount_cents");
                e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
                e.Property(x => x.UsedAtUtc).HasColumnName("used_at_utc");
                e.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
                e.Property(x => x.Flagged).HasDefaultValue(false).HasColumnName("flagged");
                e.HasIndex(x => new { x.CodeId, x.Status }).HasDatabaseName("ix_promo_code_redemptions_code_status");
                e.HasIndex(x => x.EmailKey).HasDatabaseName("ix_promo_code_redemptions_email_key");
                e.HasIndex(x => x.AddressKey).HasDatabaseName("ix_promo_code_redemptions_address_key");
                // Une seule utilisation vivante (réservée ou payée) par commande : filet de la base.
                e.HasIndex(x => x.OrderId).IsUnique().HasFilter("status <> 'released'").HasDatabaseName("ux_promo_code_redemptions_order_live");
                // Un code utilisé ne se supprime pas (l'API refuse) ; une commande supprimée (test) emporte son utilisation.
                e.HasOne<PromoCodeRow>().WithMany().HasForeignKey(x => x.CodeId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_promo_code_redemptions_code");
                e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_promo_code_redemptions_order");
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
