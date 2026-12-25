using Mimiarte.Api.Services.Seo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi.Models;
using OpenIddict.Validation.AspNetCore;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Builders.impl;
using Mimiarte.Api.Mapper;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Services.Ai;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Pricing;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Dal.Entities;
using Mimiarte.Dal.Repositories;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Domain.Services.impl;
using Mimiarte.Services.Marketing;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// Groupes Telegram de l'équipe (section « Telegram ») : Mail, Users, Orders, Reviews, Alerts. Toute ERREUR journalisée
// part aussi dans Alerts (une fois par heure et par type), sans jamais bloquer ni casser le site.
builder.Services.Configure<Mimiarte.Telegram.TelegramOptions>(builder.Configuration.GetSection(Mimiarte.Telegram.TelegramOptions.SectionName));
builder.Services.AddSingleton<Mimiarte.Telegram.TelegramNotifier>();
builder.Services.AddSingleton<Mimiarte.Telegram.ITelegramNotifier>(sp => sp.GetRequiredService<Mimiarte.Telegram.TelegramNotifier>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<Mimiarte.Telegram.TelegramNotifier>());
builder.Services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(sp => new Mimiarte.Telegram.TelegramErrorLoggerProvider(sp, "API"));

// Messages des réponses (« message ») traduits dans la langue du visiteur (Shared/Locales).
builder.Services.AddControllers(o => o.Filters.Add<Mimiarte.Api.Utils.LocalizedMessageFilter>());
builder.Services.AddEndpointsApiExplorer();

// CORS : en dev, front React sur localhost:3000 / 3001 (appsettings.Development.json).
// En prod, front et API sont sur la même origine : aucune origine supplémentaire.
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
    options.AddPolicy("AllowFront", policy =>
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

// Swagger — Swashbuckle et Annotations doivent avoir la même version
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "Mimiarte API", Version = "v1" });
    c.EnableAnnotations();

    // Bouton « Authorize » : coller un jeton d'accès émis par Mimiarte.IdentityServer
    var scheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
    };
    c.AddSecurityDefinition("Bearer", scheme);
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = Array.Empty<string>() });
});

// Authentification : jetons d'accès émis par Mimiarte.IdentityServer (OpenIddict).
// L'Api récupère les clés publiques via la découverte OIDC de l'émetteur et vérifie
// la signature, l'émetteur, l'audience « mimiarte-api » et l'expiration.
var authIssuer = builder.Configuration["Auth:Issuer"]
    ?? throw new InvalidOperationException("Auth:Issuer manquant (URL de Mimiarte.IdentityServer).");

builder.Services.AddOpenIddict()
    .AddValidation(options =>
    {
        options.SetIssuer(new Uri(authIssuer));
        options.AddAudiences(builder.Configuration["Auth:Audience"] ?? "mimiarte-api");
        options.UseSystemNetHttp();
        options.UseAspNetCore();
    });

