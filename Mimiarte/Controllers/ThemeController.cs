using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    // Back-office uniquement : toutes les routes exigent le rôle Admin.
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Themes)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Rôle Admin requis")]
    [Route("api/themes")]
    public class ThemeController : Controller
    {
        private readonly IThemeViewModelBuilder _themeBuilder;
        private readonly ILogger<ThemeController> _logger;

        public ThemeController(IThemeViewModelBuilder themeBuilder, ILogger<ThemeController> logger)
        {
            _themeBuilder = themeBuilder ?? throw new ArgumentNullException(nameof(themeBuilder));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        [HttpGet]
        [SwaggerResponse(200, "Liste des thèmes", typeof(IEnumerable<ThemeViewModel>))]
        public async Task<IActionResult> GetThemes()
            => Ok(await _themeBuilder.GetThemesAsync());

        [HttpGet("rules")]
        [SwaggerResponse(200, "Règles de génération appliquées à toutes les séries", typeof(IEnumerable<string>))]
        public IActionResult GetGenerationRules()
            => Ok(GenerationRules.Rules);

        [HttpGet("{id:int}")]
        [SwaggerResponse(200, "Thème trouvé", typeof(ThemeViewModel))]
        [SwaggerResponse(404, "Thème introuvable")]
        public async Task<IActionResult> GetThemeById(int id)
        {
            var theme = await _themeBuilder.GetThemeByIdAsync(id);
            return theme == null ? NotFound(new { message = "Thème introuvable." }) : Ok(theme);
        }

        [HttpPost]
        [SwaggerResponse(200, "Thème créé", typeof(ThemeViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(409, "Un thème porte déjà ce nom")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> AddTheme([FromBody] ThemeRequest request)
        {
            try
            {
                return ToActionResult(await _themeBuilder.AddThemeAsync(request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la création d'un thème.");
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut]
        [SwaggerResponse(200, "Thème modifié", typeof(ThemeViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(404, "Thème introuvable")]
        [SwaggerResponse(409, "Un thème porte déjà ce nom")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> UpdateTheme([FromBody] ThemeRequest request)
        {
            try
            {
                return ToActionResult(await _themeBuilder.UpdateThemeAsync(request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la modification du thème {Id}.", request.Id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpDelete("{id:int}")]
        [SwaggerResponse(200, "Thème supprimé")]
        [SwaggerResponse(404, "Thème introuvable")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> DeleteTheme(int id)
        {
            try
            {
                var deleted = await _themeBuilder.DeleteThemeAsync(id);
                return deleted ? Ok(new { id }) : NotFound(new { message = "Thème introuvable." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la suppression du thème {Id}.", id);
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
