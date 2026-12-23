using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Admin « Livraison » (rôle Admin, droit Tarifs) : tarifs par pays et palier, règle d'ajustement, délais, douane,
    /// pays actif, chargement des grilles Printumo (aperçu puis « Appliquer »), lignes « à valider », historique.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Tarifs)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Rôle Admin requis")]
    [Route("api/admin/shipping")]
    public class AdminShippingController : Controller
    {
        private readonly ShippingRateService _service;

        public AdminShippingController(ShippingRateService service) => _service = service;

        private string Actor() => User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name ?? "admin";

        private static object View(ShippingRate r) => new
        {
            country = r.Country,
            countryName = AddressRules.CountryName(r.Country),
            tier = r.Tier,
            tierLabel = ShippingTiers.Label(r.Tier),
            cost = r.CostCents / 100m,
            costAdditional = r.CostAdditionalCents / 100m,
            ruleKind = r.RuleKind,
            ruleValue = r.RuleValue,
            roundCents = r.RoundCents,
            ruleText = ShippingRateService.RuleText(r),
            price = r.PriceCents / 100m,
            additionalPrice = r.AdditionalPriceCents / 100m,
            minDays = r.MinDays,
            maxDays = r.MaxDays,
            dutiesNotice = r.DutiesNotice,
            enabled = r.Enabled,
            pendingReason = r.PendingReason,
            pendingCost = r.PendingCostCents / 100m,
            updatedAt = r.UpdatedAt,
            updatedBy = r.UpdatedBy,
        };

        private static object PlanView(ShippingPlanLine l) => new
        {
            country = l.Country,
            countryName = AddressRules.CountryName(l.Country),
            tier = l.Tier,
            tierLabel = ShippingTiers.Label(l.Tier),
            kind = l.Kind switch { ShippingChangeKind.New => "nouveau", ShippingChangeKind.Removed => "retire", ShippingChangeKind.Updated => "modifie", _ => "inchange" },
            oldCost = l.OldCost / 100m, newCost = l.NewCost / 100m,
            oldPrice = l.OldPrice / 100m, newPrice = l.NewPrice / 100m,
            increasePercent = l.IncreasePercent,
            held = l.Held, holdReason = l.HoldReason,
        };

        private static object Result(ShippingLoadResult r) => new
        {
            success = r.Success,
            error = r.Error,
            runId = r.Run?.Id,
            status = r.Run?.Status,
            message = r.Run?.Message,
            lines = r.Plan.Where(l => l.Kind != ShippingChangeKind.Unchanged).Select(PlanView),
            unchanged = r.Plan.Count(l => l.Kind == ShippingChangeKind.Unchanged),
            ignored = r.Ignored,
        };

        [HttpGet]
        [SwaggerResponse(200, "Tarifs, règles, paliers, derniers chargements")]
        public async Task<IActionResult> Get()
        {
            var rates = await _service.GetAllAsync();
            var imports = await _service.ImportsAsync();
            return Ok(new
            {
                rates = rates.Select(View),
                families = ShippingTiers.Families.Select(t => new { family = t, label = ShippingTiers.FamilyLabel(t) }),
                ruleKinds = ShippingRuleKinds.All,
                imports = imports.Select(i => new { i.Id, i.CreatedAt, i.Trigger, i.Status, i.Actor, i.Applied, i.Held, i.Unchanged, i.Message }),
                maxAutoIncreasePercent = ShippingImportPlanner.MaxAutoIncreasePercent,
                maxDecreasePercent = ShippingImportPlanner.MaxDecreasePercent,
                nonEuDefault = _service.NonEuDefault() is var d ? new { ruleKind = d.NonEuRuleKind, ruleValue = d.NonEuRuleValue, roundCents = d.NonEuRoundCents } : null,
            });
        }

        [HttpPost("non-eu-rule")]
        [SwaggerResponse(200, "Règle appliquée à toutes les lignes hors UE (nombre de lignes modifiées)")]
        [SwaggerResponse(400, "Saisie invalide (message)")]
        public async Task<IActionResult> NonEuRule([FromBody] ShippingRateUpdate rule)
        {
            var (count, error) = await _service.ApplyNonEuRuleAsync(rule, Actor());
            return error != null ? BadRequest(new { message = error }) : Ok(new { updated = count });
        }

        [HttpGet("history")]
        [SwaggerResponse(200, "Historique des modifications (qui, quand, ancien → nouveau)")]
        public async Task<IActionResult> History() => Ok(await _service.HistoryAsync());

        [HttpPut("{country}/{tier}")]
        [SwaggerResponse(200, "Ligne modifiée")]
        [SwaggerResponse(400, "Saisie invalide (message)")]
        public async Task<IActionResult> Update(string country, string tier, [FromBody] ShippingRateUpdate update)
        {
            var (rate, error) = await _service.UpdateAsync(country, tier, update, Actor());
            return error != null ? BadRequest(new { message = error }) : Ok(View(rate!));
        }

        [HttpPost("{country}/{tier}/resolve")]
        [SwaggerResponse(200, "Ligne « à valider » acceptée ou refusée")]
        public async Task<IActionResult> Resolve(string country, string tier, [FromQuery] bool accept)
        {
            var (rate, error) = await _service.ResolveAsync(country, tier, accept, Actor());
            return error != null ? BadRequest(new { message = error }) : Ok(View(rate!));
        }

        [HttpPost("load")]
        [SwaggerResponse(200, "Aperçu des changements (rien n'est appliqué)")]
        public async Task<IActionResult> Load(CancellationToken ct)
        {
            var r = await _service.PreviewAsync(Actor(), ct);
            return r.Success ? Ok(Result(r)) : UnprocessableEntity(Result(r));
        }

        [HttpPost("load/{runId:int}/apply")]
        [SwaggerResponse(200, "Aperçu appliqué")]
        public async Task<IActionResult> Apply(int runId, CancellationToken ct)
        {
            var r = await _service.ApplyPreviewAsync(runId, Actor(), ct);
            return r.Success ? Ok(Result(r)) : Conflict(Result(r));
        }
    }
}