builder.Services.AddAuthentication(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
builder.Services.AddAuthorization();

// Droits fins de l'admin ([RequirePermission]) et bannissements, lus dans les tables du serveur d'identité.
builder.Services.AddMemoryCache();
builder.Services.AddScoped<Mimiarte.Api.Security.IAdminAccessReader, Mimiarte.Api.Security.AdminAccessReader>();

// API Conversions de Meta (section « MetaCapi ») : coupée par défaut, rien ne part sans réglage, jeton et consentement.
builder.Services.AddMetaCapi(builder.Configuration);

// Database (PostgreSQL)
// La chaîne vient de appsettings / user-secrets ; si DB_PASSWORD est défini (VPS),
// il remplace le mot de passe, pour ne jamais l'écrire dans un fichier versionné.
var connectionBuilder = new NpgsqlConnectionStringBuilder(
    builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection manquante."));
var dbPassword = builder.Configuration["DB_PASSWORD"];
if (!string.IsNullOrEmpty(dbPassword))
    connectionBuilder.Password = dbPassword;

// EF Core 9 refuse d'appliquer QUELQUE migration que ce soit si le modèle contient un changement pas encore migré
// (PendingModelChangesWarning) : une seule table en cours d'écriture bloquait alors toutes les autres.
// Les migrations prêtes s'appliquent désormais ; l'écart reste signalé dans le journal.
builder.Services.AddDbContext<MimiarteDatabaseContext>(options =>
    options.UseNpgsql(connectionBuilder.ConnectionString)
        .ConfigureWarnings(w => w.Log(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

// AutoMapper — syntaxe obligatoire pour AutoMapper 16.x
builder.Services.AddAutoMapper(cfg => cfg.AddProfile<MapperProfile>());

// Injections
builder.Services.AddScoped<ICollectionRepository, CollectionRepository>();
builder.Services.AddScoped<ICollectionService, CollectionService>();
builder.Services.AddScoped<ICollectionViewModelBuilder, CollectionViewModelBuilder>();

builder.Services.AddScoped<IThemeRepository, ThemeRepository>();
builder.Services.AddScoped<IThemeService, ThemeService>();
builder.Services.AddScoped<IThemeViewModelBuilder, ThemeViewModelBuilder>();

builder.Services.AddScoped<IArtworkRepository, ArtworkRepository>();
builder.Services.AddScoped<IBestSellerRepository, BestSellerRepository>();

// Traduction automatique des œuvres et collections (fr → en, de, es, it, ar, zh) par Claude, en arrière-plan.
builder.Services.AddScoped<Mimiarte.Domain.Translations.IContentTranslationRepository, Mimiarte.Dal.Repositories.ContentTranslationRepository>();
builder.Services.AddScoped<Mimiarte.Api.Services.Translations.ContentTranslator>();
builder.Services.AddScoped<Mimiarte.Api.Services.Translations.TranslationService>();
builder.Services.AddSingleton<Mimiarte.Api.Services.Translations.TranslationQueue>();
builder.Services.AddHostedService<Mimiarte.Api.Services.Translations.TranslationWorker>();
builder.Services.AddScoped<IArtworkService, ArtworkService>();
builder.Services.AddScoped<IArtworkViewModelBuilder, ArtworkViewModelBuilder>();

builder.Services.AddScoped<IHomeImageRepository, HomeImageRepository>();
builder.Services.AddScoped<IHomeImageService, HomeImageService>();
builder.Services.AddScoped<IHomeViewModelBuilder, HomeViewModelBuilder>();

builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IAccountViewModelBuilder, AccountViewModelBuilder>();
// Carnet d'adresses (espace client, admin, paiement) et trace des modifications de fiche par l'équipe.
builder.Services.AddScoped<Mimiarte.Api.Services.Customers.CustomerAddressService>();
builder.Services.AddScoped<Mimiarte.Api.Services.Customers.ICustomerAuditLog, Mimiarte.Api.Services.Customers.CustomerAuditLog>();

builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.AddSingleton<Mimiarte.Api.Services.Media.IArtworkThumbnails, Mimiarte.Api.Services.Media.ArtworkThumbnails>();
builder.Services.AddScoped<Mimiarte.Api.Services.Media.ThumbnailBackfill>();

// Fichiers d'impression HD (stockage privé) et liens temporaires signés pour le fournisseur.
builder.Services.AddScoped<IPrintFileStorage, PrintFileStorage>();
builder.Services.AddSingleton<IPrintFileLinkService, PrintFileLinkService>();
builder.Services.AddSingleton<ISignedPrintFileStore, SignedPrintFileStore>();   // fichiers signés P, M, G (sans migration)
builder.Services.AddScoped<SignedPrintFileService>();

// Création d'œuvres par IA (section « Ai ») : Claude écrit, kie.ai peint, traitement en arrière-plan.
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.Section));
builder.Services.AddHttpClient<KieClient>();
builder.Services.AddHttpClient<Mimiarte.Api.Services.Currency.ExchangeRateService>();
builder.Services.AddScoped<Mimiarte.Api.Services.Seo.SeoCatalog>();   // référencement naturel
builder.Services.AddScoped<Mimiarte.Api.Services.Seo.SeoPages>();   // taux BCE : prix indicatifs en devises
builder.Services.AddScoped<ClaudeArtworkWriter>();
builder.Services.AddScoped<AiUpscaler>();
builder.Services.AddScoped<AiPrintFileService>();
builder.Services.AddScoped<IAiGenerationRepository, AiGenerationRepository>();
builder.Services.AddSingleton<AiGenerationQueue>();
builder.Services.AddHostedService<AiGenerationWorker>();

// Fabrication et livraison : fournisseurs interchangeables (section « Fulfillment »).
// Ajouter un fournisseur = une classe IFulfillmentProvider enregistrée ici + sa correspondance de catalogue.
builder.Services.Configure<FulfillmentOptions>(builder.Configuration.GetSection(FulfillmentOptions.Section));
// Clé Printumo LIVE (Fulfillment:Printumo:LiveApiKey) : prise à la place de la clé sandbox SEULEMENT si Stripe est lui
// aussi en clés live. Sinon un paiement de test (carte 4242…) lancerait une vraie impression facturée.
builder.Services.PostConfigure<FulfillmentOptions>(o =>
{
    var stripeLive = (builder.Configuration[$"{Mimiarte.Api.Services.Orders.StripeOptions.Section}:SecretKey"] ?? string.Empty).Trim() is var k
        && (k.StartsWith("sk_live_", StringComparison.Ordinal) || k.StartsWith("rk_live_", StringComparison.Ordinal));
    PrintumoOptions.ApplyLiveKey(o.Printumo, stripeLive);
});
builder.Services.AddHttpClient<PrintumoFulfillmentProvider>();

// Suivi des colis chez le transporteur (section « Tracking ») : DHL, UPS, FedEx par leurs API officielles ;
// les autres transporteurs sont suivis par le lien de suivi (choix de l'utilisateur, 2026-12-16).
builder.Services.Configure<Mimiarte.Api.Services.Tracking.TrackingOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Tracking.TrackingOptions.SectionName));
builder.Services.AddHttpClient<Mimiarte.Api.Services.Tracking.DhlTracker>();
builder.Services.AddHttpClient<Mimiarte.Api.Services.Tracking.UpsTracker>();
builder.Services.AddHttpClient<Mimiarte.Api.Services.Tracking.FedExTracker>();
builder.Services.AddTransient<Mimiarte.Domain.Tracking.ICarrierTracker>(sp => sp.GetRequiredService<Mimiarte.Api.Services.Tracking.DhlTracker>());
builder.Services.AddTransient<Mimiarte.Domain.Tracking.ICarrierTracker>(sp => sp.GetRequiredService<Mimiarte.Api.Services.Tracking.UpsTracker>());
builder.Services.AddTransient<Mimiarte.Domain.Tracking.ICarrierTracker>(sp => sp.GetRequiredService<Mimiarte.Api.Services.Tracking.FedExTracker>());
builder.Services.AddTransient<Mimiarte.Api.Services.Tracking.ICarrierTrackingService, Mimiarte.Api.Services.Tracking.CarrierTrackingService>();
builder.Services.AddTransient<IFulfillmentProvider>(sp => sp.GetRequiredService<PrintumoFulfillmentProvider>());
builder.Services.AddTransient<IFulfillmentProvider, ManualFulfillmentProvider>();
builder.Services.AddScoped<IFulfillmentProviderResolver, FulfillmentProviderResolver>();
builder.Services.AddHttpClient<PrintumoPriceSource>();
builder.Services.AddTransient<IFulfillmentPriceSource>(sp => sp.GetRequiredService<PrintumoPriceSource>());

// Prix des options : grille de coûts fournisseur + règle de prix (section « Pricing »).
builder.Services.AddPricingOptions(builder.Configuration);   // marges R064 / R065 contrôlées au démarrage
builder.Services.AddScoped<IPrintCostRepository, PrintCostRepository>();
builder.Services.AddScoped<IFiscalProfileRepository, FiscalProfileRepository>();
builder.Services.AddScoped<ISiteModeRepository, SiteModeRepository>();
builder.Services.AddSingleton<Mimiarte.Api.Services.Site.WaitingRoom>();
// Expositions virtuelles (un seul moteur : scène + JSON + réglages admin).
builder.Services.AddScoped<Mimiarte.Domain.Repositories.IExhibitionRepository, Mimiarte.Dal.Repositories.ExhibitionRepository>();
builder.Services.AddScoped<Mimiarte.Api.Services.Exhibitions.ExhibitionService>();
builder.Services.AddScoped<Mimiarte.Domain.Repositories.ISocialPostStore, Mimiarte.Dal.Repositories.SocialPostRepository>();   // Admin · Réseaux (planning)
builder.Services.AddScoped<Mimiarte.Domain.Repositories.IPlanningMirrorStore, Mimiarte.Dal.Repositories.PlanningMirrorRepository>();   // Admin · Réseaux (image du planning automatique)
builder.Services.AddScoped<Mimiarte.Api.Services.Social.PlanningMirrorService>(sp => new(sp.GetRequiredService<Mimiarte.Domain.Repositories.IPlanningMirrorStore>()));
builder.Services.AddScoped<Mimiarte.Domain.Promotions.IPromotionStore, Mimiarte.Dal.Repositories.PromotionRepository>();   // Admin · Promotions
builder.Services.AddScoped<Mimiarte.Api.Services.Promotions.IPromotionPricingLoader, Mimiarte.Api.Services.Promotions.PromotionPricingLoader>();
builder.Services.AddScoped<Mimiarte.Domain.Promotions.IPromoCodeStore, Mimiarte.Dal.Repositories.PromoCodeRepository>();   // Admin · Codes promo
builder.Services.AddSingleton<Mimiarte.Api.Services.Promotions.PromoCodeAttemptLimiter>();   // anti force brute des codes (par IP, en mémoire)
builder.Services.AddScoped<Mimiarte.Api.Services.Promotions.PromoCodeService>();   // codes appliqués après les promotions : panier, commande, Stripe
builder.Services.AddSingleton<Mimiarte.Api.Services.Promotions.PriceHistoryRecorder>();   // prix pratiqués (prix barré légal, 30 jours) : à chaque changement
builder.Services.AddSingleton<Mimiarte.Api.Services.Promotions.IPriceHistoryRecorder>(sp => sp.GetRequiredService<Mimiarte.Api.Services.Promotions.PriceHistoryRecorder>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<Mimiarte.Api.Services.Promotions.PriceHistoryRecorder>());
Mimiarte.Api.Services.Social.SocialServiceCollectionExtensions.AddSocialNetworks(builder.Services, builder.Configuration);
builder.Services.AddScoped<Mimiarte.Domain.Repositories.IAmbientSoundRepository, Mimiarte.Dal.Repositories.AmbientSoundRepository>();
builder.Services.AddScoped<Mimiarte.Api.Services.Ambience.AmbientSoundService>();   // sons d'ambiance des expositions
builder.Services.AddScoped<Mimiarte.Api.Pricing.PricingSettingsProvider>();
builder.Services.AddScoped<Mimiarte.Api.Pricing.IOfferCalculator, Mimiarte.Api.Pricing.OfferCalculator>();
builder.Services.AddScoped<IPricingService, PricingService>();
// Grille de prix par format (admin Tarifs, onglet « Échelle », super-admin seul).
builder.Services.AddSingleton<Mimiarte.Domain.Pricing.PriceLadderCache>();   // dernière grille lue avec succès : sert si la base ne répond plus
builder.Services.AddScoped<Mimiarte.Dal.Repositories.PriceLadderRepository>();
builder.Services.AddScoped<Mimiarte.Domain.Pricing.IPriceLadderRepository>(sp => new Mimiarte.Domain.Pricing.CachedPriceLadderRepository(
    sp.GetRequiredService<Mimiarte.Dal.Repositories.PriceLadderRepository>(), sp.GetRequiredService<Mimiarte.Domain.Pricing.PriceLadderCache>(),
    (m, ex) => sp.GetRequiredService<ILogger<Mimiarte.Domain.Pricing.PriceLadderCache>>().LogWarning(ex, "{Message}", m)));
builder.Services.AddScoped<Mimiarte.Domain.Pricing.IPriceLadderCosts, Mimiarte.Api.Services.Pricing.PriceLadderCosts>();
builder.Services.AddScoped<Mimiarte.Domain.Pricing.IPriceLadderAlerts, Mimiarte.Api.Services.Pricing.PriceLadderAlerts>();
// Réglages EN VIGUEUR (statut fiscal choisi dans l'admin compris), les mêmes que ceux du moteur et des coûts.
builder.Services.AddScoped(sp => Mimiarte.Api.Services.Pricing.PriceLadderFees.From(
    sp.GetRequiredService<Mimiarte.Api.Pricing.PricingSettingsProvider>().GetAsync().GetAwaiter().GetResult().Settings));
builder.Services.AddScoped<Mimiarte.Domain.Pricing.PriceLadderService>();
builder.Services.AddScoped<Mimiarte.Api.Services.Pricing.PriceLadderCostSync>();
builder.Services.AddScoped<IPricingViewModelBuilder, PricingViewModelBuilder>();
// Mise à jour hebdomadaire des coûts fournisseur (+ au démarrage si la grille est vide).
// Admin · Livraison : tarifs par pays et palier, chargement Printumo (bouton + lundi 06:00), alertes Telegram « Alerts ».
builder.Services.Configure<Mimiarte.Api.Services.Orders.ShippingRateOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Orders.ShippingRateOptions.Section));
builder.Services.AddScoped<Mimiarte.Domain.Repositories.IShippingRateRepository, Mimiarte.Dal.Repositories.ShippingRateRepository>();
builder.Services.AddHttpClient<Mimiarte.Api.Services.Orders.IPrintumoShippingSource, Mimiarte.Api.Services.Orders.PrintumoShippingSource>();
builder.Services.AddScoped<Mimiarte.Api.Services.Orders.ShippingRateService>();
builder.Services.AddHostedService<Mimiarte.Api.Services.Orders.ShippingRateScheduler>();
builder.Services.AddSingleton<PriceImportScheduler>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PriceImportScheduler>());
builder.Services.AddScoped<IEmailService, EmailService>();

