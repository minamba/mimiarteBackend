using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Services.Analytics;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Pays du visiteur, pour choisir la langue du site à la première visite (choix de l'utilisateur, 2026-12-16).
    /// Même base GeoIP que la mesure d'audience ; l'adresse IP n'est ni renvoyée ni conservée.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/site/geo")]
    public class GeoController : ControllerBase
    {
        private readonly GeoIpService _geo;
        public GeoController(GeoIpService geo) => _geo = geo;

        [HttpGet]
        public IActionResult Get()
        {
            var country = _geo.CountryOf(HttpContext);   // vraie adresse du visiteur, même derrière le proxy
            Response.Headers.CacheControl = "private, no-store";
            return Ok(new { country = country == GeoIpService.Local ? null : country });
        }
    }
}
