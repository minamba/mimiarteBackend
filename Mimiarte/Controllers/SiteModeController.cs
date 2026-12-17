using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Site;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Mode du site : ouvert, maintenance, vacances (commandes suspendues) ou avant-première (achats pas encore ouverts).
    /// Lecture publique (le site s'adapte), modification par l'admin (journalisée).
    /// </summary>
    [ApiController]
    public class SiteModeController : Controller
    {
        public record SiteModeRequest(string Mode, string? Message, DateTime? ReopenAt);

        private readonly ISiteModeRepository _modes;

        public SiteModeController(ISiteModeRepository modes) => _modes = modes;

        [HttpGet("api/site/mode")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Mode actuel du site et possibilité d'acheter")]
        public async Task<IActionResult> Get()
        {
            Response.Headers.CacheControl = "no-cache";
            return Ok(Public(await _modes.GetCurrentAsync()));
        }

        [HttpGet("api/admin/site/mode")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Mode)]
        [SwaggerResponse(200, "Mode actuel et historique des changements")]
        public async Task<IActionResult> GetAdmin()
        {
            var history = await _modes.GetHistoryAsync(20);
            return Ok(new { current = Public(history.FirstOrDefault()), history });
        }

        [HttpPut("api/admin/site/mode")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Mode)]
        [SwaggerResponse(200, "Mode enregistré")]
        [SwaggerResponse(400, "Mode inconnu ou message trop long")]
        public async Task<IActionResult> Update([FromBody] SiteModeRequest request)
        {
            if (!SiteModes.IsValid(request.Mode))
                return BadRequest(new { message = $"Mode inconnu. Modes possibles : {string.Join(", ", SiteModes.All)}." });
            if (request.Message?.Length > 500)
                return BadRequest(new { message = "Le message ne doit pas dépasser 500 caractères." });
            var user = User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name;
            var saved = await _modes.AddAsync(new SiteModeSetting
            {
                Mode = request.Mode,
                Message = request.Message,
                ReopenAt = request.ReopenAt,
                ChangedBy = user,
            });
            return Ok(Public(saved));
        }

        private static object Public(SiteModeSetting? s)
        {
            var mode = s?.Mode ?? SiteModes.Open;
            return new { mode, message = s?.Message, reopenAt = s?.ReopenAt, canBuy = SiteModes.CanBuy(mode), changedAt = s?.ChangedAt };
        }
    }
}
