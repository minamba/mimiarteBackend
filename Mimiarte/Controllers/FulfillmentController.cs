using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>Fabrication et livraison : quel fournisseur reçoit les commandes, et lesquels sont prêts.</summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Commandes, AdminPermissions.Tarifs)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Rôle Admin requis")]
    [Route("api/admin/fulfillment")]
    public class FulfillmentController : Controller
    {
        private readonly IFulfillmentProviderResolver _resolver;
        private readonly IOptionsSnapshot<FulfillmentOptions> _options;

        public FulfillmentController(IFulfillmentProviderResolver resolver, IOptionsSnapshot<FulfillmentOptions> options)
        {
            _resolver = resolver;
            _options = options;
        }

        [HttpGet]
        [SwaggerResponse(200, "Fournisseur actif (celui des nouvelles commandes) et fournisseurs disponibles")]
        public IActionResult GetStatus()
        {
            var current = _resolver.Current;
            return Ok(new
            {
                requested = _options.Value.Provider,
                current = current.Name,
                fallback = !string.Equals(current.Name, _options.Value.Provider, StringComparison.OrdinalIgnoreCase),
                providers = _resolver.All.Select(p => new { name = p.Name, displayName = p.DisplayName, configured = p.IsConfigured }),
            });
        }
    }
}
