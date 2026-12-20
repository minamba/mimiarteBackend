using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services;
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

        /// <summary>
        /// Fichier d'une scène GLB (E4). Le serveur de fichiers statiques ne connaît pas l'extension « .glb »
        /// (FileExtensionContentTypeProvider : 404) : cette route publique la sert, sans toucher à Program.cs.
        /// Servi SEULEMENT pour une exposition publiée et sa scène courante (<see cref="ExhibitionService.PublicSceneFileSha256Async"/>),
        /// contrôlé AVANT toute lecture du fichier ; sinon 404 « no-store ». Cache court (une scène peut être retirée) :
        /// <c>public, max-age=300</c> + ETag fort = sha256 complet (If-None-Match → 304) ; lisible en CORS.
        /// </summary>
        [HttpGet("media/expositions/{code}/{file}")]
        [AllowAnonymous]
        [SwaggerResponse(200, "model/gltf-binary")]
        [SwaggerResponse(304, "If-None-Match = ETag (sha256)")]
        [SwaggerResponse(404, "Nom refusé, exposition absente, non publiée ou retirée, ou ancienne scène")]
        public async Task<IActionResult> GetSceneFile(string code, string file, [FromServices] IFileStorageService files)
        {
            if (!SceneCode.IsMatch(code ?? string.Empty) || !SceneFile.IsMatch(file ?? string.Empty)) return SceneNotFound();
            var sha = await _service.PublicSceneFileSha256Async(code!, file!, HttpContext.RequestAborted);
            if (sha == null) return SceneNotFound();
            var bytes = await files.ReadImageAsync($"/media/expositions/{code}/{file}", HttpContext.RequestAborted);
            if (bytes == null) return SceneNotFound();
            Response.Headers["Cache-Control"] = SceneCacheControl;
            Response.Headers["Access-Control-Allow-Origin"] = "*";
            return File(bytes, GlbSceneValidator.ContentType, lastModified: null,
                entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{sha}\""));
        }

        /// <summary>
        /// Scène d'un APERÇU (admin) : exposition dans n'importe quel état, servie seulement avec un jeton signé et non expiré
        /// pour ce code et ce fichier (<see cref="ScenePreviewToken"/>), et seulement la scène courante. Jamais mise en cache.
        /// </summary>
        [HttpGet("media/expositions-apercu/{token}/{code}/{file}")]
        [AllowAnonymous]
        [SwaggerResponse(200, "model/gltf-binary")]
        [SwaggerResponse(404, "Jeton invalide ou expiré, ou ancienne scène")]
        public async Task<IActionResult> GetPreviewSceneFile(string token, string code, string file, [FromServices] IFileStorageService files)
        {
            if (!SceneCode.IsMatch(code ?? string.Empty) || !SceneFile.IsMatch(file ?? string.Empty)) return SceneNotFound();
            var sha = await _service.PreviewSceneFileSha256Async(token, code!, file!, HttpContext.RequestAborted);
            if (sha == null) return SceneNotFound();
            var bytes = await files.ReadImageAsync($"/media/expositions/{code}/{file}", HttpContext.RequestAborted);
            if (bytes == null) return SceneNotFound();
            Response.Headers["Cache-Control"] = "private, no-store";
            Response.Headers["Access-Control-Allow-Origin"] = "*";
            return File(bytes, GlbSceneValidator.ContentType);
        }

        /// <summary>Cache public de la scène : 5 min (plus d'« immutable » : une scène peut être retirée).</summary>
        public const string SceneCacheControl = "public, max-age=300";

        private NotFoundResult SceneNotFound()
        {
            Response.Headers["Cache-Control"] = "no-store";
            return NotFound();
        }

        private static readonly System.Text.RegularExpressions.Regex SceneCode = new("^[A-Za-z0-9_-]{1,64}$");
        private static readonly System.Text.RegularExpressions.Regex SceneFile = new(@"^scene-[0-9a-f]{12}\.glb$");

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

        /// <summary>Supprime une exposition en brouillon ou retirée (409 si publiée ou par défaut).</summary>
        [HttpDelete("api/admin/exhibitions/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(200, "Exposition supprimée")]
        [SwaggerResponse(404, "INTROUVABLE")]
        [SwaggerResponse(409, "TRANSITION_INTERDITE (publiée ou par défaut)")]
        public async Task<IActionResult> Delete(int id)
            => ToResult(await _service.DeleteAsync(id, CurrentUser(), HttpContext.RequestAborted));

        [HttpPost("api/admin/exhibitions/{id:int}/withdraw")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(409, "TRANSITION_INTERDITE (brouillon jamais publié)")]
        public async Task<IActionResult> Withdraw(int id)
            => ToResult(await _service.WithdrawAsync(id, CurrentUser(), HttpContext.RequestAborted));

        /// <summary>
        /// Corps = octets de la scène GLB, Content-Type <c>model/gltf-binary</c> (≤ 10 Mo). Validée (en-tête, longueur, JSON,
        /// uri, extensions, emplacements, sol), stockée sous son sha256, SceneKind = Glb. Idempotent. Rien n'est publié.
        /// </summary>
        [HttpPost("api/admin/exhibitions/{id:int}/scene")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [RequestSizeLimit(GlbValidationOptions.DefaultMaxBytes + 64 * 1024)]
        [SwaggerResponse(200, "{ url, sha256, bytes, warnings, exhibition }")]
        [SwaggerResponse(400, "SCENE_INVALIDE (message exact)")]
        public async Task<IActionResult> UploadScene(int id)
        {
            var bytes = await ReadBodyAsync(GlbValidationOptions.DefaultMaxBytes + 1, HttpContext.RequestAborted);
            return ToResult(await _service.UploadSceneAsync(id, bytes, Request.ContentType, CurrentUser(), HttpContext.RequestAborted));
        }

        [HttpDelete("api/admin/exhibitions/{id:int}/scene")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(200, "Retour au décor procédural (fichier gardé)")]
        public async Task<IActionResult> ClearScene(int id)
            => ToResult(await _service.ClearSceneAsync(id, CurrentUser(), HttpContext.RequestAborted));

        /// <summary>Aperçu d'une exposition, brouillon compris, avec des œuvres de démonstration du catalogue.</summary>
        [HttpGet("api/admin/exhibitions/{id:int}/preview")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(200, "Même forme que l'exposition publique d'une collection")]
        public async Task<IActionResult> Preview(int id, [FromQuery] int? collection)
        {
            var result = await _service.PreviewAsync(id, collection, HttpContext.RequestAborted);
            if (!result.Ok) return ToResult(result);
            Response.Headers["Cache-Control"] = "private, no-store";
            return Ok(result.Value);
        }

        /// <summary>Exposition choisie pour une collection : <c>{ exhibitionId }</c>, null = règle automatique.</summary>
        [HttpPut("api/admin/collections/{id:int}/exhibition")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(200, "Ligne de la collection recalculée (exposition retenue et raison)")]
        [SwaggerResponse(404, "Collection ou exposition introuvable")]
        public async Task<IActionResult> SetCollectionExhibition(int id, [FromBody] CollectionExhibitionChoiceRequest request)
            => ToResult(await _service.SetCollectionExhibitionAsync(id, request?.ExhibitionId, CurrentUser(), HttpContext.RequestAborted));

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

        // Corps brut, lu au plus jusqu'à limit octets (au-delà : le validateur refuse par la taille).
        private async Task<byte[]> ReadBodyAsync(long limit, CancellationToken ct)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await Request.Body.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length >= limit) break;
            }
            return buffer.ToArray();
        }

        private string? CurrentUser() => User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name;

        private IActionResult ToResult<T>(ExhibitionResult<T> result)
            => result.Ok
                ? StatusCode(result.HttpStatus, result.Value)
                : StatusCode(result.HttpStatus, new { code = result.Code, message = result.Message });
    }
}
