using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.IdentityServer.Services;
using Mimiarte.Security;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Mimiarte.IdentityServer.Controllers.Admin
{
    /// <summary>
    /// Base des endpoints de gestion des comptes (/identity-api/admin/…), appelés par l'admin du site.
    /// Authentification : jeton d'accès émis par CE serveur, validé localement (OpenIddict.Validation + UseLocalServer).
    /// Droits : relus en base à chaque requête (un retrait de droit s'applique tout de suite).
    /// </summary>
    [ApiController]
    [Authorize(AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public abstract class AdminApiControllerBase : ControllerBase
    {
        protected AdminApiControllerBase(AdminAccessService access) => Access = access;

        protected AdminAccessService Access { get; }

        /// <summary>
        /// La personne connectée, si elle a accès à l'admin et (si demandé) le droit voulu ;
        /// sinon la réponse 403 à renvoyer. <paramref name="superAdminOnly"/> : réservé au super-admin.
        /// </summary>
        protected async Task<(AccessProfile? Actor, IActionResult? Denied)> ActorAsync(string? permission = null, bool superAdminOnly = false)
        {
            var actor = await Access.GetProfileAsync(User.FindFirst(Claims.Subject)?.Value);
            if (actor == null) return (null, Unauthorized(new { message = "Session invalide, reconnectez-vous." }));
            if (await Access.IsBannedAsync(actor.Email, actor.UserId))
                return (null, StatusCode(403, new { code = BanRules.Code, message = BanRules.Message }));
            if (!actor.OpensAdmin) return (null, Forbidden("Accès à l’administration requis."));
            if (superAdminOnly && !actor.IsSuperAdmin) return (null, Forbidden("Réservé au super-admin."));
            if (permission != null && !actor.Has(permission)) return (null, Forbidden("Vous n’avez pas le droit d’accéder à cette section."));
            return (actor, null);
        }

        protected ObjectResult Forbidden(string message) => StatusCode(403, new { message });
    }
}
