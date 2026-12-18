using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Media;
using Mimiarte.Api.Utils;
using Mimiarte.Security;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Admin · médias des œuvres (droit « oeuvres ») : rattrapage des vignettes des œuvres publiées avant leur création.
    /// POST /api/admin/media/vignettes?essai=true : compte sans rien écrire ; sans « essai » : crée les vignettes manquantes.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Oeuvres)]
    [Route("api/admin/media")]
    public class AdminMediaController : Controller
    {
        private readonly ThumbnailBackfill _backfill;

        public AdminMediaController(ThumbnailBackfill backfill)
        {
            _backfill = backfill ?? throw new ArgumentNullException(nameof(backfill));
        }

        [HttpPost("vignettes")]
        public async Task<IActionResult> Backfill([FromQuery] bool essai = false)
            => Ok(await _backfill.RunAsync(essai, HttpContext.RequestAborted));
    }
}
