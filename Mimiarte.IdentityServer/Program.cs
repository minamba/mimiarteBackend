using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Security;
using Mimiarte.IdentityServer.Seed;
using Mimiarte.IdentityServer.Services;
using Npgsql;
using static OpenIddict.Abstractions.OpenIddictConstants;

var builder = WebApplication.CreateBuilder(args);

// Groupes Telegram de l'équipe (section « Telegram ») : Mail, Users, Orders, Reviews, Alerts. Toute ERREUR journalisée
// part aussi dans Alerts (une fois par heure et par type), sans jamais bloquer ni casser le site.
builder.Services.Configure<Mimiarte.Telegram.TelegramOptions>(builder.Configuration.GetSection(Mimiarte.Telegram.TelegramOptions.SectionName));
builder.Services.AddSingleton<Mimiarte.Telegram.TelegramNotifier>();
builder.Services.AddSingleton<Mimiarte.Telegram.ITelegramNotifier>(sp => sp.GetRequiredService<Mimiarte.Telegram.TelegramNotifier>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<Mimiarte.Telegram.TelegramNotifier>());
builder.Services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(sp => new Mimiarte.Telegram.TelegramErrorLoggerProvider(sp, "Connexion"));

builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();
// Langue de la page lue par les messages d'erreur d'Identity (FrenchIdentityErrorDescriber : cookie mimiarte.lang).
builder.Services.AddHttpContextAccessor();

// Fond de la page de connexion : image choisie dans l'admin (lue auprès de l'Api, mise en cache).
builder.Services.AddHttpClient();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<LoginBackgroundProvider>();

// E-mails du compte (confirmation d'adresse, mot de passe oublié).
builder.Services.AddScoped<AccountEmailSender>();

// Gestion des comptes depuis l'admin (droits relus en base, bannissements, journal d'audit).
builder.Services.AddScoped<AdminAccessService>();
// Mode du site (lu auprès de l'Api) : en maintenance, seule l'équipe se connecte.
builder.Services.AddSingleton<SiteModeProvider>();

// CORS : le front appelle /connect/token et la découverte OIDC depuis le navigateur.
// Origines autorisées : appsettings.Development.json (localhost:3000 et 3001) / appsettings.Production.json (mimiarte.com).
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
    options.AddPolicy("AllowFront", policy =>
        policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()));

// ---------- Base de données (même base que l'Api, schéma « identity ») ----------
var connectionBuilder = new NpgsqlConnectionStringBuilder(
    builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection manquante."));
var dbPassword = builder.Configuration["DB_PASSWORD"];
if (!string.IsNullOrEmpty(dbPassword))
    connectionBuilder.Password = dbPassword;

builder.Services.AddDbContext<MimiarteIdentityDbContext>(options =>
{
    options.UseNpgsql(connectionBuilder.ConnectionString,
        o => o.MigrationsHistoryTable("__EFMigrationsHistory", MimiarteIdentityDbContext.Schema));
    options.UseOpenIddict();
});

// ---------- ASP.NET Core Identity (comptes + cookie de session du serveur d'identité) ----------
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;

        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequireUppercase = false;   // la longueur (12+) protège davantage qu'une majuscule imposée

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;

        // Mêmes noms de claims qu'OpenIddict.
        options.ClaimsIdentity.UserNameClaimType = Claims.Name;
        options.ClaimsIdentity.UserIdClaimType = Claims.Subject;
        options.ClaimsIdentity.RoleClaimType = Claims.Role;
        options.ClaimsIdentity.EmailClaimType = Claims.Email;
    })
    .AddEntityFrameworkStores<MimiarteIdentityDbContext>()
    .AddErrorDescriber<FrenchIdentityErrorDescriber>()
    .AddDefaultTokenProviders();

// Clés qui protègent le cookie de session et les liens envoyés par e-mail : gardées en base,
// pour survivre aux redémarrages et redéploiements (sinon tout le monde serait déconnecté).
builder.Services.AddDataProtection()
    .SetApplicationName("Mimiarte.IdentityServer")
    .PersistKeysToDbContext<MimiarteIdentityDbContext>();

// ---------- Connexion / inscription avec Google (section « Authentication:Google », secrets) ----------
// Activée seulement si les deux clés sont présentes ; sinon le bouton reste « bientôt ».
var googleId = builder.Configuration["Authentication:Google:ClientId"];
var googleSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleId) && !string.IsNullOrWhiteSpace(googleSecret))
{
    builder.Services.AddAuthentication().AddGoogle(options =>
    {
        options.ClientId = googleId;
        options.ClientSecret = googleSecret;
        options.SignInScheme = IdentityConstants.ExternalScheme;
        options.CallbackPath = "/signin-google";
        options.Scope.Add("email");
        options.Scope.Add("profile");
    });
}

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "mimiarte.identity";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.LoginPath = "/Account/Login";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});

