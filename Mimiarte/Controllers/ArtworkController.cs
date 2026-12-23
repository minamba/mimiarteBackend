using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    // Œuvres : lecture publique des œuvres publiées ; brouillons, création, modification et images réservés au rôle Admin.
    [ApiController]
    [Route("api/artworks")]
    [Mimiarte.Api.Services.Promotions.RecordsPriceChange]   // tarif modifié = prix pratiqué relevé (prix barré légal)
    public class ArtworkController : Controller
    {
        private readonly IArtworkViewModelBuilder _artworkBuilder;
        private readonly ILogger<ArtworkController> _logger;

        public ArtworkController(IArtworkViewModelBuilder artworkBuilder, ILogger<ArtworkController> logger)
        {
            _artworkBuilder = artworkBuilder ?? throw new ArgumentNullException(nameof(artworkBuilder));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        // Les brouillons ne sont visibles que par un administrateur qui les demande explicitement.
        private bool Drafts(bool requested) => requested && User.IsInRole(Roles.Admin);

        /// <summary>Œuvres publiées (filtrables par collection : identifiant ou slug).</summary>
        [HttpGet]
        [SwaggerResponse(200, "Liste des œuvres", typeof(IEnumerable<ArtworkViewModel>))]
        public async Task<IActionResult> GetArtworks([FromQuery] string? collection, [FromQuery] bool includeDrafts = false)
        {
            var list = (await _artworkBuilder.GetArtworksAsync(collection, Drafts(includeDrafts))).ToList();
            if (!includeDrafts) await LocalizeAsync(list);
            return Ok(list);
        }

        // Textes des œuvres dans la langue du visiteur (en-tête Accept-Language envoyé par le site), sinon le français.
        private Task LocalizeAsync(List<ArtworkViewModel> items)
            => HttpContext.RequestServices.GetRequiredService<Mimiarte.Api.Services.Translations.TranslationService>()
                .LocalizeAsync(items, Mimiarte.Domain.Translations.SiteLanguages.FromHeader(Request.Headers.AcceptLanguage), HttpContext.RequestAborted);

        [HttpGet("{id:int}")]
        [SwaggerResponse(200, "Œuvre trouvée", typeof(ArtworkViewModel))]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> GetArtworkById(int id, [FromQuery] bool includeDrafts = false)
        {
            var artwork = await _artworkBuilder.GetArtworkByIdAsync(id, Drafts(includeDrafts));
            return artwork == null ? NotFound(new { message = "Œuvre introuvable." }) : Ok(artwork);
        }

        /// <summary>
        /// Une seule œuvre, par son slug : la fiche du site la lit au lieu du catalogue entier (tâche 20261223-1240).
        /// Cache : réponse publique (œuvre en ligne) = 60 s, variant selon la langue (textes traduits) ; réponse à un
        /// administrateur (peut contenir un brouillon) et 404 = jamais gardées (une œuvre publiée juste après doit
        /// apparaître tout de suite).
        /// </summary>
        [HttpGet("slug/{slug}")]
        [SwaggerResponse(200, "Œuvre trouvée", typeof(ArtworkViewModel))]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> GetArtworkBySlug(string slug)
        {
            var admin = User.IsInRole(Roles.Admin);
            var artwork = await _artworkBuilder.GetArtworkBySlugAsync(slug, admin);
            if (artwork == null)
            {
                Response.Headers.CacheControl = ArtworkCache.NotFound;
                return NotFound(new { code = "OEUVRE_INTROUVABLE", message = "Œuvre introuvable." });
            }
            await LocalizeAsync(new List<ArtworkViewModel> { artwork });
            Response.Headers.CacheControl = ArtworkCache.For(admin);
            Response.Headers.Vary = "Accept-Language";
            return Ok(artwork);
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Œuvre créée", typeof(ArtworkViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        public async Task<IActionResult> AddArtwork([FromBody] ArtworkRequest request)
            => await Run(() => _artworkBuilder.AddArtworkAsync(request), "la création d'une œuvre");

        [HttpPut]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Œuvre modifiée", typeof(ArtworkViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> UpdateArtwork([FromBody] ArtworkRequest request)
            => await Run(() => _artworkBuilder.UpdateArtworkAsync(request), $"la modification de l'œuvre {request.Id}");

        [HttpDelete("{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Œuvre supprimée")]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> DeleteArtwork(int id)
        {
            try
            {
                var result = await _artworkBuilder.DeleteArtworkAsync(id);
                return result.Status == OperationStatus.Success ? Ok(new { id }) : ToActionResult(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la suppression de l'œuvre {Id}.", id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut("{id:int}/image")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(FileStorageService.MaxImageBytes + 1024 * 1024)]
        [SwaggerResponse(200, "Image remplacée", typeof(ArtworkViewModel))]
        [SwaggerResponse(400, "Image invalide")]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> UpdateImage(int id, [FromForm] ArtworkImageUploadRequest request)
            => await Run(() => _artworkBuilder.UpdateImageAsync(id, request), $"l'envoi de l'image de l'œuvre {id}");

        [HttpPut("{id:int}/print-file")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(PrintFileStorage.MaxBytes + 2 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = PrintFileStorage.MaxBytes + 2 * 1024 * 1024)]
        [SwaggerResponse(200, "Fichier d'impression HD enregistré", typeof(ArtworkViewModel))]
        [SwaggerResponse(400, "Fichier invalide (format, taille ou proportions)")]
        public async Task<IActionResult> UpdatePrintFile(int id, IFormFile file, CancellationToken ct)
            => await Run(() => _artworkBuilder.UpdatePrintFileAsync(id, file, ct), $"l'envoi du fichier HD de l'œuvre {id}");

        [HttpDelete("{id:int}/print-file")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Fichier d'impression HD retiré", typeof(ArtworkViewModel))]
        public async Task<IActionResult> DeletePrintFile(int id)
            => await Run(() => _artworkBuilder.DeletePrintFileAsync(id), $"la suppression du fichier HD de l'œuvre {id}");

        [HttpGet("{id:int}/print-file/link")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Lien de téléchargement valable 15 minutes")]
        public async Task<IActionResult> GetPrintFileLink(int id)
            => await Run(() => _artworkBuilder.GetPrintFileLinkAsync(id), $"le lien du fichier HD de l'œuvre {id}");

        [HttpPut("{id:int}/image/settings")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Cadrage et description mis à jour", typeof(ArtworkViewModel))]
        [SwaggerResponse(400, "Pas d'image ou données invalides")]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> UpdateImageSettings(int id, [FromBody] ImageSettingsRequest request)
            => await Run(() => _artworkBuilder.UpdateImageSettingsAsync(id, request), $"le recadrage de l'œuvre {id}");

        public class HonorRequest { public bool On { get; set; } = true; }

        /// <summary>« À l'honneur » : l'œuvre mise en avant en haut de la page Coups de cœur (une seule à la fois ;
        /// mettre une œuvre à l'honneur la retire des autres). On = false : plus aucune œuvre à l'honneur.</summary>
        [HttpPut("{id:int}/honor")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Œuvre à l'honneur enregistrée")]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> Honor(int id, [FromBody] HonorRequest request)
        {
            try
            {
                var service = HttpContext.RequestServices.GetRequiredService<Mimiarte.Domain.Services.IArtworkService>();
                if (!await service.SetHonoredAsync(id, request.On)) return NotFound(new { message = "Œuvre introuvable." });
                return Ok(new { id, honored = request.On });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la mise à l'honneur de l'œuvre {Id}.", id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        /// <summary>Ordre d'accrochage des œuvres d'une collection (site, exposition virtuelle).</summary>
        [HttpPut("order")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Oeuvres)]
        [SwaggerResponse(200, "Ordre enregistré")]
        [SwaggerResponse(400, "Collection inconnue")]
        public async Task<IActionResult> Reorder([FromBody] ReorderRequest request)
            => await Run(() => _artworkBuilder.ReorderAsync(request), "le tri des œuvres");

        private async Task<IActionResult> Run<T>(Func<Task<OperationResult<T>>> action, string what)
        {
            try
            {
                return ToActionResult(await action());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de {What}.", what);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        // Tout enregistrement réussi met le contenu en file de traduction (traduit en arrière-plan, sans attendre).
        private IActionResult ToActionResult<T>(OperationResult<T> result)
        {
            if (result.Status == OperationStatus.Success && result.Value is ArtworkViewModel saved)
                HttpContext.RequestServices.GetService<Mimiarte.Api.Services.Translations.TranslationQueue>()?
                    .Enqueue(Mimiarte.Domain.Translations.ContentKinds.Artwork, saved.Id);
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

    /// <summary>En-têtes Cache-Control de GET /api/artworks/slug/{slug} (règle pure, testée).</summary>
    public static class ArtworkCache
    {
        /// <summary>Un visiteur ne reçoit que des œuvres en ligne : gardée 60 s (un prix ou un texte modifié apparaît vite).</summary>
        public const string Public = "public, max-age=60";
        /// <summary>Un administrateur peut recevoir un brouillon : jamais gardé, ni par le navigateur ni par un relais.</summary>
        public const string Private = "private, no-store";
        public const string NotFound = "no-store";
        public static string For(bool admin) => admin ? Private : Public;
    }
}
