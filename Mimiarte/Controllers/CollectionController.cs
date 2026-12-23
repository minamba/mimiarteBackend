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
    // Lecture publique (site) ; création, modification et suppression réservées au rôle Admin.
    [ApiController]
    [Route("api/collections")]
    [Mimiarte.Api.Services.Promotions.RecordsPriceChange]   // tarif modifié = prix pratiqué relevé (prix barré légal)
    public class CollectionController : Controller
    {
        private readonly ICollectionViewModelBuilder _collectionBuilder;
        private readonly ILogger<CollectionController> _logger;

        public CollectionController(ICollectionViewModelBuilder collectionBuilder, ILogger<CollectionController> logger)
        {
            _collectionBuilder = collectionBuilder ?? throw new ArgumentNullException(nameof(collectionBuilder));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        [HttpGet]
        [SwaggerResponse(200, "Liste des collections", typeof(IEnumerable<CollectionViewModel>))]
        public async Task<IActionResult> GetCollections([FromQuery] bool includeDrafts = false)
        {
            // Collections dépubliées : seulement pour l'admin qui les demande (includeDrafts), jamais pour le public.
            var all = includeDrafts && User.IsInRole(Roles.Admin);
            var list = (await _collectionBuilder.GetCollectionsAsync()).Where(c => all || c.IsPublished).ToList();
            await LocalizeAsync(list);
            return Ok(list);
        }

        // Textes des collections dans la langue du visiteur (Accept-Language), sinon le français.
        private Task LocalizeAsync(List<CollectionViewModel> items)
            => HttpContext.RequestServices.GetRequiredService<Mimiarte.Api.Services.Translations.TranslationService>()
                .LocalizeAsync(items, Mimiarte.Domain.Translations.SiteLanguages.FromHeader(Request.Headers.AcceptLanguage), HttpContext.RequestAborted);

        [HttpGet("{id:int}")]
        [SwaggerResponse(200, "Collection trouvée", typeof(CollectionViewModel))]
        [SwaggerResponse(404, "Collection introuvable")]
        public async Task<IActionResult> GetCollectionById(int id, [FromQuery] bool includeDrafts = false)
        {
            var collection = await _collectionBuilder.GetCollectionByIdAsync(id);
            if (collection == null || (!collection.IsPublished && !(includeDrafts && User.IsInRole(Roles.Admin))))
                return NotFound(new { message = "Collection introuvable." });
            await LocalizeAsync(new List<CollectionViewModel> { collection });
            return Ok(collection);
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Collection créée", typeof(CollectionViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(409, "Une collection porte déjà ce nom")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> AddCollection([FromBody] CollectionRequest request)
        {
            try
            {
                return ToActionResult(await _collectionBuilder.AddCollectionAsync(request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la création d'une collection.");
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Collection modifiée", typeof(CollectionViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(404, "Collection introuvable")]
        [SwaggerResponse(409, "Une collection porte déjà ce nom")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> UpdateCollection([FromBody] CollectionRequest request)
        {
            try
            {
                return ToActionResult(await _collectionBuilder.UpdateCollectionAsync(request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la modification de la collection {Id}.", request.Id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpDelete("{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Collection supprimée")]
        [SwaggerResponse(404, "Collection introuvable")]
        [SwaggerResponse(409, "Des thèmes sont encore rattachés à la collection")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> DeleteCollection(int id)
        {
            try
            {
                var result = await _collectionBuilder.DeleteCollectionAsync(id);
                return result.Status == OperationStatus.Success ? Ok(new { id }) : ToActionResult(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la suppression de la collection {Id}.", id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut("{id:int}/cover")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(FileStorageService.MaxImageBytes + 1024 * 1024)]
        [SwaggerResponse(200, "Couverture remplacée", typeof(CollectionViewModel))]
        [SwaggerResponse(400, "Image invalide")]
        [SwaggerResponse(404, "Collection introuvable")]
        [SwaggerResponse(500, "Erreur serveur")]
        public async Task<IActionResult> UpdateCover(int id, [FromForm] ImageUploadRequest request)
        {
            try
            {
                return ToActionResult(await _collectionBuilder.UpdateCoverAsync(id, request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors du remplacement de la couverture de la collection {Id}.", id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut("{id:int}/cover/settings")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Cadrage et description mis à jour", typeof(CollectionViewModel))]
        [SwaggerResponse(400, "Pas de couverture ou données invalides")]
        [SwaggerResponse(404, "Collection introuvable")]
        public async Task<IActionResult> UpdateCoverSettings(int id, [FromBody] ImageSettingsRequest request)
        {
            try
            {
                return ToActionResult(await _collectionBuilder.UpdateCoverSettingsAsync(id, request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors du recadrage de la couverture de la collection {Id}.", id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpDelete("{id:int}/cover")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Couverture retirée", typeof(CollectionViewModel))]
        [SwaggerResponse(404, "Collection introuvable")]
        public async Task<IActionResult> RemoveCover(int id)
        {
            try
            {
                return ToActionResult(await _collectionBuilder.RemoveCoverAsync(id));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors du retrait de la couverture de la collection {Id}.", id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        public class ShowcaseRequest { public bool On { get; set; } = true; }

        /// <summary>« Vitrine » : la collection mise en avant dans la grande section de l'accueil (une seule à la fois).</summary>
        [HttpPut("{id:int}/showcase")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Vitrine enregistrée")]
        [SwaggerResponse(404, "Collection introuvable")]
        public async Task<IActionResult> Showcase(int id, [FromBody] ShowcaseRequest request)
        {
            var service = HttpContext.RequestServices.GetRequiredService<Mimiarte.Domain.Services.ICollectionService>();
            if (!await service.SetShowcaseAsync(id, request.On)) return NotFound(new { message = "Collection introuvable." });
            return Ok(new { id, showcase = request.On });
        }

        public class PublishRequest { public bool On { get; set; } = true; }

        /// <summary>Publier / dépublier la collection, comme une œuvre : dépubliée, elle et ses œuvres disparaissent du site.</summary>
        [HttpPut("{id:int}/publish")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Publication enregistrée")]
        [SwaggerResponse(404, "Collection introuvable")]
        public async Task<IActionResult> Publish(int id, [FromBody] PublishRequest request)
        {
            var service = HttpContext.RequestServices.GetRequiredService<Mimiarte.Domain.Services.ICollectionService>();
            if (!await service.SetPublishedAsync(id, request.On)) return NotFound(new { message = "Collection introuvable." });
            return Ok(new { id, published = request.On });
        }

        /// <summary>Ordre d'affichage des collections sur le site.</summary>
        [HttpPut("order")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Collections)]
        [SwaggerResponse(200, "Ordre enregistré")]
        public async Task<IActionResult> Reorder([FromBody] ReorderRequest request)
        {
            try
            {
                return ToActionResult(await _collectionBuilder.ReorderAsync(request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors du tri des collections.");
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        // Tout enregistrement réussi met le contenu en file de traduction (traduit en arrière-plan, sans attendre).
        private IActionResult ToActionResult<T>(OperationResult<T> result)
        {
            if (result.Status == OperationStatus.Success && result.Value is CollectionViewModel saved)
                HttpContext.RequestServices.GetService<Mimiarte.Api.Services.Translations.TranslationQueue>()?
                    .Enqueue(Mimiarte.Domain.Translations.ContentKinds.Collection, saved.Id);
            return ToResult(result);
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
