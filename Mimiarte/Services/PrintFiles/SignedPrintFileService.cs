using Mimiarte.Api.Builders;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Services;
using SkiaSharp;

namespace Mimiarte.Api.Services.PrintFiles
{
    /// <summary>Present : fichier sur le disque ET tiré du HD actuel. Obsolete : fichier sur le disque tiré d'un autre HD (à redéposer).</summary>
    public sealed record SignedTrancheView(string Tranche, bool Required, bool Present, string? Sha256, string? ShortSha, int? Width, int? Height, long? Bytes, DateTime? Date,
        bool Obsolete = false);

    public sealed record SignedFilesView(int ArtworkId, bool HasHd, int? HdWidth, int? HdHeight, IReadOnlyList<string> Required, IReadOnlyList<SignedTrancheView> Tranches,
        bool? ImageReplaced = null, string? ImagePath = null);

    /// <summary>
    /// Dépôt des fichiers signés (lot B) et image du site en version signée (lot E). Droit « fichiers-signes ».
    /// Contrôles : <see cref="SignedFileRules.Check"/> ; même fichier deux fois = rien de réécrit, OK (idempotent).
    /// </summary>
    public class SignedPrintFileService
    {
        private readonly IArtworkService _artworks;
        private readonly IPrintFileStorage _hd;
        private readonly ISignedPrintFileStore _store;
        private readonly IOfferCalculator _offers;
        private readonly IArtworkViewModelBuilder? _images;
        private readonly ILogger<SignedPrintFileService> _logger;

        public SignedPrintFileService(IArtworkService artworks, IPrintFileStorage hd, ISignedPrintFileStore store, IOfferCalculator offers,
            ILogger<SignedPrintFileService> logger, IArtworkViewModelBuilder? images = null)
        {
            _artworks = artworks;
            _hd = hd;
            _store = store;
            _offers = offers;
            _logger = logger;
            _images = images;
        }

        public async Task<OperationResult<SignedFilesView>> GetAsync(int artworkId)
        {
            var artwork = await _artworks.GetArtworkByIdAsync(artworkId);
            if (artwork == null) return OperationResult<SignedFilesView>.NotFound("Œuvre introuvable.");
            return OperationResult<SignedFilesView>.Ok(await ViewAsync(artwork));
        }

        private async Task<SignedFilesView> ViewAsync(Mimiarte.Domain.Models.Artwork artwork, bool? replaced = null)
        {
            // Tranches requises : formats PROPOSÉS à la vente pour l'œuvre (même calcul que la fiche publique).
            var offer = (await _offers.LoadAsync()).Build(artwork);
            var (w, h) = (artwork.PrintWidth ?? artwork.ImageWidth ?? 0, artwork.PrintHeight ?? artwork.ImageHeight ?? 0);
            var required = w > 0 && h > 0 ? SignatureTranche.Required(offer, SignatureTranche.IsLandscape(w, h)) : Array.Empty<string>();
            var present = _store.List(artwork.Id);
            var hdSha = present.Count == 0 ? null : _hd.Sha256Of(artwork.PrintFilePath);
            var tranches = SignatureTranche.All.Select(t =>
            {
                present.TryGetValue(t, out var e);
                var onDisk = e != null && _store.PathOf(artwork.Id, t) != null;
                var fromHd = onDisk && SignedPrintFileStore.IsFromHd(e!, hdSha);
                return new SignedTrancheView(t, required.Contains(t), fromHd, fromHd ? e!.Sha256 : null, fromHd ? e!.Sha256[..12] : null,
                    fromHd ? e!.Width : null, fromHd ? e!.Height : null, fromHd ? e!.Bytes : null, fromHd ? e!.Date : null, onDisk && !fromHd);
            }).ToList();
            return new SignedFilesView(artwork.Id, !string.IsNullOrWhiteSpace(artwork.PrintFilePath), artwork.PrintWidth, artwork.PrintHeight,
                required, tranches, replaced, replaced == true ? artwork.ImagePath : null);
        }

