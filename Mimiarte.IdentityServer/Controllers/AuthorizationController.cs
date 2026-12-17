using System.Collections.Immutable;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Mimiarte.IdentityServer.Controllers
{
    /// <summary>
    /// Endpoints OpenID Connect (flux « authorization code + PKCE ») :
    /// - /connect/authorize : vérifie la session (cookie) ou envoie vers la page de connexion ;
    /// - /connect/token     : échange le code (ou le refresh token) contre les jetons ;
    /// - /connect/logout    : ferme la session puis revient sur le site.
    /// </summary>
    [ApiExplorerSettings(IgnoreApi = true)]
    public class AuthorizationController : Controller
    {
        /// <summary>Paramètre ajouté par le site pour ouvrir l'inscription au lieu de la connexion (mimiarte_screen=signup).</summary>
        private const string ScreenParameter = "mimiarte_screen";

        /// <summary>Date du consentement aux offres donné à l'inscription (lu une fois par l'Api pour créer la fiche client).</summary>
        private const string OffersOptInClaim = "offers_optin";

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IOpenIddictScopeManager _scopeManager;
        private readonly AdminAccessService _access;

        public AuthorizationController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IOpenIddictScopeManager scopeManager,
            AdminAccessService access)
        {
            _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
            _signInManager = signInManager ?? throw new ArgumentNullException(nameof(signInManager));
            _scopeManager = scopeManager ?? throw new ArgumentNullException(nameof(scopeManager));
            _access = access ?? throw new ArgumentNullException(nameof(access));
        }

        [HttpGet("~/connect/authorize"), HttpPost("~/connect/authorize"), IgnoreAntiforgeryToken]
        public async Task<IActionResult> Authorize()
        {
            var request = HttpContext.GetOpenIddictServerRequest()
                ?? throw new InvalidOperationException("Requête OpenID Connect introuvable.");

            // Session existante sur le serveur d'identité ?
            var result = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            var mustLogin = !result.Succeeded || request.HasPromptValue(PromptValues.Login);

            if (mustLogin)
            {
                if (request.HasPromptValue(PromptValues.None))
                    return ForbidWith(Errors.LoginRequired, "L'utilisateur n'est pas connecté.");

                // Envoie vers /Account/Login (ou /Account/Register) puis revient ici avec les mêmes paramètres.
                var parameters = Request.HasFormContentType ? Request.Form.ToList() : Request.Query.ToList();
                var signup = parameters.Any(p => p.Key == ScreenParameter && p.Value == "signup");
                parameters.RemoveAll(p => p.Key == Parameters.Prompt || p.Key == ScreenParameter);
                var returnUrl = Request.PathBase + Request.Path + QueryString.Create(parameters);

                // Bouton « Créer un compte » du site : ouvre directement l'inscription.
                if (signup)
                    return RedirectToPage("/Account/Register", new { returnUrl });

                return Challenge(
                    new AuthenticationProperties { RedirectUri = returnUrl },
                    IdentityConstants.ApplicationScheme);
            }

            // Session encore valable ? (tampon de sécurité changé : mot de passe modifié, sessions coupées par l'équipe…)
            var user = await _signInManager.ValidateSecurityStampAsync(result.Principal);
            if (user == null || !await _signInManager.CanSignInAsync(user))
            {
                await _signInManager.SignOutAsync();
                return Challenge(IdentityConstants.ApplicationScheme);
            }

            // Adresse bannie : aucune autorisation (message neutre affiché par le site).
            // (Pas de SignOutAsync ici : il redirigerait vers le ReturnUrl à la place de la réponse d'erreur ;
            //  le tampon de sécurité a de toute façon été changé au bannissement.)
            if (await _access.IsBannedAsync(user.Email, user.Id))
                return ForbidWith(Errors.AccessDenied, Mimiarte.Security.BanRules.Message);
            // Site en maintenance : seule l'équipe obtient des jetons.
            if (await _access.BlockedByMaintenanceAsync(user))
                return ForbidWith(Errors.AccessDenied, Mimiarte.Security.MaintenanceRules.Message);

            var principal = await CreatePrincipalAsync(user, request.GetScopes());
            return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        [HttpPost("~/connect/token"), IgnoreAntiforgeryToken, Produces("application/json")]
        public async Task<IActionResult> Exchange()
        {
            var request = HttpContext.GetOpenIddictServerRequest()
                ?? throw new InvalidOperationException("Requête OpenID Connect introuvable.");

            if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
                return ForbidWith(Errors.UnsupportedGrantType, "Type d'autorisation non pris en charge.");

            // Principal contenu dans le code / refresh token (déjà validé par OpenIddict).
            var result = await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            var userId = result.Principal?.GetClaim(Claims.Subject);
            var user = userId == null ? null : await _userManager.FindByIdAsync(userId);

            // Le compte doit toujours exister et ne pas être bloqué (ex. bloqué après l'émission du refresh token).
            if (user == null)
                return ForbidWith(Errors.InvalidGrant, "Ce compte n'existe plus.");
            if (!await _signInManager.CanSignInAsync(user) || await _userManager.IsLockedOutAsync(user))
                return ForbidWith(Errors.InvalidGrant, "Ce compte n'est plus autorisé à se connecter.");
            if (await _access.IsBannedAsync(user.Email, user.Id))
                return ForbidWith(Errors.InvalidGrant, Mimiarte.Security.BanRules.Message);
            if (await _access.BlockedByMaintenanceAsync(user))
                return ForbidWith(Errors.InvalidGrant, Mimiarte.Security.MaintenanceRules.Message);

            // Recrée le principal : les rôles sont relus en base (un admin retiré perd l'accès au prochain refresh).
            var principal = await CreatePrincipalAsync(user, result.Principal!.GetScopes());
            return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        [HttpGet("~/connect/logout"), HttpPost("~/connect/logout"), IgnoreAntiforgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();

            // OpenIddict redirige vers le post_logout_redirect_uri (vérifié par rapport au client enregistré).
            return SignOut(
                new AuthenticationProperties { RedirectUri = "/" },
                OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        private async Task<ClaimsPrincipal> CreatePrincipalAsync(ApplicationUser user, ImmutableArray<string> scopes)
        {
            var identity = new ClaimsIdentity(
                authenticationType: TokenValidationParameters.DefaultAuthenticationType,
                nameType: Claims.Name,
                roleType: Claims.Role);

            identity.SetClaim(Claims.Subject, await _userManager.GetUserIdAsync(user))
                    .SetClaim(Claims.Email, user.Email)
                    .SetClaim(Claims.EmailVerified, user.EmailConfirmed)
                    .SetClaim(Claims.Name, user.Email)
                    .SetClaim(Claims.GivenName, user.FirstName)
                    .SetClaim(Claims.FamilyName, user.LastName)
                    .SetClaims(Claims.Role, (await _userManager.GetRolesAsync(user)).ToImmutableArray());

            // Pays choisi à l'inscription : repris par l'Api sur la fiche client s'il n'y est pas encore.
            if (!string.IsNullOrWhiteSpace(user.Country)) identity.SetClaim("country", user.Country);
            if (!string.IsNullOrWhiteSpace(user.Language)) identity.SetClaim(Claims.Locale, user.Language);

            if (user.OffersOptInAt is { } optIn)
                identity.SetClaim(OffersOptInClaim, optIn.ToString("O", System.Globalization.CultureInfo.InvariantCulture));

            identity.SetScopes(scopes);

            var resources = new List<string>();
            await foreach (var resource in _scopeManager.ListResourcesAsync(identity.GetScopes()))
                resources.Add(resource);
            identity.SetResources(resources);

            identity.SetDestinations(GetDestinations);
            return new ClaimsPrincipal(identity);
        }

        /// <summary>Quels claims vont dans le jeton d'accès (Api) et/ou le jeton d'identité (front).</summary>
        private static IEnumerable<string> GetDestinations(Claim claim)
        {
            switch (claim.Type)
            {
                case Claims.Name:
                case Claims.Email:
                case Claims.EmailVerified:
                    yield return Destinations.AccessToken;
                    if (claim.Subject!.HasScope(Scopes.Profile) || claim.Subject!.HasScope(Scopes.Email))
                        yield return Destinations.IdentityToken;
                    yield break;

                case Claims.GivenName:
                case Claims.FamilyName:
                    yield return Destinations.AccessToken;
                    if (claim.Subject!.HasScope(Scopes.Profile))
                        yield return Destinations.IdentityToken;
                    yield break;

                case Claims.Role:
                    yield return Destinations.AccessToken;
                    if (claim.Subject!.HasScope(Scopes.Roles))
                        yield return Destinations.IdentityToken;
                    yield break;

                // Le tampon de sécurité d'Identity ne doit jamais sortir du serveur.
                case "AspNet.Identity.SecurityStamp":
                    yield break;

                default:
                    yield return Destinations.AccessToken;
                    yield break;
            }
        }

        private IActionResult ForbidWith(string error, string description) => Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
            }),
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
