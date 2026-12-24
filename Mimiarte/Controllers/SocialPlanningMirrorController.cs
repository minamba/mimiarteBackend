using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Social;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Social;
using Mimiarte.Security;

namespace Mimiarte.Api.Controllers
{
    /// <summary>Lecture admin de l'image du planning automatique (mini cards IG et FB du calendrier).</summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    public class SocialPlanningMirrorController : Controller
    {
        private readonly PlanningMirrorService _mirror;
        public SocialPlanningMirrorController(PlanningMirrorService mirror) => _mirror = mirror;

        [HttpGet("api/admin/social/planning-mirror")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Get() => Ok(ToDto(await _mirror.GetAsync(HttpContext.RequestAborted)));

        internal static object ToDto(PlanningMirrorRecord? r) => r is null
            ? new { synced = false, sourceSha256 = (string?)null, generatedAtUtc = (DateTime?)null, receivedAtUtc = (DateTime?)null,
                items = (IReadOnlyList<PlanningMirrorItem>)Array.Empty<PlanningMirrorItem>() }
            : new { synced = true, sourceSha256 = (string?)r.SourceSha256, r.GeneratedAtUtc, receivedAtUtc = (DateTime?)r.ReceivedAtUtc, items = r.Items };
    }

    /// <summary>
    /// API de SERVICE (synchro-planning.py du VPS, en-tête X-Mimiarte-Service-Key). N'écrit QUE l'image
    /// (social_planning_mirror) : aucune publication, aucun changement d'état d'une fiche social_posts.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    public class SocialPlanningMirrorServiceController : Controller
    {
        private readonly PlanningMirrorService _mirror;
        private readonly SocialServiceKeyOptions _key;

        public SocialPlanningMirrorServiceController(PlanningMirrorService mirror, IOptions<SocialServiceKeyOptions> key)
        { _mirror = mirror; _key = key.Value; }

        private bool Allowed => _key.IsValid(Request.Headers[SocialServiceController.Header].FirstOrDefault());
        private static IActionResult Denied() => new UnauthorizedObjectResult(new { code = "CLE_SERVICE_INVALIDE", message = "Clé de service absente ou invalide." });

        [HttpGet("api/service/social/planning-mirror")]
        public async Task<IActionResult> Get() =>
            !Allowed ? Denied() : Ok(SocialPlanningMirrorController.ToDto(await _mirror.GetAsync(HttpContext.RequestAborted)));

        [HttpPut("api/service/social/planning-mirror")]
        [RequestSizeLimit(PlanningMirrorRules.MaxBodyBytes)]
        public async Task<IActionResult> Put([FromBody] PlanningMirrorSnapshot? body)
        {
            if (!Allowed) return Denied();
            var r = await _mirror.PutAsync(body, HttpContext.RequestAborted);
            if (!r.Ok) return BadRequest(new { code = r.Code, message = r.Message });
            return Ok(new { changed = r.Changed, sourceSha256 = r.Record?.SourceSha256, itemCount = r.Record?.Items.Count ?? 0,
                receivedAtUtc = r.Record?.ReceivedAtUtc });
        }
    }
}
