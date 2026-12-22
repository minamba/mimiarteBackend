using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Social;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;
using Mimiarte.Security;

namespace Mimiarte.Api.Controllers
{
    /// <summary>Corps envoyé par le front (heure de Paris, saisie de l'admin).</summary>
    public sealed record SocialPostBody(string Kind, DateTime ScheduledAtParis, int? ArtworkId,
        List<string>? MediaUrls, string? Caption, string? Hashtags, string? Network = null, string? Title = null,
        string? Label = null, string? Owner = null, string? Reference = null, string? Notes = null, string? Status = null);

    public sealed record SocialRejectBody(string? Reason);
    public sealed record SocialStatusBody(string Status, string? Permalink, string? MediaId, string? ContentHash = null);
    /// <summary>Validation : empreinte du contenu affiché (champ contentHash de la fiche lue).</summary>
    public sealed record SocialApproveBody(string? ContentHash);
    public sealed record SocialMoveBody(DateTime ScheduledAtParis);
    public sealed record SocialScheduleBody(DateTime? ScheduledAtParis);
    public sealed record SocialLinkBody(string? Permalink, string? MediaId);
    public sealed record SocialLabelBody(string Name, string Color);

    /// <summary>
    /// Admin · Réseaux. Droit « reseaux » : stats et planning ; droit « reseaux-validation » (super-admin d'office) :
    /// passer à « Prêt » ou refuser. Le jeton Meta ne quitte jamais le serveur. Erreurs : <c>{ code, message }</c>.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    public class SocialController : Controller
    {
        private readonly SocialPlanningService _planning;
        private readonly InstagramStatsService _stats;
        private readonly InstagramOptions _options;
        private readonly IEnumerable<ISocialConnector> _connectors;

        public SocialController(SocialPlanningService planning, InstagramStatsService stats, IOptions<InstagramOptions> options,
            IEnumerable<ISocialConnector> connectors)
        { _planning = planning; _stats = stats; _options = options.Value; _connectors = connectors; }

        private string Who => User.Identity?.Name ?? User.FindFirst("email")?.Value ?? "admin";
        private CancellationToken Ct => HttpContext.RequestAborted;

        private async Task<bool> CanValidateAsync()
        {
            var reader = HttpContext.RequestServices.GetRequiredService<IAdminAccessReader>();
            var profile = await reader.GetProfileAsync(User, Ct);
            return profile?.Has(AdminPermissions.ReseauxValidation) == true;
        }

        // ------------------------------------------------------------------ réseaux et stats

        /// <summary>Barre d'icônes : Facebook, Instagram, X, YouTube, TikTok (connecté ou « Compte à connecter »).</summary>
        [HttpGet("api/admin/social/networks")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Networks() => Ok(new
        {
            canValidate = await CanValidateAsync(),
            publishMode = _options.IsRealPublishing ? "reel" : "essai",
            networks = SocialNetworks.All.Select(n =>
            {
                var c = _connectors.FirstOrDefault(x => x.Info.Key == n.Key);
                return new
                {
                    n.Key, n.Name, n.Short, kinds = n.Kinds.Select(k => k.ToString()), connectHint = n.ConnectHint,
                    connected = c?.IsConnected == true, canPublish = c?.CanPublish == true,
                };
            }),
            statuses = SocialPostStatus.All.Select(s => new { code = s, label = SocialPostStatus.Label(s) }),
        });

        [HttpGet("api/admin/social/instagram/overview")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Overview([FromQuery] int days = 28, [FromQuery] bool refresh = false)
        {
            if (refresh) _stats.ClearCache();
            return Ok(await _stats.GetOverviewAsync(days, refresh, Ct));
        }

        /// <summary>Miniature gardée en base (stories expirées chez Meta).</summary>
        [HttpGet("api/admin/social/instagram/media/{mediaId}/thumbnail")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Thumbnail(string mediaId, [FromServices] ISocialPostStore store)
        {
            var s = await store.GetMediaSnapshotAsync(SocialNetworks.Instagram, mediaId, Ct);
            if (s?.Thumbnail is not { Length: > 0 } || s.ThumbnailType is null)
                return NotFound(new { code = "MINIATURE_ABSENTE", message = "Pas de miniature gardée pour cette publication." });
            return File(s.Thumbnail, s.ThumbnailType);
        }

        [HttpGet("api/admin/social/best-times")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> BestTimes()
        {
            var (slots, note) = await _stats.BestTimesAsync(Ct);
            return Ok(new
            {
                note,
                slots = slots.Select(s => new { parisTime = s.ParisTime.ToString("yyyy-MM-ddTHH:mm"), s.Score, s.Reason }),
            });
        }

        // ------------------------------------------------------------------ planning

        [HttpGet("api/admin/social/posts")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> List([FromQuery] DateTime? from, [FromQuery] DateTime? to) =>
            Ok((await _planning.ListAsync(from, to, Ct)).Select(ToDto));

        [HttpGet("api/admin/social/posts/{id:int}")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Get(int id)
        {
            var p = await _planning.GetAsync(id, Ct);
            if (p is null) return NotFound(new { code = "PUBLICATION_ABSENTE", message = "Publication introuvable." });
            return Ok(new { post = ToDto(p), events = await _planning.EventsAsync(id, Ct) });
        }

        [HttpPost("api/admin/social/posts")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Create([FromBody] SocialPostBody body)
        {
            if (!TryInput(body, out var input, out var bad)) return bad!;
            var status = body.Status is null ? null : SocialPostStatus.Parse(body.Status);
            return ToResult(await _planning.CreateAsync(input!, Who, Ct, status ?? SocialPostStatus.Draft));
        }

        [HttpPut("api/admin/social/posts/{id:int}")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Update(int id, [FromBody] SocialPostBody body)
        {
            if (!TryInput(body, out var input, out var bad)) return bad!;
            return ToResult(await _planning.UpdateAsync(id, input!, Who, Ct));
        }

        [HttpDelete("api/admin/social/posts/{id:int}")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Delete(int id)
        {
            var r = await _planning.DeleteAsync(id, Who, Ct);
            return r.Ok ? NoContent() : Error(r.Code, r.Message);
        }

        /// <summary>Boutons d'état de la fiche : Idée, Prévu, Prêt (droit reseaux-validation), Publié, Annulé.</summary>
        [HttpPost("api/admin/social/posts/{id:int}/status")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> SetStatus(int id, [FromBody] SocialStatusBody body)
        {
            var target = SocialPostStatus.Parse(body?.Status) ?? body?.Status ?? "";
            var canValidate = target == SocialPostStatus.Approved && await CanValidateAsync();
            return ToResult(await _planning.SetStatusAsync(id, target, Who, canValidate, body?.Permalink, body?.MediaId, body?.ContentHash, Ct));
        }

        [HttpPost("api/admin/social/posts/{id:int}/move")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Move(int id, [FromBody] SocialMoveBody body) =>
            ToResult(await _planning.MoveAsync(id, body.ScheduledAtParis, Who, Ct));

        [HttpPost("api/admin/social/posts/{id:int}/approve")]
        [RequirePermission(AdminPermissions.ReseauxValidation)]
        public async Task<IActionResult> Approve(int id, [FromBody] SocialApproveBody? body) =>
            ToResult(await _planning.ApproveAsync(id, Who, body?.ContentHash, Ct));

        [HttpPost("api/admin/social/posts/{id:int}/reject")]
        [RequirePermission(AdminPermissions.ReseauxValidation)]
        public async Task<IActionResult> Reject(int id, [FromBody] SocialRejectBody body) =>
            ToResult(await _planning.RejectAsync(id, Who, body?.Reason ?? "", Ct));

        [HttpPost("api/admin/social/posts/{id:int}/schedule")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Schedule(int id, [FromBody] SocialScheduleBody? body) =>
            ToResult(await _planning.ScheduleAsync(id, Who, Ct, body?.ScheduledAtParis));

        [HttpPost("api/admin/social/posts/{id:int}/unschedule")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Unschedule(int id) => ToResult(await _planning.UnscheduleAsync(id, Who, Ct));

        [HttpPost("api/admin/social/posts/{id:int}/retry")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Retry(int id) => ToResult(await _planning.RetryAsync(id, Who, Ct));

        [HttpPost("api/admin/social/posts/{id:int}/link")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Link(int id, [FromBody] SocialLinkBody body) =>
            ToResult(await _planning.SetLinkAsync(id, Who, body?.Permalink, body?.MediaId, Ct));

        /// <summary>Import CSV (texte brut, 1 Mo au plus) : Idée ou Prévu seulement.</summary>
        [HttpPost("api/admin/social/posts/import")]
        [RequirePermission(AdminPermissions.Reseaux)]
        [Consumes("text/csv", "text/plain")]
        [RequestSizeLimit(SocialCsv.MaxBytes + 1024)]
        public async Task<IActionResult> Import()
        {
            using var reader = new StreamReader(Request.Body, System.Text.Encoding.UTF8);
            return Ok(await _planning.ImportCsvAsync(await reader.ReadToEndAsync(Ct), Who, Ct));
        }

        /// <summary>« Générer les Reels d'une collection » : une Idée par œuvre (aucune génération payante ici).</summary>
        [HttpPost("api/admin/social/posts/bulk-ideas")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> BulkIdeas([FromBody] BulkIdeasRequest body) => Ok(await _planning.CreateIdeasAsync(body, Who, Ct));

        // ------------------------------------------------------------------ étiquettes

        [HttpGet("api/admin/social/labels")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> Labels() => Ok(await _planning.LabelsAsync(Ct));

        [HttpPost("api/admin/social/labels")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> AddLabel([FromBody] SocialLabelBody b) => LabelResult(await _planning.SaveLabelAsync(new SocialLabel(0, b.Name, b.Color), Ct));

        [HttpPut("api/admin/social/labels/{id:int}")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> UpdateLabel(int id, [FromBody] SocialLabelBody b) => LabelResult(await _planning.SaveLabelAsync(new SocialLabel(id, b.Name, b.Color), Ct));

        [HttpDelete("api/admin/social/labels/{id:int}")]
        [RequirePermission(AdminPermissions.Reseaux)]
        public async Task<IActionResult> DeleteLabel(int id) => await _planning.DeleteLabelAsync(id, Ct) ? NoContent()
            : NotFound(new { code = "ETIQUETTE_ABSENTE", message = "Étiquette introuvable." });

        // ------------------------------------------------------------------ outils

        public static object ToDto(SocialPost p) => new
        {
            p.Id, p.Network, kind = p.Kind.ToString(), p.Title, p.ScheduledAtUtc,
            scheduledAtParis = SocialRules.UtcToParis(p.ScheduledAtUtc).ToString("yyyy-MM-ddTHH:mm"),
            p.ArtworkId, p.MediaUrls, p.Caption, p.Hashtags, p.Label, p.Owner, p.Reference, p.Notes,
            p.Status, statusLabel = SocialPostStatus.Label(p.Status), p.ApprovedBy, p.ApprovedAtUtc,
            approvalValid = p.ApprovedHash is not null && p.ApprovedHash == p.ContentHash(),
            // Empreinte du contenu affiché : renvoyée telle quelle avec « Prêt » (refus ETAT_CHANGE si elle a changé).
            contentHash = p.ContentHash(),
            p.Permalink, p.IgMediaId, p.LastError, p.Attempts, p.CreatedAtUtc, p.UpdatedAtUtc,
        };

        internal static bool TryInput(SocialPostBody? b, out SocialPostInput? input, out IActionResult? bad)
        {
            input = null; bad = null;
            var kind = b is null ? null : SocialCsv.ParseKind(b.Kind);
            if (b is null || kind is null)
            {
                bad = new BadRequestObjectResult(new { code = "TYPE_INVALIDE", message = "Format attendu : Post, Reel, Carrousel, Story, Vidéo, Tweet ou Short." });
                return false;
            }
            input = new SocialPostInput(kind.Value, b.ScheduledAtParis, b.ArtworkId, b.MediaUrls ?? new List<string>(), b.Caption,
                b.Hashtags, string.IsNullOrWhiteSpace(b.Network) ? SocialNetworks.Instagram : b.Network.Trim().ToLowerInvariant(),
                b.Title, b.Label, b.Owner, b.Reference, b.Notes);
            return true;
        }

        private IActionResult ToResult(ServiceResult<SocialPost> r) => r.Ok ? Ok(ToDto(r.Value!)) : Error(r.Code, r.Message);

        private IActionResult LabelResult(ServiceResult<SocialLabel> r) => r.Ok ? Ok(r.Value) : Error(r.Code, r.Message);

        internal static IActionResult Error(string? code, string? message) => code switch
        {
            "PUBLICATION_ABSENTE" or "ETIQUETTE_ABSENTE" => new NotFoundObjectResult(new { code, message }),
            "ETAT_CHANGE" => new ConflictObjectResult(new { code, message }),
            "DROIT_MANQUANT" => new ObjectResult(new { code, message }) { StatusCode = StatusCodes.Status403Forbidden },
            _ => new BadRequestObjectResult(new { code, message }),
        };
    }

    /// <summary>
    /// API de SERVICE du planning (équipe serveur : idées en masse, programmation par le responsable des réseaux,
    /// lien après publication). En-tête <c>X-Mimiarte-Service-Key</c> = SOCIAL_SERVICE_KEY du serveur (≥ 32 car.).
    /// Ne peut JAMAIS passer une publication à « Prêt » : la validation reste à Min's.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    public class SocialServiceController : Controller
    {
        public const string Header = "X-Mimiarte-Service-Key";
        public const string Robot = "service-equipe";
        private readonly SocialPlanningService _planning;
        private readonly SocialServiceKeyOptions _key;

        public SocialServiceController(SocialPlanningService planning, IOptions<SocialServiceKeyOptions> key)
        { _planning = planning; _key = key.Value; }

        private CancellationToken Ct => HttpContext.RequestAborted;
        private bool Allowed => _key.IsValid(Request.Headers[Header].FirstOrDefault());
        private static IActionResult Denied() => new UnauthorizedObjectResult(new { code = "CLE_SERVICE_INVALIDE", message = "Clé de service absente ou invalide." });

        [HttpGet("api/service/social/posts")]
        public async Task<IActionResult> List([FromQuery] DateTime? from, [FromQuery] DateTime? to) =>
            !Allowed ? Denied() : Ok((await _planning.ListAsync(from, to, Ct)).Select(SocialController.ToDto));

        [HttpPost("api/service/social/posts")]
        public async Task<IActionResult> Create([FromBody] SocialPostBody body)
        {
            if (!Allowed) return Denied();
            if (!SocialController.TryInput(body, out var input, out var bad)) return bad!;
            var status = body.Status is null ? SocialPostStatus.Draft : SocialPostStatus.Parse(body.Status);
            var r = await _planning.CreateAsync(input!, Robot, Ct, status ?? "?");
            return r.Ok ? Ok(SocialController.ToDto(r.Value!)) : SocialController.Error(r.Code, r.Message);
        }

        [HttpPut("api/service/social/posts/{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] SocialPostBody body)
        {
            if (!Allowed) return Denied();
            if (!SocialController.TryInput(body, out var input, out var bad)) return bad!;
            var r = await _planning.UpdateAsync(id, input!, Robot, Ct);
            return r.Ok ? Ok(SocialController.ToDto(r.Value!)) : SocialController.Error(r.Code, r.Message);
        }

        [HttpPost("api/service/social/posts/bulk-ideas")]
        public async Task<IActionResult> BulkIdeas([FromBody] BulkIdeasRequest body) =>
            !Allowed ? Denied() : Ok(await _planning.CreateIdeasAsync(body, Robot, Ct));

        /// <summary>Prêt → Programmé à la date et l'heure choisies (heure de Paris) par le responsable des réseaux.</summary>
        [HttpPost("api/service/social/posts/{id:int}/schedule")]
        public async Task<IActionResult> Schedule(int id, [FromBody] SocialScheduleBody body)
        {
            if (!Allowed) return Denied();
            var r = await _planning.ScheduleAsync(id, Robot, Ct, body?.ScheduledAtParis);
            return r.Ok ? Ok(SocialController.ToDto(r.Value!)) : SocialController.Error(r.Code, r.Message);
        }

        /// <summary>Après publication : lien et id, ou passage à « Publié » d'une publication validée.</summary>
        [HttpPost("api/service/social/posts/{id:int}/published")]
        public async Task<IActionResult> Published(int id, [FromBody] SocialLinkBody body)
        {
            if (!Allowed) return Denied();
            var cur = await _planning.GetAsync(id, Ct);
            var r = cur?.Status == SocialPostStatus.Published
                ? await _planning.SetLinkAsync(id, Robot, body?.Permalink, body?.MediaId, Ct)
                : await _planning.MarkPublishedAsync(id, Robot, body?.Permalink, body?.MediaId, Ct);
            return r.Ok ? Ok(SocialController.ToDto(r.Value!)) : SocialController.Error(r.Code, r.Message);
        }
    }
}
