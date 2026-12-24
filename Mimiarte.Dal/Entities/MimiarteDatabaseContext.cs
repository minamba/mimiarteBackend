using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    public partial class MimiarteDatabaseContext : DbContext
    {
        public MimiarteDatabaseContext(DbContextOptions<MimiarteDatabaseContext> options)
            : base(options)
        {
        }

        public virtual DbSet<Collection> Collections { get; set; }
        public virtual DbSet<Theme> Themes { get; set; }
        public virtual DbSet<HomeImage> HomeImages { get; set; }
        public virtual DbSet<Artwork> Artworks { get; set; }
        public virtual DbSet<Customer> Customers { get; set; }
        public virtual DbSet<CustomerConsent> CustomerConsents { get; set; }
        public virtual DbSet<CustomerAddress> CustomerAddresses { get; set; }
        public virtual DbSet<PrintCost> PrintCosts { get; set; }
        public virtual DbSet<PriceImport> PriceImports { get; set; }
        public virtual DbSet<AiGenerationJob> AiGenerationJobs { get; set; }
        public virtual DbSet<FiscalProfile> FiscalProfiles { get; set; }
        public virtual DbSet<SiteMode> SiteModes { get; set; }
        public virtual DbSet<MarketProfile> MarketProfiles { get; set; }
        public virtual DbSet<Order> Orders { get; set; }
        public virtual DbSet<OrderItem> OrderItems { get; set; }
        public virtual DbSet<OrderEvent> OrderEvents { get; set; }
        public virtual DbSet<OrderWebhookEvent> OrderWebhookEvents { get; set; }
        public virtual DbSet<AnalyticsHit> AnalyticsHits { get; set; }
        public virtual DbSet<AnalyticsSalt> AnalyticsSalts { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // PostgreSQL : tables et colonnes en snake_case.

            // Mesure d'audience maison (sans cookie ni IP) : pages vues et événements.
            modelBuilder.Entity<AnalyticsHit>(entity =>
            {
                entity.ToTable("analytics_hits");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.OccurredAt).HasColumnName("occurred_at");
                entity.Property(e => e.Day).HasColumnName("day");
                entity.Property(e => e.Kind).HasMaxLength(10).IsRequired().HasColumnName("kind");
                entity.Property(e => e.Name).HasMaxLength(40).HasColumnName("name");
                entity.Property(e => e.Path).HasMaxLength(300).IsRequired().HasColumnName("path");
                entity.Property(e => e.ArtworkSlug).HasMaxLength(160).HasColumnName("artwork_slug");
                entity.Property(e => e.ExhibitionSlug).HasMaxLength(160).HasColumnName("exhibition_slug");
                entity.Property(e => e.Channel).HasMaxLength(40).IsRequired().HasColumnName("channel");
                entity.Property(e => e.ReferrerDomain).HasMaxLength(120).HasColumnName("referrer_domain");
                entity.Property(e => e.UtmSource).HasMaxLength(100).HasColumnName("utm_source");
                entity.Property(e => e.UtmMedium).HasMaxLength(100).HasColumnName("utm_medium");
                entity.Property(e => e.UtmCampaign).HasMaxLength(150).HasColumnName("utm_campaign");
                entity.Property(e => e.Country).HasMaxLength(5).HasColumnName("country");
                entity.Property(e => e.Device).HasMaxLength(20).HasColumnName("device");
                entity.Property(e => e.Language).HasMaxLength(10).HasColumnName("language");
                entity.Property(e => e.VisitorHash).HasMaxLength(64).IsRequired().HasColumnName("visitor_hash");
                entity.Property(e => e.SessionId).HasColumnName("session_id");
                entity.Property(e => e.Value).HasPrecision(12, 2).HasColumnName("value");

                entity.HasIndex(e => e.OccurredAt);
                entity.HasIndex(e => new { e.Day, e.Kind });
            });

            modelBuilder.Entity<AnalyticsSalt>(entity =>
            {
                entity.ToTable("analytics_salts");
                entity.HasKey(e => e.Day);

                entity.Property(e => e.Day).HasColumnName("day");
                entity.Property(e => e.Salt).IsRequired().HasColumnName("salt");
            });

            modelBuilder.Entity<Collection>(entity =>
            {
                entity.ToTable("collections");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Slug).HasMaxLength(120).IsRequired().HasColumnName("slug");
                entity.Property(e => e.Name).HasMaxLength(120).IsRequired().HasColumnName("name");
                entity.Property(e => e.Description).HasMaxLength(1000).HasColumnName("description");
                entity.Property(e => e.SortOrder).HasDefaultValue(0).HasColumnName("sort_order");
                entity.Property(e => e.CoverImagePath).HasMaxLength(500).HasColumnName("cover_image_path");
                entity.Property(e => e.CoverAlt).HasMaxLength(300).HasColumnName("cover_alt");
                entity.Property(e => e.CoverFraming).HasMaxLength(500).HasColumnName("cover_framing");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.IsShowcase).HasDefaultValue(false).HasColumnName("is_showcase");
                // Valeur par défaut TRUE posée par la migration (collections existantes en ligne) ; pas de HasDefaultValue ici,
                // sinon EF n'enverrait jamais « false » à l'insertion.
                entity.Property(e => e.IsPublished).HasColumnName("is_published");

                entity.HasIndex(e => e.Slug).IsUnique();

                // Collections de démarrage (celles affichées sur la maquette d'accueil).
                entity.HasData(
                    new Collection { Id = 1, Slug = "abstrait", Name = "Abstrait", SortOrder = 1 },
                    new Collection { Id = 2, Slug = "portraits", Name = "Portraits", SortOrder = 2 },
                    new Collection { Id = 3, Slug = "nature", Name = "Nature", SortOrder = 3 },
                    new Collection { Id = 4, Slug = "urbain", Name = "Urbain", SortOrder = 4 },
                    new Collection { Id = 5, Slug = "minimaliste", Name = "Minimaliste", SortOrder = 5 },
                    new Collection { Id = 6, Slug = "colore", Name = "Coloré", SortOrder = 6 },
                    new Collection { Id = 7, Slug = "horizons", Name = "Horizons", SortOrder = 7 }
                );
            });

            modelBuilder.Entity<Artwork>(entity =>
            {
                entity.ToTable("artworks");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.CollectionId).IsRequired().HasColumnName("collection_id");
                entity.Property(e => e.Slug).HasMaxLength(180).IsRequired().HasColumnName("slug");
                entity.Property(e => e.Title).HasMaxLength(150).IsRequired().HasColumnName("title");
                entity.Property(e => e.Description).HasMaxLength(2000).HasColumnName("description");
                entity.Property(e => e.Technique).HasMaxLength(200).HasColumnName("technique");
                entity.Property(e => e.Price).HasPrecision(10, 2).HasColumnName("price");
                entity.Property(e => e.IsPublished).HasDefaultValue(false).HasColumnName("is_published");
                entity.Property(e => e.SortOrder).HasDefaultValue(0).HasColumnName("sort_order");
                entity.Property(e => e.ImagePath).HasMaxLength(500).HasColumnName("image_path");
                entity.Property(e => e.ImageAlt).HasMaxLength(300).HasColumnName("image_alt");
                entity.Property(e => e.ImageFraming).HasMaxLength(500).HasColumnName("image_framing");
                entity.Property(e => e.ImageWidth).HasColumnName("image_width");
                entity.Property(e => e.ImageHeight).HasColumnName("image_height");
                entity.Property(e => e.PrintFilePath).HasMaxLength(500).HasColumnName("print_file_path");
                entity.Property(e => e.PrintWidth).HasColumnName("print_width");
                entity.Property(e => e.PrintHeight).HasColumnName("print_height");
                entity.Property(e => e.PrintBytes).HasColumnName("print_bytes");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.Property(e => e.PublishedAt).HasColumnName("published_at");
                entity.Property(e => e.IsFeatured).HasDefaultValue(false).HasColumnName("is_featured");
                entity.Property(e => e.IsHonored).HasDefaultValue(false).HasColumnName("is_honored");

                entity.HasIndex(e => e.Slug).IsUnique();
                entity.HasIndex(e => new { e.CollectionId, e.SortOrder });

                // Une collection qui contient des œuvres ne peut pas être supprimée par erreur.
                entity.HasOne(e => e.Collection)
                    .WithMany(c => c.Artworks)
                    .HasForeignKey(e => e.CollectionId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("fk_artworks_collection");
            });

            modelBuilder.Entity<HomeImage>(entity =>
            {
                entity.ToTable("home_images");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Key).HasMaxLength(50).IsRequired().HasColumnName("key");
                entity.Property(e => e.ImagePath).HasMaxLength(500).HasColumnName("image_path");
                entity.Property(e => e.AltText).HasMaxLength(300).HasColumnName("alt_text");
                entity.Property(e => e.Framing).HasMaxLength(500).HasColumnName("framing");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                entity.HasIndex(e => e.Key).IsUnique();
            });

            modelBuilder.Entity<Customer>(entity =>
            {
                entity.ToTable("customers");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).HasMaxLength(450).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.Email).HasMaxLength(256).IsRequired().HasColumnName("email");
                entity.Property(e => e.EmailConfirmed).HasDefaultValue(false).HasColumnName("email_confirmed");
                entity.Property(e => e.FirstName).HasMaxLength(100).HasColumnName("first_name");
                entity.Property(e => e.LastName).HasMaxLength(100).HasColumnName("last_name");
                entity.Property(e => e.Phone).HasMaxLength(30).HasColumnName("phone");
                entity.Property(e => e.ResidenceCountry).HasMaxLength(2).HasColumnName("residence_country");
                // Adresses : table customer_addresses (migration AddCustomerAddresses).
                // Pas de valeur par défaut dans le modèle (EF n'enverrait jamais « false ») ; la colonne vaut true par défaut en base.
                entity.Property(e => e.BillingSameAsShipping).HasColumnName("billing_same_as_shipping");
                entity.Property(e => e.OffersEmail).HasDefaultValue(false).HasColumnName("offers_email");
                entity.Property(e => e.OffersEmailUpdatedAt).HasColumnName("offers_email_updated_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.Property(e => e.LastSeenAt).HasColumnName("last_seen_at");

                entity.HasIndex(e => e.UserId).IsUnique();
                entity.HasIndex(e => e.Email);
            });

            // Carnet d'adresses : livraison (plusieurs, une seule favorite) et facturation (une seule).
            modelBuilder.Entity<CustomerAddress>(entity =>
            {
                entity.ToTable("customer_addresses");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.CustomerId).HasColumnName("customer_id");
                entity.Property(e => e.Kind).HasMaxLength(20).IsRequired().HasColumnName("kind");
                entity.Property(e => e.Label).HasMaxLength(40).HasColumnName("label");
                entity.Property(e => e.FirstName).HasMaxLength(100).HasColumnName("first_name");
                entity.Property(e => e.LastName).HasMaxLength(100).HasColumnName("last_name");
                entity.Property(e => e.Company).HasMaxLength(100).HasColumnName("company");
                entity.Property(e => e.Line1).HasMaxLength(200).IsRequired().HasColumnName("line1");
                entity.Property(e => e.Line2).HasMaxLength(200).HasColumnName("line2");
                entity.Property(e => e.PostalCode).HasMaxLength(20).IsRequired().HasColumnName("postal_code");
                entity.Property(e => e.City).HasMaxLength(100).IsRequired().HasColumnName("city");
                entity.Property(e => e.Country).HasMaxLength(2).IsRequired().HasColumnName("country");
                entity.Property(e => e.Phone).HasMaxLength(30).HasColumnName("phone");
                entity.Property(e => e.IsDefault).HasColumnName("is_default");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                entity.HasIndex(e => new { e.CustomerId, e.Kind });
                // Une seule adresse de livraison favorite par client…
                entity.HasIndex(e => e.CustomerId, "ux_customer_addresses_default_shipping").IsUnique()
                    .HasFilter("kind = 'livraison' AND is_default");
                // … et une seule adresse de facturation.
                entity.HasIndex(e => e.CustomerId, "ux_customer_addresses_billing").IsUnique()
                    .HasFilter("kind = 'facturation'");

                entity.HasOne(e => e.Customer)
                    .WithMany(c => c.Addresses)
                    .HasForeignKey(e => e.CustomerId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_customer_addresses_customer");
            });

            modelBuilder.Entity<CustomerConsent>(entity =>
            {
                entity.ToTable("customer_consents");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.CustomerId).HasColumnName("customer_id");
                entity.Property(e => e.Type).HasMaxLength(40).IsRequired().HasColumnName("type");
                entity.Property(e => e.Granted).HasColumnName("granted");
                entity.Property(e => e.Source).HasMaxLength(40).IsRequired().HasColumnName("source");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");

                entity.HasIndex(e => new { e.CustomerId, e.CreatedAt });

                entity.HasOne(e => e.Customer)
                    .WithMany(c => c.Consents)
                    .HasForeignKey(e => e.CustomerId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_customer_consents_customer");
            });

            modelBuilder.Entity<PrintCost>(entity =>
            {
                entity.ToTable("print_costs");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Provider).HasMaxLength(40).IsRequired().HasColumnName("provider");
                entity.Property(e => e.Support).HasMaxLength(40).IsRequired().HasColumnName("support");
                entity.Property(e => e.Size).HasMaxLength(20).IsRequired().HasColumnName("size");
                entity.Property(e => e.Framed).HasColumnName("framed");
                entity.Property(e => e.CostCents).HasColumnName("cost_cents");
                entity.Property(e => e.ShippingCents).HasColumnName("shipping_cents");
                entity.Property(e => e.MatCents).HasDefaultValue(0).HasColumnName("mat_cents");
                entity.Property(e => e.Source).HasMaxLength(20).IsRequired().HasColumnName("source");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                entity.HasIndex(e => new { e.Provider, e.Support, e.Size, e.Framed }).IsUnique();
            });

            modelBuilder.Entity<MarketProfile>(entity =>
            {
                entity.ToTable("market_profiles");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.PaperAnchor).HasPrecision(10, 2).HasColumnName("paper_anchor");
                entity.Property(e => e.CanvasAnchor).HasPrecision(10, 2).HasColumnName("canvas_anchor");
                entity.Property(e => e.ChangedAt).HasColumnName("changed_at");
                entity.Property(e => e.ChangedBy).HasMaxLength(200).HasColumnName("changed_by");
            });

            modelBuilder.Entity<SiteMode>(entity =>
            {
                entity.ToTable("site_modes");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Mode).HasMaxLength(20).IsRequired().HasColumnName("mode");
                entity.Property(e => e.Message).HasMaxLength(500).HasColumnName("message");
                entity.Property(e => e.ReopenAt).HasColumnName("reopen_at");
                entity.Property(e => e.ChangedAt).HasColumnName("changed_at");
                entity.Property(e => e.ChangedBy).HasMaxLength(200).HasColumnName("changed_by");
                entity.Property(e => e.WaitingRoomEnabled).HasDefaultValue(false).HasColumnName("waiting_room_enabled");
                entity.Property(e => e.WaitingRoomCapacity).HasDefaultValue(300).HasColumnName("waiting_room_capacity");
            });

            modelBuilder.Entity<FiscalProfile>(entity =>
            {
                entity.ToTable("fiscal_profiles");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
                entity.Property(e => e.VatFranchise).HasColumnName("vat_franchise");
                entity.Property(e => e.SocialContributionRate).HasPrecision(5, 4).HasColumnName("social_contribution_rate");
                entity.Property(e => e.ChangedAt).HasColumnName("changed_at");
                entity.Property(e => e.ChangedBy).HasMaxLength(200).HasColumnName("changed_by");
            });

            modelBuilder.Entity<PriceImport>(entity =>
            {
                entity.ToTable("price_imports");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Provider).HasMaxLength(40).IsRequired().HasColumnName("provider");
                entity.Property(e => e.Trigger).HasMaxLength(20).IsRequired().HasColumnName("trigger");
                entity.Property(e => e.StartedAt).HasColumnName("started_at");
                entity.Property(e => e.FinishedAt).HasColumnName("finished_at");
                entity.Property(e => e.Success).HasColumnName("success");
                entity.Property(e => e.Added).HasColumnName("added");
                entity.Property(e => e.Updated).HasColumnName("updated");
                entity.Property(e => e.Message).HasMaxLength(500).HasColumnName("message");

                entity.HasIndex(e => new { e.Provider, e.StartedAt });
            });

            modelBuilder.Entity<AiGenerationJob>(entity =>
            {
                entity.ToTable("ai_generation_jobs");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.CollectionId).HasColumnName("collection_id");
                entity.Property(e => e.ThemeId).HasColumnName("theme_id");
                entity.Property(e => e.TargetArtworkId).HasColumnName("target_artwork_id");
                entity.Property(e => e.Count).HasColumnName("count");
                entity.Property(e => e.AspectRatio).HasMaxLength(10).HasColumnName("aspect_ratio");
                entity.Property(e => e.ImageModel).HasMaxLength(60).IsRequired().HasColumnName("image_model");
                entity.Property(e => e.Upscale).HasColumnName("upscale");
                entity.Property(e => e.Instructions).HasMaxLength(2000).HasColumnName("instructions");
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
                entity.Property(e => e.Step).HasMaxLength(200).HasColumnName("step");
                entity.Property(e => e.CreatedBy).HasMaxLength(256).HasColumnName("created_by");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.StartedAt).HasColumnName("started_at");
                entity.Property(e => e.FinishedAt).HasColumnName("finished_at");
                entity.Property(e => e.Credits).HasPrecision(10, 2).HasColumnName("credits");
                entity.Property(e => e.ClaudeCostUsd).HasPrecision(10, 4).HasColumnName("claude_cost_usd");
                entity.Property(e => e.Error).HasMaxLength(1000).HasColumnName("error");
                entity.Property(e => e.ItemsJson).HasColumnType("text").HasColumnName("items_json");

                entity.HasIndex(e => e.CreatedAt);
                entity.HasIndex(e => e.Status);
            });

            modelBuilder.Entity<Theme>(entity =>
            {
                entity.ToTable("themes");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.CollectionId).IsRequired().HasColumnName("collection_id");
                entity.Property(e => e.Name).HasMaxLength(150).IsRequired().HasColumnName("name");
                entity.Property(e => e.Slug).HasMaxLength(160).IsRequired().HasColumnName("slug");
                entity.Property(e => e.Description).HasMaxLength(2000).HasColumnName("description");
                entity.Property(e => e.StylePrompt).HasMaxLength(4000).HasColumnName("style_prompt");
                entity.Property(e => e.Palette).HasMaxLength(500).HasColumnName("palette");
                entity.Property(e => e.Technique).HasMaxLength(200).HasColumnName("technique");
                entity.Property(e => e.AvoidPrompt).HasMaxLength(2000).HasColumnName("avoid_prompt");
                entity.Property(e => e.Directives).HasMaxLength(4000).HasColumnName("directives");
                entity.Property(e => e.ArtworkCount).HasDefaultValue(12).HasColumnName("artwork_count");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                entity.HasIndex(e => e.Slug).IsUnique();

                // Supprimer une collection qui a encore des thèmes est interdit.
                entity.HasOne(e => e.Collection)
                    .WithMany(c => c.Themes)
                    .HasForeignKey(e => e.CollectionId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            OnOrdersCreating(modelBuilder);
            OnEmailsCreating(modelBuilder);   // Admin · E-mails (MimiarteDatabaseContext.Emails.cs)
            OnReviewsCreating(modelBuilder);  // Avis clients (MimiarteDatabaseContext.Reviews.cs)
            OnTranslationsCreating(modelBuilder);   // Traductions des contenus (MimiarteDatabaseContext.Translations.cs)
            OnExhibitionsCreating(modelBuilder);    // Expositions virtuelles (MimiarteDatabaseContext.Exhibitions.cs)
            OnSocialCreating(modelBuilder);         // Réseaux sociaux (MimiarteDatabaseContext.Social.cs)
            OnPromotionsCreating(modelBuilder);     // Promotions (MimiarteDatabaseContext.Promotions.cs)
            OnAmbienceCreating(modelBuilder);       // Sons d'ambiance (MimiarteDatabaseContext.Ambience.cs)
            OnShippingCreating(modelBuilder);       // Livraison par pays (MimiarteDatabaseContext.Shipping.cs)
            OnPriceLadderCreating(modelBuilder);    // Grille de prix par format (MimiarteDatabaseContext.PriceLadder.cs)
        }

        // Commandes : tables orders, order_items, order_events, order_webhook_events.
        private static void OnOrdersCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Order>(entity =>
            {
                entity.ToTable("orders");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Number).HasMaxLength(20).IsRequired().HasColumnName("number");
                entity.Property(e => e.CustomerId).HasColumnName("customer_id");
                entity.Property(e => e.UserId).HasMaxLength(450).HasColumnName("user_id");
                entity.Property(e => e.Email).HasMaxLength(256).IsRequired().HasColumnName("email");
                entity.Property(e => e.FirstName).HasMaxLength(100).IsRequired().HasColumnName("first_name");
                entity.Property(e => e.LastName).HasMaxLength(100).IsRequired().HasColumnName("last_name");
                entity.Property(e => e.Phone).HasMaxLength(30).HasColumnName("phone");
                entity.Property(e => e.AddressLine1).HasMaxLength(200).IsRequired().HasColumnName("address_line1");
                entity.Property(e => e.AddressLine2).HasMaxLength(200).HasColumnName("address_line2");
                entity.Property(e => e.PostalCode).HasMaxLength(20).IsRequired().HasColumnName("postal_code");
                entity.Property(e => e.City).HasMaxLength(100).IsRequired().HasColumnName("city");
                entity.Property(e => e.Country).HasMaxLength(2).IsRequired().HasColumnName("country");
                entity.Property(e => e.ShippingFirstName).HasMaxLength(100).HasColumnName("shipping_first_name");
                entity.Property(e => e.ShippingLastName).HasMaxLength(100).HasColumnName("shipping_last_name");
                entity.Property(e => e.ShippingCompany).HasMaxLength(100).HasColumnName("shipping_company");
                // Adresse de facturation copiée dans la commande (facture).
                entity.Property(e => e.BillingFirstName).HasMaxLength(100).HasColumnName("billing_first_name");
                entity.Property(e => e.BillingLastName).HasMaxLength(100).HasColumnName("billing_last_name");
                entity.Property(e => e.BillingCompany).HasMaxLength(100).HasColumnName("billing_company");
                entity.Property(e => e.BillingAddressLine1).HasMaxLength(200).HasColumnName("billing_address_line1");
                entity.Property(e => e.BillingAddressLine2).HasMaxLength(200).HasColumnName("billing_address_line2");
                entity.Property(e => e.BillingPostalCode).HasMaxLength(20).HasColumnName("billing_postal_code");
                entity.Property(e => e.BillingCity).HasMaxLength(100).HasColumnName("billing_city");
                entity.Property(e => e.BillingCountry).HasMaxLength(2).HasColumnName("billing_country");
                entity.Property(e => e.SubtotalCents).HasColumnName("subtotal_cents");
                entity.Property(e => e.ShippingCents).HasColumnName("shipping_cents");
                entity.Property(e => e.TotalCents).HasColumnName("total_cents");
                entity.Property(e => e.Currency).HasMaxLength(3).IsRequired().HasColumnName("currency");
                entity.Property(e => e.VatFranchise).HasColumnName("vat_franchise");
                entity.Property(e => e.OffersOptOut).HasDefaultValue(false).HasColumnName("offers_opt_out");
                entity.Property(e => e.Status).HasMaxLength(30).IsRequired().HasColumnName("status");
                entity.Property(e => e.TrackingToken).HasMaxLength(64).IsRequired().HasColumnName("tracking_token");
                entity.Property(e => e.PaymentMode).HasMaxLength(10).IsRequired().HasColumnName("payment_mode");
                entity.Property(e => e.StripeSessionId).HasMaxLength(255).HasColumnName("stripe_session_id");
                entity.Property(e => e.StripePaymentIntentId).HasMaxLength(255).HasColumnName("stripe_payment_intent_id");
                entity.Property(e => e.Provider).HasMaxLength(40).HasColumnName("provider");
                entity.Property(e => e.ProviderOrderId).HasMaxLength(100).HasColumnName("provider_order_id");
                entity.Property(e => e.ProviderStatus).HasMaxLength(60).HasColumnName("provider_status");
                entity.Property(e => e.Carrier).HasMaxLength(100).HasColumnName("carrier");
                entity.Property(e => e.TrackingNumber).HasMaxLength(100).HasColumnName("tracking_number");
                entity.Property(e => e.TrackingUrl).HasMaxLength(500).HasColumnName("tracking_url");
                entity.Property(e => e.Language).HasMaxLength(5).IsRequired().HasDefaultValue("fr").HasColumnName("language");
                entity.Property(e => e.CarrierStatus).HasMaxLength(200).HasColumnName("carrier_status");
                entity.Property(e => e.CarrierCheckedAt).HasColumnName("carrier_checked_at");
                entity.Property(e => e.AutoUpdateLocked).HasDefaultValue(false).HasColumnName("auto_update_locked");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.PaidAt).HasColumnName("paid_at");
                entity.Property(e => e.SubmittedAt).HasColumnName("submitted_at");
                entity.Property(e => e.ShippedAt).HasColumnName("shipped_at");
                entity.Property(e => e.DeliveredAt).HasColumnName("delivered_at");
                entity.Property(e => e.CancelledAt).HasColumnName("cancelled_at");
                entity.Property(e => e.RefundedAt).HasColumnName("refunded_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.Property(e => e.LastSyncAt).HasColumnName("last_sync_at");
                entity.Property(e => e.InternalNote).HasMaxLength(2000).HasColumnName("internal_note");
                entity.Property(e => e.Attention).HasMaxLength(1000).HasColumnName("attention");
                // Code promo (migration AddPromoCodes : colonnes NULLABLES ; email_key rattrapé pour les commandes existantes).
                entity.Property(e => e.PromoCodeId).HasColumnName("promo_code_id");
                entity.Property(e => e.PromoCode).HasMaxLength(30).HasColumnName("promo_code");
                entity.Property(e => e.PromoCodeDiscountCents).HasColumnName("promo_code_discount_cents");
                entity.Property(e => e.EmailKey).HasMaxLength(256).HasColumnName("email_key");

                entity.HasIndex(e => e.Number).IsUnique();
                entity.HasIndex(e => e.TrackingToken).IsUnique();
                entity.HasIndex(e => e.StripeSessionId);
                entity.HasIndex(e => new { e.Provider, e.ProviderOrderId });
                entity.HasIndex(e => e.CustomerId);
                entity.HasIndex(e => e.UserId);
                entity.HasIndex(e => e.Email);
                entity.HasIndex(e => new { e.Status, e.CreatedAt });
                entity.HasIndex(e => e.EmailKey).HasDatabaseName("ix_orders_email_key");
                entity.HasIndex(e => e.PromoCodeId).HasDatabaseName("ix_orders_promo_code_id");

                // Un client supprimé ne supprime pas ses commandes (obligation comptable).
                entity.HasOne(e => e.Customer)
                    .WithMany()
                    .HasForeignKey(e => e.CustomerId)
                    .OnDelete(DeleteBehavior.SetNull)
                    .HasConstraintName("fk_orders_customer");
            });

            modelBuilder.Entity<OrderItem>(entity =>
            {
                entity.ToTable("order_items");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.OrderId).HasColumnName("order_id");
                entity.Property(e => e.ArtworkId).HasColumnName("artwork_id");
                entity.Property(e => e.ArtworkSlug).HasMaxLength(180).IsRequired().HasColumnName("artwork_slug");
                entity.Property(e => e.ArtworkTitle).HasMaxLength(150).IsRequired().HasColumnName("artwork_title");
                entity.Property(e => e.ArtworkImage).HasMaxLength(500).HasColumnName("artwork_image");
                entity.Property(e => e.CollectionName).HasMaxLength(120).HasColumnName("collection_name");
                entity.Property(e => e.Support).HasMaxLength(40).IsRequired().HasColumnName("support");
                entity.Property(e => e.Size).HasMaxLength(20).IsRequired().HasColumnName("size");
                entity.Property(e => e.Frame).HasMaxLength(40).IsRequired().HasColumnName("frame");
                entity.Property(e => e.Mat).HasMaxLength(40).HasColumnName("mat");
                entity.Property(e => e.SizeLabel).HasMaxLength(40).IsRequired().HasColumnName("size_label");
                entity.Property(e => e.FinishLabel).HasMaxLength(200).IsRequired().HasColumnName("finish_label");
                entity.Property(e => e.Quantity).HasColumnName("quantity");
                entity.Property(e => e.UnitPriceCents).HasColumnName("unit_price_cents");
                entity.Property(e => e.EstimatedCostCents).HasColumnName("estimated_cost_cents");
                // Offre appliquée (migration AddPromotionsFinitions : 4 colonnes NULLABLES, lignes existantes inchangées).
                entity.Property(e => e.PromoOfferId).HasColumnName("promo_offer_id");
                entity.Property(e => e.PromoName).HasMaxLength(120).HasColumnName("promo_name");
                entity.Property(e => e.PromoMention).HasMaxLength(60).HasColumnName("promo_mention");
                entity.Property(e => e.PromoDiscountCents).HasColumnName("promo_discount_cents");
                entity.Property(e => e.CodeDiscountCents).HasColumnName("code_discount_cents");   // AddPromoCodes, NULLABLE

                entity.HasIndex(e => e.OrderId);
                entity.HasIndex(e => e.ArtworkId);

                entity.HasOne(e => e.Order)
                    .WithMany(o => o.Items)
                    .HasForeignKey(e => e.OrderId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_order_items_order");
            });

            modelBuilder.Entity<OrderEvent>(entity =>
            {
                entity.ToTable("order_events");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.OrderId).HasColumnName("order_id");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.Status).HasMaxLength(30).HasColumnName("status");
                entity.Property(e => e.Message).HasMaxLength(2000).IsRequired().HasColumnName("message");
                entity.Property(e => e.Author).HasMaxLength(256).IsRequired().HasColumnName("author");

                entity.HasIndex(e => new { e.OrderId, e.CreatedAt });

                entity.HasOne(e => e.Order)
                    .WithMany(o => o.Events)
                    .HasForeignKey(e => e.OrderId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_order_events_order");
            });

            modelBuilder.Entity<OrderWebhookEvent>(entity =>
            {
                entity.ToTable("order_webhook_events");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Source).HasMaxLength(40).IsRequired().HasColumnName("source");
                entity.Property(e => e.EventId).HasMaxLength(255).IsRequired().HasColumnName("event_id");
                entity.Property(e => e.Type).HasMaxLength(100).HasColumnName("type");
                entity.Property(e => e.ReceivedAt).HasColumnName("received_at");

                entity.HasIndex(e => new { e.Source, e.EventId }).IsUnique();
            });
        }
    }
}
