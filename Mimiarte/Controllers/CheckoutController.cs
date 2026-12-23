using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Panier et paiement, avec ou sans compte. Le serveur recalcule tous les prix ; le navigateur n'envoie
    /// que les œuvres, leurs options et les quantités.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/checkout")]
    public class CheckoutController : Controller
    {
        private readonly CheckoutService _checkout;
        private readonly ILogger<CheckoutController> _logger;

        public CheckoutController(CheckoutService checkout, ILogger<CheckoutController> logger)
        {
            _checkout = checkout;
            _logger = logger;
        }

        [HttpPost("quote")]
        [SwaggerResponse(200, "Panier recalculé : prix réels, lignes indisponibles, total, mention TVA, moyen de paiement")]
        public async Task<IActionResult> Quote([FromBody] CartQuoteRequest request)
        {
            Response.Headers.CacheControl = "no-store";
            return Ok(await _checkout.QuoteAsync(request));
        }

        [HttpGet("shipping")]
        [SwaggerResponse(200, "Grille de livraison rangée par pays (prix client par palier, délais, mention douane) et zones")]
        public async Task<IActionResult> Shipping()
        {
            // Pas de cache : un tarif changé dans l'admin « Livraison » se voit aussitôt.
            Response.Headers.CacheControl = "no-cache";
            return Ok(new
            {
                countries = await _checkout.ShippingGridAsync(),
                zones = _checkout.ShippingZonesView(),
                dutiesText = Mimiarte.Domain.Orders.ShippingRules.DutiesText,
                monacoCanvas = Mimiarte.Domain.Orders.ShippingRateQuote.MonacoCanvasRefusal,
            });
        }

        [HttpPost]
        [SwaggerResponse(200, "Commande créée : adresse de la page de paiement (Stripe, ou paiement de test en développement)")]
        [SwaggerResponse(400, "Panier ou coordonnées invalides")]
        [SwaggerResponse(409, "Achats suspendus (mode du site), paiement indisponible, ou maintenance (code PAIEMENT_MAINTENANCE)")]
        public async Task<IActionResult> Create([FromBody] CheckoutRequest request)
        {
            try
            {
                var result = await _checkout.CreateAsync(request, User.ToCustomerIdentity());
                return result.Status switch
                {
                    OperationStatus.Success => Ok(new
                    {
                        number = result.Value!.Number,
                        token = result.Value.Token,
                        redirectUrl = result.Value.RedirectUrl,
                        paymentMode = result.Value.PaymentMode,
                    }),
                    OperationStatus.Conflict => Conflict(new { code = result.Code, message = result.Message }),
                    _ => BadRequest(new { message = result.Message }),
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur au passage de commande.");
                return StatusCode(500, new { message = "Une erreur est survenue, votre commande n’a pas été enregistrée. Réessayez dans un instant." });
            }
        }

        /// <summary>Paiement simulé : uniquement en développement, quand aucune clé Stripe n'est configurée.</summary>
        [HttpPost("test-payment")]
        [ApiExplorerSettings(IgnoreApi = true)]
        public async Task<IActionResult> TestPayment([FromBody] TestPaymentRequest request)
        {
            var result = await _checkout.TestPaymentAsync(request);
            return result.Status switch
            {
                OperationStatus.Success => Ok(new { number = result.Value!.Number, status = result.Value.Status }),
                OperationStatus.NotFound => NotFound(new { message = result.Message }),
                OperationStatus.Conflict => Conflict(new { code = result.Code, message = result.Message }),
                _ => BadRequest(new { message = result.Message }),
            };
        }
    }
}
