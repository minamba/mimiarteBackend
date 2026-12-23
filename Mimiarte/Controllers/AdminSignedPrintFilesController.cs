using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Utils;
using Mimiarte.Security;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Fichiers d'impression signés (P, M, G) d'une œuvre : droit « fichiers-signes » (super-admin d'office, personne d'autre
    /// tant qu'il ne le coche pas). Jamais de fichier servi ici : seulement l'état et le dépôt.
    /// </summary>
    [ApiController]
    [Route("api/admin/artworks/{id:int}/print-files/signed")]
    [Mimiarte.Api.Services.Promotions.RecordsPriceChange]   // tarif modifié = prix pratiqué relevé (prix barré légal)
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.FichiersSignes)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class AdminSignedPrintFilesController : Controller
    {
        private readonly SignedPrintFileService _service;
        private readonly ILogger<AdminSignedPrintFilesController> _logger;

        public AdminSignedPrintFilesController(SignedPrintFileService service, ILogger<AdminSignedPrintFilesController> logger)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>Tranches requises (formats vendus), présentes, sha256, pixels, date.</summary>
        [HttpGet]
        public async Task<IActionResult> Get(int id) => ToResult(await _service.GetAsync(id));

        /// <summary>Dépôt d'une tranche (multipart « file ») ; remplacerImage=true avec G : l'image du site devient la version signée.</summary>
        [HttpPut("{tranche}")]
        [RequestSizeLimit(105L * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 105L * 1024 * 1024)]
        public async Task<IActionResult> Put(int id, string tranche, IFormFile? file, [FromQuery] bool remplacerImage = false)
        {
            try
            {
                var author = User.FindFirst("email")?.Value ?? User.FindFirst("sub")?.Value ?? "admin";
                return ToResult(await _service.UploadAsync(id, tranche, file, remplacerImage, author, HttpContext.RequestAborted));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Erreur lors du dépôt du fichier signé {Tranche} de l'œuvre {Id}.", tranche, id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        private IActionResult ToResult<T>(OperationResult<T> result) => result.Status switch
        {
            OperationStatus.Success => Ok(result.Value),
            OperationStatus.NotFound => NotFound(new { message = result.Message }),
            OperationStatus.Conflict => Conflict(new { message = result.Message }),
            _ => BadRequest(new { message = result.Message }),
        };
    }
}