// Admin · E-mails (section « Emails ») : modèles, envoi groupé en arrière-plan, signatures, historique, désinscription signée.
// Mise en page commune (gabarit + signature) : IEmailComposer ; envoi filtré (bannis), journalisé, redirigé en dev : IMailer.
builder.Services.Configure<Mimiarte.Api.Services.Emails.EmailOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Emails.EmailOptions.Section));
builder.Services.AddScoped<IEmailRepository, EmailRepository>();
builder.Services.AddScoped<IEmailAudienceRepository, EmailAudienceRepository>();
builder.Services.AddSingleton<Mimiarte.Api.Services.Emails.IMailTransport, Mimiarte.Api.Services.Emails.MailTransport>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.IEmailRecipientFilter, Mimiarte.Api.Services.Emails.BannedEmailFilter>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.EmailTeamReader>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.EmailAudienceService>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.IEmailComposer, Mimiarte.Api.Services.Emails.EmailComposer>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.IMailer, Mimiarte.Api.Services.Emails.Mailer>();
builder.Services.AddSingleton<Mimiarte.Api.Services.Emails.UnsubscribeLinks>();
builder.Services.AddSingleton<Mimiarte.Api.Services.Emails.EmailCampaignRunner>();
// Courriels automatiques (section « Emails:Automations », repris de School IA) : déclencheurs métier ou envoi programmé,
// passage toutes les 5 minutes, journal anti-doublon ; e-mails de commande modifiables (texte d'origine tant qu'éteints).
builder.Services.Configure<Mimiarte.Api.Services.Emails.EmailAutomationOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Emails.EmailAutomationOptions.Section));
builder.Services.AddScoped<IEmailAutomationRepository, EmailAutomationRepository>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.IScheduledAudience, Mimiarte.Api.Services.Emails.ScheduledAudience>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.EmailAutomationEngine>();
builder.Services.AddScoped<Mimiarte.Api.Services.Emails.IOrderEmailTemplates, Mimiarte.Api.Services.Emails.OrderEmailTemplates>();
builder.Services.AddHostedService<Mimiarte.Api.Services.Emails.EmailAutomationWorker>();
// Messagerie (section « Mailboxes », repris de School IA) : boîte Support + « Ma boîte » @mimiarte.com, lues en IMAP et
// répondues en SMTP. Secrets (mot de passe du Support, clé de chiffrement des boîtes) : user-secrets / variables d'environnement.
builder.Services.Configure<Mimiarte.Api.Services.Mailboxes.MailboxOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Mailboxes.MailboxOptions.Section));
// Data Protection : chiffre les mots de passe des boîtes quand Mailboxes:EncryptionKey n'est pas posée. Clés persistées
// (sinon perdues au redémarrage d'un conteneur) : Mailboxes:KeysPath, sinon Storage:PrivatePath/.keys.
{
    var keysPath = builder.Configuration["Mailboxes:KeysPath"];
    if (string.IsNullOrWhiteSpace(keysPath) && !string.IsNullOrWhiteSpace(builder.Configuration["Storage:PrivatePath"]))
        keysPath = Path.Combine(builder.Configuration["Storage:PrivatePath"]!, ".keys");
    var dp = Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.SetApplicationName(
        Microsoft.Extensions.DependencyInjection.DataProtectionServiceCollectionExtensions.AddDataProtection(builder.Services), "Mimiarte.Api");
    if (!string.IsNullOrWhiteSpace(keysPath))
        Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.PersistKeysToFileSystem(dp, new DirectoryInfo(keysPath));
}
builder.Services.AddSingleton<Mimiarte.Api.Services.Mailboxes.IMailboxSecretProtector>(sp =>
    Mimiarte.Api.Services.Mailboxes.MailboxSecretProtector.FromConfiguration(sp.GetRequiredService<IConfiguration>(),
        sp.GetService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(),
        sp.GetRequiredService<ILoggerFactory>().CreateLogger("Mimiarte.Mailboxes")));
