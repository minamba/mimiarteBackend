using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    // Images de la page d'accueil : lecture publique, modification réservée au rôle Admin.
    [ApiController]
    [Route("api/home")]
    public class HomeController : Controller
    {
        private readonly IHomeViewModelBuilder _homeBuilder;
        private readonly ILogger<HomeController> _logger;

        public HomeController(IHomeViewModelBuilder homeBuilder, ILogger<HomeController> logger)
        {
            _homeBuilder = homeBuilder ?? throw new ArgumentNullException(nameof(homeBuilder));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        [HttpGet("images")]
        [SwaggerResponse(200, "Images de l'accueil", typeof(IEnumerable<HomeImageViewModel>))]
        public async Task<IActionResult> GetHomeImages()
            => Ok(await _homeBuilder.GetHomeImagesAsync());

        [HttpPut("images/{key}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Accueil)]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(FileStorageService.MaxImageBytes + 1024 * 1024)]
        [SwaggerResponse(200, "Image remplacée", typeof(HomeImageViewModel))]
        [SwaggerResponse(400, "Image invalide")]
        [SwaggerResponse(401, "Non connecté")]
        [SwaggerResponse(403, "Rôle Admin requis")]
        [SwaggerResponse(404, "Emplacement inconnu")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> UpdateHomeImage(string key, [FromForm] ImageUploadRequest request)
        {
            try
            {
                return ToActionResult(await _homeBuilder.UpdateHomeImageAsync(key, request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors du remplacement de l'image d'accueil {Key}.", key);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut("images/{key}/settings")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Accueil)]
        [SwaggerResponse(200, "Cadrage et description mis à jour", typeof(HomeImageViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(404, "Emplacement inconnu")]
        public async Task<IActionResult> UpdateHomeImageSettings(string key, [FromBody] ImageSettingsRequest request)
        {
            try
            {
                return ToActionResult(await _homeBuilder.UpdateHomeImageSettingsAsync(key, request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors du recadrage de l'image d'accueil {Key}.", key);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpDelete("images/{key}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Accueil)]
        [SwaggerResponse(200, "Image remise par défaut", typeof(HomeImageViewModel))]
        [SwaggerResponse(404, "Emplacement inconnu")]
        public async Task<IActionResult> ResetHomeImage(string key)
        {
            try
            {
                return ToActionResult(await _homeBuilder.ResetHomeImageAsync(key));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la remise par défaut de l'image d'accueil {Key}.", key);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        private IActionResult ToActionResult<T>(OperationResult<T> result) => result.Status switch
        {
            OperationStatus.Success => Ok(result.Value),
            OperationStatus.NotFound => NotFound(new { message = result.Message }),
            OperationStatus.Conflict => Conflict(new { message = result.Message }),
            _ => BadRequest(new { message = result.Message }),
        };
    }
}
