using System.Security.Claims;
using Mimiarte.Security;

namespace Mimiarte.Api.Security
{
    /// <summary>
    /// Contrôle de chaque requête AUTHENTIFIÉE (les visiteurs sans jeton ne sont pas concernés) :
    /// - personne bannie : 403 <c>{ code: "BANNI", message }</c> ;
    /// - site en maintenance et personne hors de l'équipe : 403 <c>{ code: "MAINTENANCE", message }</c>
    ///   (GET /api/site/mode reste toujours servi).
    /// Le site déconnecte aussitôt sur ces deux codes (intercepteur axios).
    /// Caches : bannis 30 s (vidé à chaque bannissement ou levée), mode du site 15 s, droits 15 s.
    /// À placer entre UseAuthentication et UseAuthorization.
    /// </summary>
    public class BannedUserMiddleware
    {
        private readonly RequestDelegate _next;

        public BannedUserMiddleware(RequestDelegate next) => _next = next;

        public async Task InvokeAsync(HttpContext context, IAdminAccessReader reader)
        {
            var user = context.User;
            if (user.Identity?.IsAuthenticated == true)
            {
                var ct = context.RequestAborted;
                if (await reader.IsBannedAsync(user.FindFirstValue("email"), user.FindFirstValue("sub"), ct))
                {
                    await RefuseAsync(context, BanRules.Code, BanRules.Message);
                    return;
                }

                if (!IsSiteModeRequest(context.Request) && await reader.IsMaintenanceAsync(ct))
                {
                    var profile = await reader.GetProfileAsync(user, ct);
                    if (profile?.OpensAdmin != true)
                    {
                        await RefuseAsync(context, MaintenanceRules.Code, MaintenanceRules.Message);
                        return;
                    }
                }
            }
            await _next(context);
        }

        private static bool IsSiteModeRequest(HttpRequest request) =>
            request.Path.StartsWithSegments("/api/site/mode", StringComparison.OrdinalIgnoreCase);

        private static async Task RefuseAsync(HttpContext context, string code, string message)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { code, message }, context.RequestAborted);
        }
    }
}