builder.Services.AddSingleton<Mimiarte.Api.Services.Mailboxes.IMailboxClientFactory, Mimiarte.Api.Services.Mailboxes.ImapMailboxClientFactory>();
builder.Services.AddScoped<IMailboxRepository, MailboxRepository>();
builder.Services.AddScoped<Mimiarte.Api.Services.Mailboxes.MailboxResolver>();

// Commandes (sections « Orders » et « Stripe ») : panier recalculé, paiement Stripe Checkout (ou paiement de test
// en développement sans clé), envoi automatique au fabricant, suivi (notifications + relecture toutes les 30 min).
builder.Services.Configure<Mimiarte.Api.Services.Orders.OrderOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Orders.OrderOptions.Section));
builder.Services.Configure<Mimiarte.Api.Services.Orders.StripeOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Orders.StripeOptions.Section));
// Commandes : le dépôt est enveloppé pour prévenir l'équipe sur Telegram (commande payée → Orders ; point « À traiter » → Alerts).
builder.Services.AddSingleton<Mimiarte.Api.Services.Notifications.TeamNotifications>();
builder.Services.AddScoped<OrderRepository>();
builder.Services.AddScoped<IOrderRepository>(sp => new Mimiarte.Api.Services.Notifications.NotifyingOrderRepository(
    sp.GetRequiredService<OrderRepository>(), sp.GetRequiredService<Mimiarte.Api.Services.Notifications.TeamNotifications>()));
