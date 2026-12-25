using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Api.Services.Site;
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
        public record WaitingRoomRequest(bool Enabled, int Capacity);
        public record PresenceRequest(string? VisitorId);

        private const string CacheKey = "site:mode:current";
        private readonly ISiteModeRepository _modes;
        private readonly WaitingRoom _room;
        private readonly IMemoryCache _cache;

        public SiteModeController(ISiteModeRepository modes, WaitingRoom room, IMemoryCache cache)
        { _modes = modes; _room = room; _cache = cache; }

        /// <summary>Réglage actuel gardé 10 s : le signal de présence arrive souvent, sans relire la base à chaque fois.</summary>
        private Task<SiteModeSetting?> CurrentAsync() => _cache.GetOrCreateAsync(CacheKey, e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10);
            return _modes.GetCurrentAsync();
        });

        private string? Who => User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name;

        /// <summary>
        /// Signal de présence d'un visiteur (toutes les 30 s sur le site, toutes les 8 s en file). Renvoie s'il peut entrer,
        /// sinon son rang dans la file et le nombre de personnes qui attendent.
        /// </summary>
        [HttpPost("api/site/presence")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Entrée autorisée, ou rang dans la file d'attente")]
        [SwaggerResponse(400, "Identifiant de visiteur invalide")]
        public async Task<IActionResult> Presence([FromBody] PresenceRequest request)
        {
            var id = request.VisitorId?.Trim() ?? "";
            if (id.Length is < 8 or > 64 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                return BadRequest(new { message = "Identifiant de visiteur invalide." });
            Response.Headers.CacheControl = "no-store";
            var s = await CurrentAsync();
            var r = _room.Check(id, s?.WaitingRoomEnabled ?? false, s?.WaitingRoomCapacity ?? WaitingRoomRules.DefaultCapacity, DateTime.UtcNow);
            return Ok(new { admitted = r.Admitted, position = r.Position, waiting = r.Waiting, enabled = s?.WaitingRoomEnabled ?? false });
        }

        [HttpPut("api/admin/site/waiting-room")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Mode)]
        [SwaggerResponse(200, "Salle d'attente enregistrée")]
        [SwaggerResponse(400, "Nombre de places hors limites")]
        public async Task<IActionResult> UpdateWaitingRoom([FromBody] WaitingRoomRequest request)
        {
            if (request.Capacity is < WaitingRoomRules.MinCapacity or > WaitingRoomRules.MaxCapacity)
                return BadRequest(new { message = $"Le nombre de places doit être entre {WaitingRoomRules.MinCapacity} et {WaitingRoomRules.MaxCapacity:N0}." });
            var current = await _modes.GetCurrentAsync();
            var saved = await _modes.AddAsync(new SiteModeSetting
            {
                Mode = current?.Mode ?? SiteModes.Open,
                Message = current?.Message,
                ReopenAt = current?.ReopenAt,
                ChangedBy = Who,
                WaitingRoomEnabled = request.Enabled,
                WaitingRoomCapacity = request.Capacity,
            });
            _cache.Remove(CacheKey);
            return Ok(WaitingRoomView(saved));
        }

        private object WaitingRoomView(SiteModeSetting? s)
        {
            var (active, waiting) = _room.Counts(DateTime.UtcNow);
            return new
            {
                enabled = s?.WaitingRoomEnabled ?? false,
                capacity = s?.WaitingRoomCapacity ?? WaitingRoomRules.DefaultCapacity,
                active, waiting,
            };
        }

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
            return Ok(new { current = Public(history.FirstOrDefault()), history, waitingRoom = WaitingRoomView(history.FirstOrDefault()) });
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
            var current = await _modes.GetCurrentAsync();   // la salle d'attente garde son réglage
            var saved = await _modes.AddAsync(new SiteModeSetting
            {
                Mode = request.Mode,
                Message = request.Message,
                ReopenAt = request.ReopenAt,
                ChangedBy = Who,
                WaitingRoomEnabled = current?.WaitingRoomEnabled ?? false,
                WaitingRoomCapacity = current?.WaitingRoomCapacity ?? WaitingRoomRules.DefaultCapacity,
            });
            _cache.Remove(CacheKey);
            return Ok(Public(saved));
        }

        private static object Public(SiteModeSetting? s)
        {
            var mode = s?.Mode ?? SiteModes.Open;
            return new { mode, message = s?.Message, reopenAt = s?.ReopenAt, canBuy = SiteModes.CanBuy(mode), changedAt = s?.ChangedAt,
                waitingRoom = s?.WaitingRoomEnabled ?? false };
        }
    }
}
