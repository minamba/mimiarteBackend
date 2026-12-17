using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Translations;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Translations;
using Mimiarte.Security;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Traductions d'une œuvre ou d'une collection (admin) : les voir, en corriger une à la main (gardée tant que le
    /// français ne change pas), tout relancer.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [Route("api/admin/translations")]
    public class AdminTranslationsController : ControllerBase
    {
        public record ManualRequest(string? Value);

        private readonly TranslationService _service;
        private readonly IContentTranslationRepository _repo;
        private readonly ILogger<AdminTranslationsController> _logger;

        public AdminTranslationsController(TranslationService service, IContentTranslationRepository repo, ILogger<AdminTranslationsController> logger)
        {
            _service = service;
            _repo = repo;
            _logger = logger;
        }

        private async Task<bool> AllowedAsync(string kind, CancellationToken ct)
        {
            var profile = await HttpContext.RequestServices.GetRequiredService<IAdminAccessReader>().GetProfileAsync(User, ct);
            return kind switch
            {
                ContentKinds.Artwork => profile.Has(AdminPermissions.Oeuvres),
                ContentKinds.Collection => profile.Has(AdminPermissions.Collections),
                _ => false,
            };
        }

        [HttpGet("{kind}/{id:int}")]
        public async Task<IActionResult> Get(string kind, int id, CancellationToken ct)
        {
            if (!ContentKinds.IsValid(kind)) return NotFound();
            if (!await AllowedAsync(kind, ct)) return Forbid();
            var source = await _service.DraftSourceAsync(kind, id);
            if (source == null) return NotFound(new { message = "Contenu introuvable." });
            var rows = await _repo.GetAllAsync(kind, id, ct);
            var published = await _service.SourceAsync(kind, id) != null;
            return Ok(new
            {
                published,
                source = source.Fields,
                languages = SiteLanguages.Targets.Select(lang => new
                {
                    lang,
                    name = SiteLanguages.Names[lang],
                    fields = source.Fields.Select(f =>
                    {
                        var row = rows.FirstOrDefault(r => r.Lang == lang && r.Field == f.Key);
                        return new
                        {
                            field = f.Key,
                            value = row?.Value,
                            manual = row?.IsManual ?? false,
                            outdated = row != null && row.SourceHash != SiteLanguages.Hash(f.Value),
                            updatedAt = row?.UpdatedAt,
                        };
                    }),
                }),
            });
        }

        [HttpPut("{kind}/{id:int}/{lang}/{field}")]
        public async Task<IActionResult> SetManual(string kind, int id, string lang, string field, [FromBody] ManualRequest r, CancellationToken ct)
        {
            if (!ContentKinds.IsValid(kind)) return NotFound();
            if (!await AllowedAsync(kind, ct)) return Forbid();
            if (string.IsNullOrWhiteSpace(r.Value)) return BadRequest(new { message = "La traduction ne peut pas être vide." });
            if (r.Value.Length > 4000) return BadRequest(new { message = "Texte trop long." });
            return await _service.SetManualAsync(kind, id, lang, field, r.Value, ct)
                ? Ok(new { saved = true })
                : BadRequest(new { message = "Champ ou langue inconnu." });
        }

        /// <summary>Relance la traduction automatique de tout le contenu (les corrections manuelles sont remplacées).</summary>
        [HttpPost("{kind}/{id:int}/retranslate")]
        public async Task<IActionResult> Retranslate(string kind, int id, CancellationToken ct)
        {
            if (!ContentKinds.IsValid(kind)) return NotFound();
            if (!await AllowedAsync(kind, ct)) return Forbid();
            try
            {
                if (await _service.SourceAsync(kind, id) == null)
                    return BadRequest(new { message = "Une œuvre est traduite à sa mise en ligne : publiez-la d’abord." });
                var count = await _service.SyncAsync(kind, id, force: true, ct, includeManual: true);
                return Ok(new { translated = count });
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
            {
                _logger.LogWarning(ex, "Retraduction de {Kind} {Id} impossible.", kind, id);
                return StatusCode(502, new { message = $"Traduction impossible : {ex.Message}" });
            }
        }
    }
}