builder.Services.AddSingleton<Mimiarte.Api.Services.Orders.SiteUrls>();
builder.Services.AddScoped<Mimiarte.Api.Services.Orders.IPaymentGateway, Mimiarte.Api.Services.Orders.StripePaymentGateway>();
builder.Services.AddScoped<Mimiarte.Api.Services.Orders.IOrderPricer, Mimiarte.Api.Services.Orders.OrderPricer>();
builder.Services.AddScoped<Mimiarte.Api.Services.Orders.IPaymentGate, Mimiarte.Api.Services.Orders.SiteModePaymentGate>();
builder.Services.AddScoped<Mimiarte.Api.Services.Orders.OrderWorkflow>();
builder.Services.AddScoped<Mimiarte.Api.Services.Orders.CheckoutService>();
builder.Services.AddHostedService<Mimiarte.Api.Services.Orders.OrderStatusSyncService>();
// Groupe Telegram « Mail » : nouveaux e-mails des boîtes Support et du super-admin (relecture toutes les 2 minutes).
builder.Services.AddHostedService<Mimiarte.Api.Services.Notifications.MailWatchService>();

// Avis clients (section « Reviews ») : acheteurs livrés seulement, modération avant publication, signalements,
// notification de l'équipe quand un avis attend la relecture.
builder.Services.Configure<Mimiarte.Api.Services.Reviews.ReviewOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Reviews.ReviewOptions.Section));
builder.Services.AddScoped<IReviewRepository, ReviewRepository>();
builder.Services.AddScoped<Mimiarte.Api.Services.Reviews.ReviewService>();

