using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Analytics;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Analytics;
using Mimiarte.Domain.Repositories;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Fréquentation du site.
    /// - Mesure maison, sans cookie ni IP conservée (exemptée de consentement) : le site envoie chaque page vue et événement.
    /// - Configuration publique de Google Analytics 4 (chargé par le site seulement après accord du visiteur).
    /// - Chiffres pour l'admin : visiteurs, sources, pays, pages, œuvres, appareils, entonnoir de vente.
    /// </summary>
    [ApiController]
    public class AnalyticsController : Controller
    {
        private const int MaxBodyBytes = 8 * 1024;
        private static readonly JsonSerializerOptions BodyJson = new(JsonSerializerDefaults.Web);

        private readonly AnalyticsCollector _collector;
        private readonly IAnalyticsRepository _repository;
        private readonly GeoIpService _geo;
        private readonly AnalyticsOptions _options;

        public AnalyticsController(AnalyticsCollector collector, IAnalyticsRepository repository, GeoIpService geo, IOptions<AnalyticsOptions> options)
        {
            _collector = collector;
            _repository = repository;
            _geo = geo;
            _options = options.Value;
        }

        /// <summary>
        /// Page vue ou événement. Corps JSON, envoyé en « text/plain » par navigator.sendBeacon (pas de requête préalable CORS).
        /// Répond toujours 204 : le site n'a rien à faire de la réponse.
        /// </summary>
        [HttpPost("api/analytics/hit")]
        [AllowAnonymous]
        [SwaggerResponse(204, "Reçu (enregistré, ou ignoré s'il s'agit d'un robot ou de l'équipe)")]
        public async Task<IActionResult> Hit(CancellationToken ct)
        {
            var hit = await ReadBodyAsync(ct);
            if (hit != null) await _collector.RecordAsync(hit, HttpContext, ct);
            return NoContent();
        }

        /// <summary>Identifiant Google Analytics 4 (null : Google Analytics désactivé, pas de bandeau cookies).</summary>
        [HttpGet("api/analytics/config")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Réglages publics de la mesure d'audience")]
        public IActionResult Config()
        {
            Response.Headers.CacheControl = "public, max-age=300";
            return Ok(new { googleMeasurementId = MeasurementId(), clarityProjectId = ClarityId() });
        }

        /// <param name="period">Nombre de jours jusqu'à aujourd'hui inclus : 7, 30 (défaut), 90 ou 365.</param>
        /// <param name="from">Premier jour (AAAA-MM-JJ), à la place de period.</param>
        /// <param name="to">Dernier jour (AAAA-MM-JJ), aujourd'hui par défaut.</param>
        [HttpGet("api/admin/analytics")]
        [Authorize(Roles = Roles.Admin)]
        [RequirePermission(AdminPermissions.Frequentation)]
        [SwaggerResponse(200, "Chiffres de la période et évolution par rapport à la période précédente")]
        [SwaggerResponse(400, "Période invalide")]
        [SwaggerResponse(401, "Non connecté")]
        [SwaggerResponse(403, "Rôle Admin requis")]
        public async Task<IActionResult> Report([FromQuery] int? period, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct)
        {
            var today = AnalyticsCollector.DayOf(DateTime.UtcNow, _options.TimeZone);
            DateOnly start, end;
            if (from.HasValue)
            {
                start = from.Value;
                end = to ?? today;
                if (end < start) return BadRequest(new { message = "La date de fin doit suivre la date de début." });
                if (end.DayNumber - start.DayNumber > 800) return BadRequest(new { message = "Période trop longue (800 jours au plus)." });
            }
            else
            {
                var days = Math.Clamp(period ?? 30, 1, 800);
                end = today;
                start = today.AddDays(1 - days);
            }
            var length = end.DayNumber - start.DayNumber + 1;
            var previousEnd = start.AddDays(-1);
            var previousStart = previousEnd.AddDays(1 - length);

            var report = await _repository.GetReportAsync(start, end, ct, _options.TimeZone);
            var previous = await _repository.GetTotalsAsync(previousStart, previousEnd, ct);
            var measurementId = MeasurementId();

            return Ok(new
            {
                from = report.From,
                to = report.To,
                days = length,
                previous = new { from = previousStart, to = previousEnd, totals = previous },
                totals = report.Totals,
                series = FillDays(report.Days, start, end),
                channels = report.Channels,
                referrers = report.Referrers,
                campaigns = report.Campaigns,
                countries = report.Countries,
                devices = report.Devices,
                pages = report.Pages,
                artworks = report.Artworks,
                exhibitions = report.Exhibitions,
                funnel = report.Funnel,
                hours = report.Hours,
                recentVisits = report.RecentVisits,
                excluded = report.Excluded,
                timeZone = _options.TimeZone,
                googleAnalytics = new { configured = measurementId != null, measurementId },
                clarity = new { configured = ClarityId() != null, projectId = ClarityId() },
                geoIp = new { available = _geo.Available, attribution = GeoIpService.Attribution, path = _geo.Path, problem = _geo.LastProblem, lastAttemptAt = _geo.LastAttemptAt },
                retentionMonths = Math.Clamp(_options.RetentionMonths, 1, 25),
            });
        }

        // Courbe continue : un point par jour, à zéro les jours sans visite.
        private static IEnumerable<AnalyticsDay> FillDays(IReadOnlyList<AnalyticsDay> days, DateOnly start, DateOnly end)
        {
            var byDay = days.ToDictionary(d => d.Day);
            for (var d = start; d <= end; d = d.AddDays(1))
                yield return byDay.TryGetValue(d, out var v) ? v : new AnalyticsDay(d, 0, 0);
        }

        private string? ClarityId()
        {
            var id = _options.ClarityProjectId?.Trim();
            // Identifiant Clarity : lettres et chiffres seulement (il finit dans l'adresse d'un script).
            return string.IsNullOrEmpty(id) || !id.All(char.IsLetterOrDigit) ? null : id;
        }

        private string? MeasurementId()
        {
            var id = _options.GoogleMeasurementId?.Trim();
            return string.IsNullOrEmpty(id) ? null : id;
        }

        private async Task<AnalyticsHitRequest?> ReadBodyAsync(CancellationToken ct)
        {
            if (Request.ContentLength is > MaxBodyBytes) return null;
            var buffer = new byte[MaxBodyBytes + 1];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = await Request.Body.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
            if (read == 0 || read > MaxBodyBytes) return null;
            try
            {
                return JsonSerializer.Deserialize<AnalyticsHitRequest>(Encoding.UTF8.GetString(buffer, 0, read), BodyJson);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
