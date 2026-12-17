using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Services.Currency;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Taux de change (BCE) pour afficher, À TITRE INDICATIF, les prix dans la monnaie du visiteur.
    /// Le paiement et toutes les commandes restent en euros.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/site/rates")]
    public class ExchangeRatesController : ControllerBase
    {
        private readonly ExchangeRateService _rates;
        public ExchangeRatesController(ExchangeRateService rates) => _rates = rates;

        [HttpGet]
        public async Task<IActionResult> Get(CancellationToken ct)
        {
            var rates = await _rates.GetAsync(ct);
            Response.Headers.CacheControl = "public, max-age=3600";
            return Ok(new { @base = "EUR", date = rates?.Date, rates = rates?.Rates ?? new Dictionary<string, decimal>() });
        }
    }
}