// Fréquentation (section « Analytics ») : mesure maison sans cookie, pays par base GeoIP locale (hors dépôt),
// purge au-delà de 25 mois, identifiant Google Analytics 4 servi au site (chargé seulement après consentement).
builder.Services.Configure<Mimiarte.Api.Services.Analytics.AnalyticsOptions>(builder.Configuration.GetSection(Mimiarte.Api.Services.Analytics.AnalyticsOptions.Section));
builder.Services.AddScoped<IAnalyticsRepository, AnalyticsRepository>();
builder.Services.AddSingleton<Mimiarte.Api.Services.Analytics.GeoIpService>();
builder.Services.AddHostedService<Mimiarte.Api.Services.Analytics.GeoIpUpdater>();   // base des pays téléchargée et mise à jour chaque mois
builder.Services.AddSingleton<Mimiarte.Api.Services.Analytics.VisitorTracker>();
builder.Services.AddScoped<Mimiarte.Api.Services.Analytics.AnalyticsCollector>();
builder.Services.AddHostedService<Mimiarte.Api.Services.Analytics.AnalyticsPurgeService>();

var app = builder.Build();

// Migrations automatiques à chaque démarrage (dev et VPS).
// Migrate() crée la base si elle n'existe pas, puis applique UNIQUEMENT les migrations
// absentes de la table __EFMigrationsHistory. Si tout est à jour, il ne fait rien.
// Les données existantes ne sont jamais supprimées (sauf migration qui le demande explicitement).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MimiarteDatabaseContext>();
    var retries = 10;
    while (retries > 0)
    {
        try
        {
            db.Database.Migrate();   // EF Core journalise chaque migration appliquée
            break;
        }
        catch (Exception ex)
        {
            retries--;
            if (retries == 0) { Console.WriteLine($"Migrations impossibles : {ex.GetType().Name} : {ex.Message}"); break; }
            Console.WriteLine($"Base indisponible ou migration en échec ({ex.GetType().Name} : {ex.Message}), nouvelle tentative dans 5s... ({retries} restants)");
            Thread.Sleep(5000);
        }
    }
}