        public async Task<OperationResult<SignedFilesView>> UploadAsync(int artworkId, string tranche, IFormFile? file, bool replaceImage, string author,
            CancellationToken ct = default)
        {
            tranche = (tranche ?? string.Empty).Trim().ToUpperInvariant();
            if (!SignatureTranche.IsValid(tranche)) return OperationResult<SignedFilesView>.Invalid($"Tranche « {tranche} » inconnue : P, M ou G.");
            var artwork = await _artworks.GetArtworkByIdAsync(artworkId);
            if (artwork == null) return OperationResult<SignedFilesView>.NotFound("Œuvre introuvable.");
            if (file == null || file.Length == 0) return OperationResult<SignedFilesView>.Invalid("Aucun fichier reçu.");
            if (file.Length > SignedFileRules.MaxBytes) return OperationResult<SignedFilesView>.Invalid("Le fichier dépasse 100 Mo (limite du fournisseur d’impression).");
            if (string.IsNullOrWhiteSpace(artwork.PrintFilePath))
                return OperationResult<SignedFilesView>.Invalid("Cette œuvre n’a pas de fichier HD : déposez d’abord le HD non signé.");

            var temp = _store.NewTempPath(artworkId);
            try
            {
                await using (var output = File.Create(temp))
                await using (var input = file.OpenReadStream())
                    await input.CopyToAsync(output, ct);
                var bytes = new FileInfo(temp).Length;
                JpegInfo? jpeg;
                await using (var check = File.OpenRead(temp)) jpeg = SignedFileRules.ReadJpeg(check);
                var sha = ISignedPrintFileStore.Sha256Of(temp);
                var hdSha = _hd.Sha256Of(artwork.PrintFilePath);
                if (hdSha == null) return OperationResult<SignedFilesView>.Invalid("Le fichier HD de l’œuvre est introuvable sur le disque.");

                var refusal = SignedFileRules.Check(tranche, jpeg, bytes, sha, artwork.PrintWidth, artwork.PrintHeight, hdSha);
                if (refusal != null)
                {
                    _logger.LogWarning("Fichier signé {Tranche} refusé pour l'œuvre {Id} ({Author}) : {Reason}", tranche, artworkId, author, refusal);
                    return OperationResult<SignedFilesView>.Invalid(refusal);
                }

                var previous = _store.Verify(artworkId, tranche, hdSha);
                if (previous.State == SignedFileState.Ok && string.Equals(previous.Entry!.Sha256, sha, StringComparison.OrdinalIgnoreCase))
                    _logger.LogInformation("Fichier signé {Tranche} de l'œuvre {Id} déjà présent (sha256 {Sha}) : rien de réécrit ({Author}).", tranche, artworkId, sha, author);
                else
                {
                    _store.Commit(artworkId, temp, new SignedFileEntry(tranche, sha, jpeg!.Width, jpeg.Height, bytes, DateTime.UtcNow, hdSha, author));
                    _logger.LogInformation("Fichier signé {Tranche} déposé pour l'œuvre {Id} : sha256 {Sha}, {W}×{H}, {Bytes} octets, par {Author}.",
                        tranche, artworkId, sha, jpeg.Width, jpeg.Height, bytes, author);
                }
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }

            if (replaceImage && tranche == SignatureTranche.G)
            {
                var replaced = await ReplaceSiteImageAsync(artwork, ct);
                if (replaced.Status != OperationStatus.Success) return OperationResult<SignedFilesView>.Invalid(replaced.Message ?? "Image du site non remplacée.");
                var fresh = await _artworks.GetArtworkByIdAsync(artworkId) ?? artwork;
                return OperationResult<SignedFilesView>.Ok(await ViewAsync(fresh, true));
            }
            return OperationResult<SignedFilesView>.Ok(await ViewAsync(artwork, replaceImage ? false : null));
        }

