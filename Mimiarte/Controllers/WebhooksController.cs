using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Notifications reçues de Stripe (paiement) et des fabricants (suivi de fabrication).
    /// Toujours vérifiées (signature) avant d'être prises en compte ; un même événement n'est jamais traité deux fois.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    [Route("api/webhooks")]
    public class WebhooksController : Controller
    {
        private readonly IPaymentGateway _payments;
        private readonly OrderWorkflow _workflow;
        private readonly IFulfillmentProviderResolver _providers;
        private readonly IOrderRepository _orders;
        private readonly ILogger<WebhooksController> _logger;

        public WebhooksController(IPaymentGateway payments, OrderWorkflow workflow, IFulfillmentProviderResolver providers,
            IOrderRepository orders, ILogger<WebhooksController> logger)
        {
            _payments = payments;
            _workflow = workflow;
            _providers = providers;
            _orders = orders;
            _logger = logger;
        }

        private async Task<string> BodyAsync()
        {
            using var reader = new StreamReader(Request.Body, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }

        /// <summary>Stripe : checkout.session.completed → commande confirmée, e-mail, envoi au fabricant.</summary>
        [HttpPost("stripe")]
        public async Task<IActionResult> Stripe()
        {
            var body = await BodyAsync();
            var notification = _payments.ReadWebhook(body, Request.Headers["Stripe-Signature"].ToString());
            if (notification == null)
            {
                HttpContext.RequestServices.GetService<Mimiarte.Api.Services.Notifications.TeamNotifications>()?.Problem(
                    "Notification Stripe refusée",
                    "Une notification de paiement a été rejetée (signature invalide ou Stripe:WebhookSecret absent). "
                    + "Si c’est un vrai paiement, la commande sera confirmée par la relecture de la session ; vérifiez le whsec dans la configuration.",
                    dedupKey: "stripe-webhook");
                return BadRequest(new { message = "Signature invalide." });
            }

            try
            {
                var outcome = await _workflow.HandlePaymentNotificationAsync(notification);
                _logger.LogInformation("Notification Stripe {Type} ({Id}) : {Outcome}.", notification.Type, notification.EventId, outcome);
                return Ok(new { received = true, outcome });
            }
            catch (Exception ex)
            {
                // 500 : Stripe renverra la notification plus tard (elle n'a pas été notée comme traitée).
                _logger.LogError(ex, "Traitement de la notification Stripe {Id} en échec.", notification.EventId);
                return StatusCode(500, new { message = "Erreur de traitement." });
            }
        }

        /// <summary>Fabricant (ex. /api/webhooks/fulfillment/printumo) : nouvel état de fabrication ou d'expédition.</summary>
        [HttpPost("fulfillment/{provider}")]
        public async Task<IActionResult> Fulfillment(string provider)
        {
            var adapter = _providers.Get(provider);
            if (adapter == null) return NotFound();

            var body = await BodyAsync();
            var headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            var webhook = adapter.ReadWebhook(body, headers);
            if (webhook == null)
            {
                HttpContext.RequestServices.GetService<Mimiarte.Api.Services.Notifications.TeamNotifications>()?.Problem(
                    $"Notification {adapter.DisplayName} refusée",
                    $"Une notification du fabricant a été rejetée (signature invalide). Vérifiez Fulfillment:{adapter.DisplayName}:WebhookKey "
                    + "(Printumo signe avec la plus ancienne clé LIVE du compte). La relecture horaire rattrape l’état des commandes.",
                    dedupKey: $"fulfillment-webhook|{adapter.Name}");
                return Unauthorized(new { message = "Signature invalide." });
            }

            var eventId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
            var source = $"fabricant:{adapter.Name}";
            if (await _orders.WebhookEventExistsAsync(source, eventId)) return Ok(new { received = true, outcome = "déjà traité" });

            var order = await _orders.GetByProviderOrderAsync(adapter.Name, webhook.ProviderOrderId);
            if (order == null)
            {
                _logger.LogWarning("Notification {Provider} pour une commande inconnue ({Id}).", adapter.Name, webhook.ProviderOrderId);
                return Ok(new { received = true, outcome = "commande inconnue" });
            }

            if (webhook.State != null) await _workflow.ApplyProviderStateAsync(order, webhook.State, OrderAuthors.Provider);
            else await _workflow.SyncAsync(order, OrderAuthors.Provider);
            await _orders.RecordWebhookEventAsync(source, eventId, webhook.Event);
            return Ok(new { received = true });
        }
    }
}
