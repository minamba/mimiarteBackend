using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Showcase;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>Vitrines publiques calculées côté serveur (Best-sellers d'après les ventes réelles).</summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/artworks")]
    public class ArtworkShowcaseController : ControllerBase
    {
        private readonly IBestSellerRepository _sales;

        public ArtworkShowcaseController(IBestSellerRepository sales) => _sales = sales;

        /// <summary>
        /// Œuvres les plus vendues (90 jours), dans l'ordre, SANS les quantités (chiffre d'affaires non public).
        /// <c>ranked</c> = false : trop peu de ventes, le site affiche « Nos coups de cœur » à la place.
        /// </summary>
        [HttpGet("best-sellers")]
        [SwaggerResponse(200, "Identifiants des œuvres les plus vendues")]
        public async Task<IActionResult> BestSellers(CancellationToken ct)
        {
            var ids = BestSellerRules.Rank(await _sales.GetSalesSinceAsync(DateTime.UtcNow.AddDays(-BestSellerRules.PeriodDays), ct));
            Response.Headers.CacheControl = "public, max-age=600";
            return Ok(new { ranked = ids.Count > 0, artworkIds = ids, periodDays = BestSellerRules.PeriodDays });
        }
    }
}
