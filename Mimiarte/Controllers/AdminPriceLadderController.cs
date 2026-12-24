using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Domain.Pricing;
using Mimiarte.Api.Security;
using Mimiarte.Api.Utils;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Admin Tarifs, onglet « Échelle » : grille de prix par proportion × finition × format (R064, R065).
    /// Lecture ET édition réservées au SUPER-ADMIN (consigne de Min's). Chaque écriture passe par les garde-fous
    /// du domaine (fin en 9, marge de la tranche, ordre des tailles, toile encadrée > toile nue) : refus = rien d'écrit.
    /// </summary>
    [ApiController]
    [Mimiarte.Api.Services.Promotions.RecordsPriceChange]   // prix de la grille modifié = prix pratiqué relevé (prix barré légal)
    [Authorize(Roles = Roles.Admin)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Super-admin requis")]
    [Route("api/admin/pricing/ladder")]
    public class AdminPriceLadderController : Controller
    {
        private readonly IAdminAccessReader _access;
        private readonly PriceLadderService _service;
        private readonly IPriceLadderRepository _repo;
        private readonly IPriceLadderCosts _costs;
        private readonly MarginFees _fees;

        public AdminPriceLadderController(PriceLadderService service, IPriceLadderRepository repo, IPriceLadderCosts costs, MarginFees fees,
            IAdminAccessReader access)
        {
            _service = service; _repo = repo; _costs = costs; _fees = fees; _access = access;
        }

        /// <summary>Même garde que AdminMailboxController : profil super-admin, sinon 403. Appelée en tête de CHAQUE action.</summary>
        private async Task<IActionResult?> SuperAdminOnlyAsync(CancellationToken ct)
        {
            var profile = await _access.GetProfileAsync(User, ct);
            return profile?.IsSuperAdmin == true ? null
                : StatusCode(403, new { code = RequirePermissionAttribute.MissingCode, message = "Seul le super-admin gère la grille de prix." });
        }

        private string Actor() => User.FindFirst("email")?.Value ?? User.FindFirst("name")?.Value ?? User.Identity?.Name ?? "super-admin";

        [HttpGet]
        public async Task<IActionResult> Get(CancellationToken ct)
        {
            if (await SuperAdminOnlyAsync(ct) is { } refus) return refus;
            var ladder = await _repo.AllAsync(ct);
            var cost = await _costs.PaidCostsAsync(ct);
            return Ok(new
            {
                minMarginRate = _fees.MinMarginRate,
                largeCanvasMinMarginRate = _fees.LargeCanvasMinMarginRate,
                largeCanvasMinAreaCm2 = _fees.LargeCanvasMinAreaCm2,
                rows = ladder.Select(e =>
                {
                    var c = cost(e);
                    var rate = _fees.MinRateFor(e);
                    return new
                    {
                        id = e.Id, ratio = e.Ratio, finish = e.Finish, finishLabel = PriceLadderFinishes.Label(e.Finish), size = e.Size,
                        widthCm = e.WidthCm, heightCm = e.HeightCm, price = e.Price, paidCost = c, minRate = rate,
                        floor = c == null ? (int?)null : MarginFloor.MinPrice(c.Value, _fees, rate),
                        margin = c == null ? (decimal?)null : Math.Round(MarginFloor.Rate(e.Price, c.Value, _fees), 4),
                        updatedAt = e.UpdatedAt, updatedBy = e.UpdatedBy,
                    };
                }),
            });
        }

        public record PriceBody(int Price);

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Put(int id, [FromBody] PriceBody body, CancellationToken ct)
        {
            if (await SuperAdminOnlyAsync(ct) is { } refus) return refus;
            var r = await _service.UpdatePriceAsync(id, body.Price, Actor(), ct);
            return r.Ok ? Ok(r) : UnprocessableEntity(r);
        }

        /// <summary>Import CSV (même forme que l'export) ; dryRun=true par défaut : aperçu sans écriture.</summary>
        [HttpPost("import")]
        public async Task<IActionResult> Import([FromBody] string csv, [FromQuery] bool dryRun = true, CancellationToken ct = default)
        {
            if (await SuperAdminOnlyAsync(ct) is { } refus) return refus;
            var r = await _service.ImportAsync(csv, dryRun, Actor(), ct);
            return r.Ok ? Ok(r) : UnprocessableEntity(r);
        }

        [HttpGet("export")]
        public async Task<IActionResult> Export(CancellationToken ct)
        {
            if (await SuperAdminOnlyAsync(ct) is { } refus) return refus;
            return File(System.Text.Encoding.UTF8.GetBytes(PriceLadderCsv.Format(await _repo.AllAsync(ct))), "text/csv", "echelle-prix.csv");
        }

        [HttpGet("history")]
        public async Task<IActionResult> History([FromQuery] int take = 200, CancellationToken ct = default)
        {
            if (await SuperAdminOnlyAsync(ct) is { } refus) return refus;
            return Ok(await _repo.HistoryAsync(Math.Clamp(take, 1, 1000), ct));
        }
    }
}
