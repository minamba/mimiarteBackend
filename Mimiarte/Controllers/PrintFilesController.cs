using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Domain.Services;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Téléchargement du fichier d'impression HD par le fournisseur (Printumo…), sans compte :
    /// uniquement avec un lien signé et non expiré. Jamais indexé, jamais mis en cache public.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    [Route("api/print-files")]
    public class PrintFilesController : Controller
    {
        private readonly IPrintFileLinkService _links;
        private readonly IPrintFileStorage _files;
        private readonly IArtworkService _artworks;
        private readonly ILogger<PrintFilesController> _logger;

        private readonly ISignedPrintFileStore? _signed;

        public PrintFilesController(IPrintFileLinkService links, IPrintFileStorage files, IArtworkService artworks, ILogger<PrintFilesController> logger,
            ISignedPrintFileStore? signed = null)
        {
            _signed = signed;
            _links = links;
            _files = files;
            _artworks = artworks;
            _logger = logger;
        }

        [HttpGet("{token}")]
        public async Task<IActionResult> Download(string token)
        {
            var id = _links.Validate(token);
            if (id == null) return NotFound();   // lien faux ou expiré : même réponse, rien à deviner

            var artwork = await _artworks.GetArtworkByIdAsync(id.Value);
            var opened = artwork?.PrintFilePath == null ? null : _files.Open(artwork.PrintFilePath);
            if (opened == null) return NotFound();

            _logger.LogInformation("Fichier d'impression de l'œuvre {Id} téléchargé ({Agent}).", id, Request.Headers.UserAgent.ToString());
            Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            Response.Headers.CacheControl = "private, no-store";
            var (stream, type) = opened.Value;
            var name = $"{artwork!.Slug}{Path.GetExtension(artwork.PrintFilePath)}";
            return File(stream, type, name, enableRangeProcessing: true);
        }

        /// <summary>
        /// Fichier signé d'une tranche (P, M, G) : lien signé et non expiré seulement ; sha256 du manifeste revérifié ET
        /// fichier tiré du HD actuel (source du manifeste = sha256 du HD), sinon 404.
        /// </summary>
        [HttpGet("signe/{token}")]
        public async Task<IActionResult> DownloadSigned(string token)
        {
            if (_links.ValidateSigned(token) is not { } t || _signed == null) return NotFound();
            var artwork = await _artworks.GetArtworkByIdAsync(t.ArtworkId);
            if (artwork == null) return NotFound();
            var (state, _) = _signed.Verify(t.ArtworkId, t.Tranche, _files.Sha256Of(artwork.PrintFilePath));
            var path = state == SignedFileState.Ok ? _signed.PathOf(t.ArtworkId, t.Tranche) : null;
            if (path == null) return NotFound();

            _logger.LogInformation("Fichier signé {Tranche} de l'œuvre {Id} téléchargé ({Agent}).", t.Tranche, t.ArtworkId, Request.Headers.UserAgent.ToString());
            Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(path, "image/jpeg", $"{artwork.Slug}-signe-{t.Tranche}.jpg", enableRangeProcessing: true);
        }
    }
}