        /// <summary>
        /// Lot E : l'image du site devient la vue web de la tranche G, à la même taille en pixels que l'image actuelle
        /// (réduction seule, proportions du fichier G gardées : jamais étirée), dans le format actuel de l'image, puis passe
        /// par le chemin existant de remplacement (nouveau nom GUID, ancienne image et vignettes effacées, vignettes refaites).
        /// </summary>
        public async Task<OperationResult<bool>> ReplaceSiteImageAsync(Mimiarte.Domain.Models.Artwork artwork, CancellationToken ct = default)
        {
            if (_images == null) return OperationResult<bool>.Invalid("Remplacement d’image indisponible.");
            var source = _store.PathOf(artwork.Id, SignatureTranche.G);
            if (source == null) return OperationResult<bool>.Invalid("Fichier signé G absent.");
            if (artwork.ImageWidth is not > 0 || artwork.ImageHeight is not > 0 || string.IsNullOrWhiteSpace(artwork.ImagePath))
                return OperationResult<bool>.Invalid("L’œuvre n’a pas d’image du site (dimensions inconnues) : rien n’est remplacé.");

            var (bytes, width, height, ext, type) = BuildWebImage(source, artwork.ImageWidth.Value, artwork.ImagePath!);

            // Contrôle des 2 % entre le HD et l'image du site (même règle que le dépôt du HD).
            if (artwork.PrintWidth is > 0 && artwork.PrintHeight is > 0
                && Math.Abs(((double)width / height) / ((double)artwork.PrintWidth.Value / artwork.PrintHeight.Value) - 1) > 0.02)
                return OperationResult<bool>.Invalid("Proportions de l’image signée trop éloignées du HD (plus de 2 %).");

            using var ms = new MemoryStream(bytes);
            var form = new FormFile(ms, 0, bytes.Length, "file", $"{artwork.Slug ?? artwork.Id.ToString()}-signe{ext}")
            {
                Headers = new HeaderDictionary(),
                ContentType = type,
            };
            var result = await _images.UpdateImageAsync(artwork.Id, new ArtworkImageUploadRequest
            {
                File = form,
                Alt = artwork.ImageAlt,
                Framing = artwork.ImageFraming,
                Width = width,
                Height = height,
            });
            if (result.Status != OperationStatus.Success) return OperationResult<bool>.Invalid(result.Message ?? "Image du site non remplacée.");
            _logger.LogInformation("Image du site de l'œuvre {Id} remplacée par la version signée (G) : {W}×{H}.", artwork.Id, width, height);
            return OperationResult<bool>.Ok(true);
        }

        /// <summary>Réduit le fichier G à la largeur de l'image actuelle (jamais d'agrandissement), dans le format de l'image actuelle.</summary>
        public static (byte[] Bytes, int Width, int Height, string Ext, string Type) BuildWebImage(string sourcePath, int targetWidth, string currentImagePath)
        {
            using var codec = SKCodec.Create(sourcePath) ?? throw new InvalidOperationException("Fichier G illisible.");
            using var original = SKBitmap.Decode(codec) ?? throw new InvalidOperationException("Fichier G illisible.");
            var width = Math.Min(targetWidth, original.Width);
            var height = (int)Math.Round(original.Height * (double)width / original.Width, MidpointRounding.AwayFromZero);
            using var resized = width == original.Width ? original.Copy()
                : original.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque), new SKSamplingOptions(SKCubicResampler.Mitchell))
                  ?? throw new InvalidOperationException("Redimensionnement impossible.");
            using var image = SKImage.FromBitmap(resized);
            var (format, ext, type) = Path.GetExtension(currentImagePath).ToLowerInvariant() switch
            {
                ".png" => (SKEncodedImageFormat.Png, ".png", "image/png"),
                ".webp" => (SKEncodedImageFormat.Webp, ".webp", "image/webp"),
                _ => (SKEncodedImageFormat.Jpeg, ".jpg", "image/jpeg"),
            };
            using var data = image.Encode(format, 92) ?? throw new InvalidOperationException("Encodage impossible.");
            return (data.ToArray(), width, height, ext, type);
        }
    }
}
