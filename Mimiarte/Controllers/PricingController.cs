using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Prix des œuvres selon les options (support, format, cadre, passe-partout), toujours calculés ici :
    /// le navigateur ne fait qu'afficher. La grille de coûts fournisseur se gère dans l'admin.
    /// </summary>
    [ApiController]
    [Mimiarte.Api.Services.Promotions.RecordsPriceChange]   // tarif modifié = prix pratiqué relevé (prix barré légal)
    public class PricingController : Controller
    {
        private readonly IPricingViewModelBuilder _pricing;
        private readonly ILogger<PricingController> _logger;

        public PricingController(IPricingViewModelBuilder pricing, ILogger<PricingController> logger)
        {
            _pricing = pricing;
            _logger = logger;
        }

        [HttpGet("api/artworks/slug/{slug}/offer")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Options d'achat et prix TTC de chaque combinaison", typeof(OfferViewModel))]
        [SwaggerResponse(404, "Œuvre introuvable ou non publiée")]
        public async Task<IActionResult> GetOffer(string slug)
        {
            try
            {
                var offer = await _pricing.GetOfferAsync(slug);
                return offer == null ? NotFound(new { message = "Œuvre introuvable." }) : Ok(offer);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors du calcul de l'offre de {Slug}.", slug);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpGet("api/admin/pricing")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Tarifs)]
        [SwaggerResponse(200, "Règle de prix et grille de coûts du fournisseur")]
        public async Task<IActionResult> GetAdmin() => Ok(await _pricing.GetAdminAsync());

        [HttpGet("api/admin/pricing/advice")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Tarifs, AdminPermissions.Oeuvres)]   // aussi utilisé par la fiche d'une œuvre
        [SwaggerResponse(200, "Prix conseillés et marges pour une image aux proportions données")]
        [SwaggerResponse(400, "Proportions invalides")]
        public async Task<IActionResult> GetAdvice([FromQuery] double ratio, [FromQuery] decimal? price,
            [FromQuery] int? width, [FromQuery] int? height, [FromQuery] bool hd = false)
        {
            if (!double.IsFinite(ratio) || ratio <= 0.05 || ratio > 20) return BadRequest(new { message = "Proportions de l'image invalides." });
            if (price is < 0 or > 100000) return BadRequest(new { message = "Prix invalide." });
            return Ok(await _pricing.GetAdviceAsync(ratio, price, width, height, hd));
        }

        [HttpPost("api/admin/pricing/import")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Tarifs)]
        [SwaggerResponse(200, "Grille importée depuis le fournisseur")]
        [SwaggerResponse(400, "Import impossible")]
        public async Task<IActionResult> Import(CancellationToken ct) => ToActionResult(await _pricing.ImportAsync(ct));

        [HttpPut("api/admin/pricing/costs/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Tarifs)]
        [SwaggerResponse(200, "Ligne corrigée", typeof(PrintCostViewModel))]
        [SwaggerResponse(404, "Ligne introuvable")]
        public async Task<IActionResult> UpdateCost(int id, [FromBody] PrintCostRequest request)
            => ToActionResult(await _pricing.UpdateCostAsync(id, request));

        [HttpPut("api/admin/pricing/fiscal")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Tarifs)]
        [SwaggerResponse(200, "Statut fiscal enregistré ; marges recalculées")]
        [SwaggerResponse(400, "Statut ou taux invalide")]
        public async Task<IActionResult> UpdateFiscal([FromBody] FiscalProfileRequest request)
        {
            var user = User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name;
            return ToActionResult(await _pricing.UpdateFiscalAsync(request, user));
        }

        [HttpPut("api/admin/pricing/market")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Tarifs)]
        [SwaggerResponse(200, "Repères de marché enregistrés ; prix et prix conseillés recalculés")]
        [SwaggerResponse(400, "Montants invalides")]
        public async Task<IActionResult> UpdateMarket([FromBody] MarketProfileRequest request)
        {
            var user = User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name;
            return ToActionResult(await _pricing.UpdateMarketAsync(request, user));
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
