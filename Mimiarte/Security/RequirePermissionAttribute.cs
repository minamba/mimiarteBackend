using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Mimiarte.Security;

namespace Mimiarte.Api.Security
{
    /// <summary>
    /// Droit fin exigé pour un endpoint de l'admin : <c>[RequirePermission(AdminPermissions.Commandes)]</c>.
    /// Plusieurs clés : l'une d'elles suffit. Le super-admin passe toujours.
    /// Les droits sont relus en base (cache de 15 s) : un retrait de droit s'applique sans attendre le jeton suivant.
    /// À poser EN PLUS de <c>[Authorize(Roles = Roles.Admin)]</c> (accès grossier par le jeton).
    /// Réponses : 401 sans connexion ; 403 <c>{ code: "DROIT_MANQUANT", message }</c> sans le droit.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class RequirePermissionAttribute : Attribute, IAsyncAuthorizationFilter
    {
        public const string MissingCode = "DROIT_MANQUANT";

        public RequirePermissionAttribute(params string[] permissions)
        {
            if (permissions.Length == 0 || permissions.Any(p => !AdminPermissions.IsKnown(p)))
                throw new ArgumentException("Clé de droit inconnue : voir Mimiarte.Security.AdminPermissions.", nameof(permissions));
            Permissions = permissions;
        }

        public IReadOnlyList<string> Permissions { get; }

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            // Une autre règle (ex. [Authorize]) a déjà répondu.
            if (context.Result != null) return;

            var user = context.HttpContext.User;
            if (user.Identity?.IsAuthenticated != true)
            {
                context.Result = new ChallengeResult();
                return;
            }

            var reader = context.HttpContext.RequestServices.GetRequiredService<IAdminAccessReader>();
            var profile = await reader.GetProfileAsync(user, context.HttpContext.RequestAborted);
            if (profile == null || !profile.HasAny(Permissions))
            {
                context.Result = new ObjectResult(new
                {
                    code = MissingCode,
                    message = "Vous n’avez pas le droit d’accéder à cette section. Demandez-le au super-admin.",
                })
                { StatusCode = StatusCodes.Status403Forbidden };
            }
        }
    }
}
