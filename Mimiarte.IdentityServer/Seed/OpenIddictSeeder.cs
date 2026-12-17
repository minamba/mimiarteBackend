using Mimiarte.IdentityServer.Security;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Mimiarte.IdentityServer.Seed
{
    /// <summary>
    /// Enregistre (ou met à jour) à chaque démarrage :
    /// - le scope « mimiarte_api » (audience « mimiarte-api ») ;
    /// - le client public « mimiarte-spa » (front React) : code + PKCE obligatoire, refresh token.
    /// Les URLs de redirection viennent de la configuration (OpenIddict:Spa) : dev et prod diffèrent.
    /// </summary>
    public static class OpenIddictSeeder
    {
        public static async Task SeedAsync(IServiceProvider services, IConfiguration config, ILogger logger)
        {
            using var scope = services.CreateScope();
            var sp = scope.ServiceProvider;

            // --- Scope de l'Api ---
            var scopeManager = sp.GetRequiredService<IOpenIddictScopeManager>();
            var scopeDescriptor = new OpenIddictScopeDescriptor
            {
                Name = OidcConstants.ApiScope,
                DisplayName = "API Mimiarte",
                Resources = { OidcConstants.ApiResource },
            };
            var existingScope = await scopeManager.FindByNameAsync(OidcConstants.ApiScope);
            if (existingScope == null) await scopeManager.CreateAsync(scopeDescriptor);
            else await scopeManager.UpdateAsync(existingScope, scopeDescriptor);

            // --- Client SPA ---
            var spa = config.GetSection("OpenIddict:Spa");
            var clientId = spa["ClientId"] ?? "mimiarte-spa";
            var redirectUris = spa.GetSection("RedirectUris").Get<string[]>() ?? Array.Empty<string>();
            var postLogoutUris = spa.GetSection("PostLogoutRedirectUris").Get<string[]>() ?? Array.Empty<string>();

            if (redirectUris.Length == 0)
            {
                logger.LogWarning("OpenIddict:Spa:RedirectUris est vide : le client {ClientId} n'est pas enregistré.", clientId);
                return;
            }

            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = clientId,
                ClientType = ClientTypes.Public,          // application navigateur : pas de secret
                ConsentType = ConsentTypes.Implicit,      // application de Mimiarte : pas d'écran de consentement
                DisplayName = "Mimiarte (site et administration)",
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.Token,
                    Permissions.Endpoints.EndSession,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code,
                    Permissions.Scopes.Email,
                    Permissions.Scopes.Profile,
                    Permissions.Scopes.Roles,
                    Permissions.Prefixes.Scope + OidcConstants.ApiScope,
                },
                Requirements =
                {
                    Requirements.Features.ProofKeyForCodeExchange,
                },
            };
            foreach (var uri in redirectUris) descriptor.RedirectUris.Add(new Uri(uri));
            foreach (var uri in postLogoutUris) descriptor.PostLogoutRedirectUris.Add(new Uri(uri));

            var appManager = sp.GetRequiredService<IOpenIddictApplicationManager>();
            var existing = await appManager.FindByClientIdAsync(clientId);
            if (existing == null)
            {
                await appManager.CreateAsync(descriptor);
                logger.LogInformation("Client OpenID Connect {ClientId} enregistré.", clientId);
            }
            else
            {
                await appManager.UpdateAsync(existing, descriptor);
            }
        }
    }
}
