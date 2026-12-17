using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Repositories;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Commandes vues par le client : celles de son compte (connecté), ou une commande précise par son lien
    /// de suivi sans compte (jeton reçu dans l'e-mail de confirmation).
    /// </summary>
    [ApiController]
    public class OrdersController : Controller
    {
        private readonly IOrderRepository _orders;
        private readonly ICustomerRepository _customers;
        private readonly OrderWorkflow _workflow;

        public OrdersController(IOrderRepository orders, ICustomerRepository customers, OrderWorkflow workflow)
        {
            _orders = orders;
            _customers = customers;
            _workflow = workflow;
        }

        [HttpGet("api/account/orders")]
        [Authorize]
        [SwaggerResponse(200, "Commandes du client connecté (et celles passées sans compte avec son e-mail confirmé)")]
        [SwaggerResponse(401, "Non connecté")]
        public async Task<IActionResult> Mine()
        {
            var identity = User.ToCustomerIdentity();
            if (identity == null) return Unauthorized(new { message = "Session invalide, reconnectez-vous." });
            var customer = await _customers.SyncAsync(identity);
            var list = await _orders.ListForCustomerAsync(identity.UserId, customer.Id, identity.EmailVerified ? identity.Email : null);
            return Ok(list.Select(OrderViews.CustomerRow));
        }

        [HttpGet("api/account/orders/{number}")]
        [Authorize]
        [SwaggerResponse(200, "Détail et suivi d'une commande du client connecté")]
        [SwaggerResponse(404, "Commande introuvable (ou d'un autre client)")]
        public async Task<IActionResult> MineDetail(string number)
        {
            var identity = User.ToCustomerIdentity();
            if (identity == null) return Unauthorized(new { message = "Session invalide, reconnectez-vous." });
            var order = await _orders.GetByNumberAsync(number);
            var customer = await _customers.SyncAsync(identity);
            var owns = order != null && (order.UserId == identity.UserId || (order.CustomerId != null && order.CustomerId == customer.Id)
                || (identity.EmailVerified && string.Equals(order.Email, identity.Email, StringComparison.OrdinalIgnoreCase)));
            if (!owns || order!.Status == Domain.Orders.OrderStatuses.PendingPayment && order.UserId != identity.UserId)
                return NotFound(new { message = "Commande introuvable." });
            order = await _workflow.ReconcileAsync(order);
            return Ok(OrderViews.Customer(order, withAddress: true));
        }

        /// <summary>Suivi sans compte : vue limitée (pas d'adresse complète ni d'e-mail).</summary>
        [HttpGet("api/orders/track/{token}")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Suivi de la commande")]
        [SwaggerResponse(404, "Lien de suivi invalide")]
        public async Task<IActionResult> Track(string token)
        {
            Response.Headers.CacheControl = "no-store";
            Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            var order = token.Length is < 20 or > 64 ? null : await _orders.GetByTrackingTokenAsync(token);
            if (order == null) return NotFound(new { message = "Ce lien de suivi n’est pas valide." });
            order = await _workflow.ReconcileAsync(order);
            return Ok(OrderViews.Customer(order, withAddress: false));
        }
    }
}
