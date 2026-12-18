using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Commandes, pour l'équipe : liste (recherche, filtres, chiffres du mois), fiche détaillée avec le journal,
    /// et actions (renvoi au fabricant, relecture, suivi du colis, avancement simulé, annulation / remboursement, note).
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Commandes)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Rôle Admin requis")]
    [Route("api/admin/orders")]
    public class AdminOrdersController : Controller
    {
        private readonly IOrderRepository _orders;
        private readonly OrderWorkflow _workflow;
        private readonly IFulfillmentProviderResolver _providers;
        private readonly CheckoutService _checkout;
        private readonly Mimiarte.Api.Services.Tracking.ICarrierTrackingService _tracking;

        public AdminOrdersController(IOrderRepository orders, OrderWorkflow workflow, IFulfillmentProviderResolver providers, CheckoutService checkout,
            Mimiarte.Api.Services.Tracking.ICarrierTrackingService tracking)
        {
            _tracking = tracking;
            _orders = orders;
            _workflow = workflow;
            _providers = providers;
            _checkout = checkout;
        }

        /// <param name="q">Numéro, nom, e-mail ou ville.</param>
        /// <param name="status">Un statut, « a_traiter », « en_cours » ou « tous » (absent : toutes sauf les paiements non finalisés).</param>
        /// <param name="client">Identifiant du client (ses commandes, y compris sans compte avec son e-mail confirmé).</param>
        /// <param name="sort">recent (défaut), oldest, total, status.</param>
        [HttpGet]
        [SwaggerResponse(200, "Une page de commandes, le nombre trouvé et les chiffres d'ensemble")]
        public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] string? status, [FromQuery] int? client,
            [FromQuery] string? sort, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            var result = await _orders.SearchAsync(new OrderSearch(q, status, client, sort ?? "recent", page, pageSize));
            var s = result.Stats;
            return Ok(new
            {
                items = result.Items.Select(OrderViews.AdminRow),
                found = result.Found,
                page = Math.Max(1, page),
                pageSize = Math.Clamp(pageSize, 1, 200),
                stats = new
                {
                    revenueMonth = s.RevenueMonthCents / 100m,
                    ordersMonth = s.OrdersMonth,
                    averageBasket = s.AverageBasketCents / 100m,
                    toProcess = s.ToProcess,
                    incidents = s.Incidents,
                    total = s.Total,
                },
                statuses = OrderStatuses.All.Select(x => new { value = x, label = OrderStatuses.Label(x) }),
                paymentMode = _checkout.PaymentMode,
                provider = new { name = _providers.Current.Name, displayName = _providers.Current.DisplayName },
            });
        }

        [HttpGet("{id:int}")]
        [SwaggerResponse(200, "Fiche complète de la commande")]
        [SwaggerResponse(404, "Commande introuvable")]
        public async Task<IActionResult> Get(int id)
        {
            var order = await _orders.GetByIdAsync(id);
            return order == null ? NotFound(new { message = "Commande introuvable." }) : Ok(View(order));
        }

        [HttpPost("{id:int}/resubmit")]
        [SwaggerResponse(200, "Commande renvoyée au fabricant")]
        public Task<IActionResult> Resubmit(int id, [FromQuery] bool confirmUncertain = false)
            => Act(id, o => _workflow.SubmitAsync(o, User.Author(), confirmUncertain));

        [HttpPost("{id:int}/sync")]
        [SwaggerResponse(200, "État relu chez le fabricant")]
        public Task<IActionResult> Sync(int id) => Act(id, o => _workflow.SyncAsync(o, User.Author()));

        [HttpPut("{id:int}/tracking")]
        [SwaggerResponse(200, "Suivi du colis enregistré")]
        public Task<IActionResult> Tracking(int id, [FromBody] OrderTrackingRequest r)
            => Act(id, o => _workflow.SetTrackingAsync(o, r.Carrier, r.TrackingNumber, r.TrackingUrl, User.Author()));

        [HttpPost("{id:int}/advance")]
        [SwaggerResponse(200, "Statut avancé (outil « Simuler l'avancement »)")]
        public Task<IActionResult> Advance(int id, [FromBody] OrderAdvanceRequest r)
            => Act(id, o => _workflow.ChangeStatusAsync(o, r.Status, r.NotifyCustomer, User.Author()));

        [HttpPut("{id:int}/auto-update")]
        [SwaggerResponse(200, "Mise à jour automatique bloquée ou réactivée")]
        public Task<IActionResult> AutoUpdate(int id, [FromBody] OrderAutoUpdateRequest r)
            => Act(id, o => _workflow.SetAutoUpdateLockedAsync(o, r.Locked, User.Author()));

        [HttpPost("{id:int}/cancel")]
        [SwaggerResponse(200, "Commande annulée (et remboursée si demandé)")]
        public Task<IActionResult> Cancel(int id, [FromBody] OrderCancelRequest r)
            => Act(id, o => _workflow.CancelAsync(o, r.Refund, r.Reason, User.Author(), r.NotifyCustomer));

        [HttpPut("{id:int}/details")]
        [SwaggerResponse(200, "Coordonnées et adresses modifiées (e-mail au client si demandé)")]
        [SwaggerResponse(400, "Informations invalides")]
        public Task<IActionResult> Details(int id, [FromBody] OrderDetailsRequest r)
            => Act(id, o => _workflow.UpdateDetailsAsync(o, r, User.Author()));

        [HttpDelete("{id:int}")]
        [SwaggerResponse(200, "Commande supprimée (jamais réellement payée)")]
        [SwaggerResponse(400, "Commande payée : à annuler plutôt qu'à supprimer")]
        public async Task<IActionResult> Delete(int id)
        {
            var order = await _orders.GetByIdAsync(id);
            if (order == null) return NotFound(new { message = "Commande introuvable." });
            var result = await _workflow.DeleteAsync(order, User.Author());
            return result.Status == OperationStatus.Success ? Ok(new { deleted = true }) : BadRequest(new { message = result.Message });
        }

        [HttpPut("{id:int}/note")]
        [SwaggerResponse(200, "Note interne enregistrée")]
        public Task<IActionResult> Note(int id, [FromBody] OrderNoteRequest r)
            => Act(id, o => _workflow.SetNoteAsync(o, r.Note, r.ClearAttention, User.Author()));

        private object View(Order o) => OrderViews.Admin(o, o.Provider == null ? null : _providers.Get(o.Provider)?.DisplayName ?? o.Provider,
            _tracking.Find(o.Carrier) is { IsConfigured: true } t ? t.DisplayName : null,
            _workflow.CanDelete(o), _workflow.ShippingCountries);

        /// <summary>Exécute une action puis renvoie la fiche à jour (ou le message d'erreur lisible).</summary>
        private async Task<IActionResult> Act(int id, Func<Order, Task<OperationResult<Order>>> action)
        {
            var order = await _orders.GetByIdAsync(id);
            if (order == null) return NotFound(new { message = "Commande introuvable." });
            var result = await action(order);
            var fresh = await _orders.GetByIdAsync(id);
            return result.Status switch
            {
                OperationStatus.Success => Ok(View(fresh!)),
                OperationStatus.NotFound => NotFound(new { message = result.Message }),
                // Maintenance : 409 avec le code, pour que l'admin affiche clairement pourquoi rien n'est parti.
                OperationStatus.Conflict when result.Code == PaymentGateRules.Code
                    => Conflict(new { code = result.Code, message = result.Message, order = fresh == null ? null : View(fresh) }),
                _ => BadRequest(new { message = result.Message, order = fresh == null ? null : View(fresh) }),
            };
        }
    }
}
