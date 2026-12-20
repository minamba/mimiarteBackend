using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Utils;
using Mimiarte.Api.Services.Ambience;
using Mimiarte.Domain.Ambience;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Sons d'ambiance des expositions. Admin (droit « expositions ») : liste, import (corps = octets du fichier audio,
    /// ?name=…), renommage, suppression, attribution à une collection. Public : le son d'une collection (null = ambiance
    /// par défaut). Erreurs : <c>{ message }</c> en français.
    /// </summary>
    [ApiController]
    public class AmbientSoundsController : Controller
    {
        private readonly AmbientSoundService _service;

        public AmbientSoundsController(AmbientSoundService service) => _service = service;

        public sealed record AmbientSoundRenameRequest(string? Name);
        public sealed record AmbientSoundAssignRequest(int? SoundId);

        [HttpGet("api/ambient-sounds/collection/{collectionSlug}")]
        [AllowAnonymous]
        [SwaggerResponse(200, "{ sound: { name, url, contentType } | null } (null : ambiance par défaut)")]
        public async Task<IActionResult> ForCollection(string collectionSlug)
        {
            Response.Headers.CacheControl = "public, max-age=300";
            return Ok(new { sound = await _service.ForCollectionAsync(collectionSlug, HttpContext.RequestAborted) });
        }

        [HttpGet("api/admin/ambient-sounds")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [SwaggerResponse(200, "{ sounds, collections }")]
        public async Task<IActionResult> List() => Ok(await _service.GetAdminAsync(HttpContext.RequestAborted));

        [HttpPost("api/admin/ambient-sounds")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        [RequestSizeLimit(AudioFormats.MaxBytes + 64 * 1024)]
        [SwaggerResponse(201, "Son importé")]
        [SwaggerResponse(200, "Même fichier déjà importé : son existant")]
        [SwaggerResponse(400, "Fichier vide, trop lourd ou format non accepté")]
        public async Task<IActionResult> Upload([FromQuery] string? name)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await Request.Body.ReadAsync(chunk, HttpContext.RequestAborted)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > AudioFormats.MaxBytes) break;
            }
            return ToResult(await _service.UploadAsync(buffer.ToArray(), name, CurrentUser(), HttpContext.RequestAborted));
        }

        [HttpPut("api/admin/ambient-sounds/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        public async Task<IActionResult> Rename(int id, [FromBody] AmbientSoundRenameRequest request)
            => ToResult(await _service.RenameAsync(id, request?.Name, HttpContext.RequestAborted));

        [HttpDelete("api/admin/ambient-sounds/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        public async Task<IActionResult> Delete(int id)
            => ToResult(await _service.DeleteAsync(id, CurrentUser(), HttpContext.RequestAborted));

        [HttpPut("api/admin/ambient-sounds/collections/{collectionId:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Expositions)]
        public async Task<IActionResult> Assign(int collectionId, [FromBody] AmbientSoundAssignRequest request)
            => ToResult(await _service.AssignAsync(collectionId, request?.SoundId, CurrentUser(), HttpContext.RequestAborted));

        private IActionResult ToResult<T>(AmbienceResult<T> r)
            => r.Ok ? StatusCode(r.Status, r.Value) : StatusCode(r.Status, new { message = r.Message });

        private string? CurrentUser() => User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name;
    }
}