// ---------- OpenIddict ----------
builder.Services.AddOpenIddict()
    .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<MimiarteIdentityDbContext>())
    .AddServer(options =>
    {
        options.SetAuthorizationEndpointUris("connect/authorize")
               .SetTokenEndpointUris("connect/token")
               .SetEndSessionEndpointUris("connect/logout");

        options.AllowAuthorizationCodeFlow()
               .AllowRefreshTokenFlow()
               .RequireProofKeyForCodeExchange();

        // PKCE : uniquement la méthode S256 (« plain » n'apporte pas de protection réelle).
        options.Configure(o => o.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain));

        options.RegisterScopes(Scopes.OpenId, Scopes.Email, Scopes.Profile, Scopes.Roles,
                               Scopes.OfflineAccess, OidcConstants.ApiScope);

        options.SetAccessTokenLifetime(TimeSpan.FromHours(1))
               .SetIdentityTokenLifetime(TimeSpan.FromHours(1))
               .SetRefreshTokenLifetime(TimeSpan.FromDays(7));

        // Jetons d'accès signés (JWT lisible par l'Api via les clés publiques), non chiffrés.
        options.DisableAccessTokenEncryption();

        var issuer = builder.Configuration["OpenIddict:Issuer"];
        if (!string.IsNullOrWhiteSpace(issuer))
            options.SetIssuer(new Uri(issuer));

        // Certificats de signature et de chiffrement.
        // Dev : certificats de développement générés automatiquement.
        // Prod : fichiers .pfx fournis (OpenIddict:SigningCertificate / EncryptionCertificate), jamais dans le dépôt.
        if (builder.Environment.IsDevelopment())
        {
            options.AddDevelopmentEncryptionCertificate()
                   .AddDevelopmentSigningCertificate();
        }
        else
        {
            options.AddSigningCertificate(LoadCertificate(builder.Configuration, "OpenIddict:SigningCertificate"))
                   .AddEncryptionCertificate(LoadCertificate(builder.Configuration, "OpenIddict:EncryptionCertificate"));
        }

        var aspNetCore = options.UseAspNetCore()
               .EnableAuthorizationEndpointPassthrough()
               .EnableTokenEndpointPassthrough()
               .EnableEndSessionEndpointPassthrough()
               .EnableStatusCodePagesIntegration();

        // En dev, tout tourne en http://localhost. En prod, HTTPS obligatoire.
        if (builder.Environment.IsDevelopment())
            aspNetCore.DisableTransportSecurityRequirement();
    })
    // Validation locale des jetons d'accès émis par ce serveur : protège les endpoints
    // de gestion des comptes (/identity-api/admin/…) appelés par l'admin du site.
    .AddValidation(options =>
    {
        options.UseLocalServer();
        options.UseAspNetCore();
    });

// Limitation : 10 tentatives de connexion par minute et par adresse IP.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        await context.HttpContext.Response.WriteAsync("Trop de tentatives. Patientez quelques minutes puis réessayez.", ct);
    };
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "inconnu",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));

    // Pages qui envoient un e-mail (inscription, mot de passe oublié, nouveau lien) : 6 envois par tranche de 10 minutes.
    // Seuls les envois (POST) comptent : afficher la page reste toujours possible.
    options.AddPolicy("account-emails", context => HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter(
            "emails:" + (context.Connection.RemoteIpAddress?.ToString() ?? "inconnu"),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 6, Window = TimeSpan.FromMinutes(10) })
        : RateLimitPartition.GetNoLimiter("lecture"));
});

var app = builder.Build();

// Migrations + rôles + super admin + client OIDC, avec attente de PostgreSQL.
var retries = 10;
while (retries > 0)
{
    try
    {
        await IdentitySeeder.SeedAsync(app.Services, app.Configuration, app.Logger);
        await OpenIddictSeeder.SeedAsync(app.Services, app.Configuration, app.Logger);
        await AdminRoleSeeder.SeedAsync(app.Services, app.Configuration, app.Logger);
        break;
    }
    catch (Exception ex) when (--retries > 0)
    {
        app.Logger.LogWarning("PostgreSQL pas encore pret ({Message}). Nouvelle tentative dans 5s... ({Retries} restants)", ex.Message, retries);
        await Task.Delay(5000);
    }
}

app.UseStaticFiles();
app.UseRouting();
app.UseCors("AllowFront");   // avant UseAuthentication : OpenIddict traite ses endpoints dans l'authentification
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapRazorPages();
app.MapGet("/", (IConfiguration config) => Results.Redirect(config["Frontend:Url"] ?? "/Account/Login"));
app.Run();

static X509Certificate2 LoadCertificate(IConfiguration config, string section)
{
    var path = config[$"{section}:Path"];
    var password = config[$"{section}:Password"];
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        throw new InvalidOperationException(
            $"{section}:Path manquant ou fichier introuvable. En production, fournissez un certificat .pfx (voir README).");
    return new X509Certificate2(path, password, X509KeyStorageFlags.EphemeralKeySet);
}