// Données de démonstration (développement uniquement : DemoData:Horizons dans appsettings.Development.json).
await Mimiarte.Api.Seed.HorizonsDemoSeeder.RunAsync(app.Services, app.Configuration, app.Logger);

// Courriels automatiques par défaut (éteints, à relire avant de les allumer) : créés une fois par code, jamais réécrits.
await Mimiarte.Api.Services.Emails.EmailAutomationSeeder.RunAsync(app.Services, app.Logger);

// L'Hémicycle (exposition par défaut) : importé une fois, en BROUILLON (rien ne change pour le public tant qu'il n'est pas publié).
await Mimiarte.Api.Services.Exhibitions.ExhibitionDefaultSeeder.RunAsync(app.Services, app.Logger);

// Ordre middleware obligatoire
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.UseRouting();
// Réponses de l'API : jamais dans les résultats de recherche (mais lisibles par Google pour afficher les pages).
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.Headers["X-Robots-Tag"] = "noindex";
    await next();
});
app.UseCors("AllowFront");       // APRÈS UseRouting, AVANT UseAuthorization
app.UseAuthentication();
app.UseMiddleware<Mimiarte.Api.Security.BannedUserMiddleware>();   // personne bannie : 403 { code: "BANNI" }
app.UseAuthorization();
// Pas de UseDefaultFiles : « / » passe par la page du référencement (MapSeo), comme toutes les adresses du site.
app.UseStaticFiles();            // sert le build React depuis wwwroot/

// Médias publics (images des œuvres) : dossier HORS de l'API, servi sous /media.
// Les masters HD (Storage:PrivatePath) ne sont jamais exposés ici.
var publicPath = builder.Configuration["Storage:PublicPath"];
if (!string.IsNullOrWhiteSpace(publicPath))
{
    Directory.CreateDirectory(publicPath);
    // Options dans MediaStaticFiles (testées) : CORS ouvert pour l'exposition 3D, Cache-Control selon MediaCachePolicy.
    app.UseStaticFiles(Mimiarte.Api.Services.Media.MediaStaticFiles.Options(publicPath,
        builder.Configuration["Storage:PublicRequestPath"] ?? "/media"));
}
var privatePath = builder.Configuration["Storage:PrivatePath"];
if (!string.IsNullOrWhiteSpace(privatePath))
    Directory.CreateDirectory(privatePath);
app.MapControllers();
app.MapSeo();   // robots.txt, sitemap.xml et page du site complétée pour chaque adresse (référencement) — remplace MapFallbackToFile
app.Run();
