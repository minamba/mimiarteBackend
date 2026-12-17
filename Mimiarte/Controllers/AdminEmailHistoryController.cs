using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Mimiarte.Emails;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// « HISTORIQUE DES E-MAILS » (School IA, Historique des mails) : quel e-mail est parti vers quelle adresse, quand,
    /// et avec quel statut ; filtres, aperçu, suppression ligne par ligne ou de tout. Droit séparé de l'écriture.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.HistoriqueEmails)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Droit « historique_emails » requis")]
    [Route("api/admin/emails/history")]
    public class AdminEmailHistoryController : Controller
    {
        private readonly IEmailRepository _repo;
        private readonly ILogger<AdminEmailHistoryController> _logger;

        public AdminEmailHistoryController(IEmailRepository repo, ILogger<AdminEmailHistoryController> logger)
        {
            _repo = repo;
            _logger = logger;
        }

        /// <param name="q">Nom, prénom, adresse ou objet.</param>
        /// <param name="from">Premier jour (inclus, heure de Paris).</param>
        /// <param name="to">Dernier jour (inclus, heure de Paris).</param>
        /// <param name="kind">information, promotion, client, test, compte, commande.</param>
        /// <param name="status">envoye, echec.</param>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] string? q, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
            [FromQuery] string? kind, [FromQuery] string? status, CancellationToken ct)
        {
            var (items, total) = await _repo.GetLogsAsync(new EmailLogQuery(
                q,
                from is { } f ? StartOfDay(f) : null,
                to is { } t ? StartOfDay(t.AddDays(1)) : null,
                EmailKinds.All.Contains(kind) ? kind : null,
                EmailStatuses.All.Contains(status) ? status : null,
                5000), ct);
            return Ok(new { total, items });
        }

        /// <summary>Le message tel qu'il est parti (sans les images du modèle). Absent pour les e-mails à lien secret.</summary>
        [HttpGet("{id:long}/preview")]
        [Produces("text/html")]
        public async Task<IActionResult> Preview(long id, CancellationToken ct)
        {
            var html = await _repo.GetLogHtmlAsync(id, ct);
            return html == null
                ? NotFound(new { message = "Aperçu indisponible pour cet e-mail." })
                : Content(EmailLayout.InlineForPreview(html), "text/html; charset=utf-8");
        }

        [HttpDelete("{id:long}")]
        public async Task<IActionResult> Delete(long id, CancellationToken ct) =>
            await _repo.DeleteLogAsync(id, ct) ? NoContent() : NotFound(new { message = "Ligne introuvable." });

        [HttpDelete]
        public async Task<IActionResult> DeleteAll(CancellationToken ct)
        {
            var n = await _repo.DeleteAllLogsAsync(ct);
            _logger.LogWarning("Historique des e-mails vidé par {Admin} : {Count} ligne(s).", User.FindFirst("email")?.Value, n);
            return Ok(new { deleted = n });
        }

        /// <summary>Minuit, heure de Paris, en UTC.</summary>
        public static DateTime StartOfDay(DateOnly day)
        {
            var paris = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Romance Standard Time" : "Europe/Paris");
            return TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), paris);
        }
    }
}
