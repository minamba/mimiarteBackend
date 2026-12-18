using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Exhibitions;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Exhibitions;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Expositions virtuelles. Public : l'exposition résolue d'une collection (jamais un brouillon, jamais une œuvre
    /// non publiée). Admin (droit « expositions ») : liste, fiche, import du JSON, publication / retrait, réglages.
    /// Erreurs : <c>{ code, message }</c> (EXPOSITION_ABSENTE, EXPOSITION_DEJA_PUBLIEE, REGLAGES_INVALIDES…).
    /// </summary>
    [ApiController]
    public class ExhibitionsController : Controller
    {
        private readonly ExhibitionService _service;

        public ExhibitionsController(ExhibitionService service) => _service = service;

        // ------------------------------------------------------------------ public

        [HttpGet("api/exhibitions/collection/{collectionSlug}")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Exposition résolue, réglages fusionnés et œuvres publiées de la collection")]
        [SwaggerResponse(404, "EXPOSITION_ABSENTE, message neutre « Exposition indisponible » (raison au journal et dans l'admin)")]
        public async Task<IActionResult> GetForCollection(string collectionSlug)
        {
            var result = await _service.ResolveForCollectionAsync(collectionSlug, HttpContext.RequestAborted);
            if (!result.Ok) return ToResult(result);
            // Textes des œuvres dans la langue du visiteur, comme GET api/artworks.
            await HttpContext.RequestServices.GetRequiredService<Mimiarte.Api.Services.Translations.TranslationService>()
                .LocalizeAsync(result.Value!.Artworks, Mimiarte.Domain.Translations.SiteLanguages.FromHeader(Request.Headers.AcceptLanguage),
                    HttpContext.RequestAborted);
            return Ok(result.Value);
        }

        // ------------------------------------------------------------------ admin

        [HttpGet("api/admin/exhibitions")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(200, "Expositions et, pour chaque collection, l'exposition qu'elle reçoit (ou la raison de l'absence)")]
        public async Task<IActionResult> List() => Ok(await _service.ListAsync(HttpContext.RequestAborted));

        [HttpGet("api/admin/exhibitions/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        public async Task<IActionResult> Get(int id) => ToResult(await _service.GetAsync(id, HttpContext.RequestAborted));

        [HttpPut("api/admin/exhibitions/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(400, "Titre, collection ou réglages invalides")]
        [SwaggerResponse(409, "EXPOSITION_DEJA_PUBLIEE ou TRANSITION_INTERDITE")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateExhibitionRequest request)
            => ToResult(await _service.UpdateAsync(id, request, CurrentUser(), HttpContext.RequestAborted));

        /// <summary>Corps = JSON de l'exposition (≤ 1 Mo). Idempotent par « exhibitionId ».</summary>
        [HttpPost("api/admin/exhibitions/import")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [RequestSizeLimit(ExhibitionImport.MaxBytes + 64 * 1024)]
        [SwaggerResponse(201, "Exposition créée en brouillon")]
        [SwaggerResponse(200, "Exposition existante : configuration mise à jour, état inchangé")]
        [SwaggerResponse(400, "IMPORT_INVALIDE")]
        public async Task<IActionResult> Import([FromBody] JsonNode? body)
            => ToResult(await _service.ImportAsync(body?.ToJsonString(), CurrentUser(), HttpContext.RequestAborted));

        [HttpPost("api/admin/exhibitions/{id:int}/publish")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(409, "EXPOSITION_DEJA_PUBLIEE")]
        public async Task<IActionResult> Publish(int id)
            => ToResult(await _service.PublishAsync(id, CurrentUser(), HttpContext.RequestAborted));

        [HttpPost("api/admin/exhibitions/{id:int}/withdraw")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(409, "TRANSITION_INTERDITE (brouillon jamais publié)")]
        public async Task<IActionResult> Withdraw(int id)
            => ToResult(await _service.WithdrawAsync(id, CurrentUser(), HttpContext.RequestAborted));

        [HttpGet("api/admin/collections/{id:int}/exhibition-settings")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        public async Task<IActionResult> GetSettings(int id)
            => ToResult(await _service.GetCollectionSettingsAsync(id, HttpContext.RequestAborted));

        [HttpPut("api/admin/collections/{id:int}/exhibition-settings")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(400, "REGLAGES_INVALIDES : valeur hors des listes fermées du JSON")]
        public async Task<IActionResult> SaveSettings(int id, [FromBody] JsonObject? settings)
            => ToResult(await _service.SaveCollectionSettingsAsync(id, settings, CurrentUser(), HttpContext.RequestAborted));

        // ------------------------------------------------------------------ outils

        private string? CurrentUser() => User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name;

        private IActionResult ToResult<T>(ExhibitionResult<T> result)
            => result.Ok
                ? StatusCode(result.HttpStatus, result.Value)
                : StatusCode(result.HttpStatus, new { code = result.Code, message = result.Message });
    }
}
