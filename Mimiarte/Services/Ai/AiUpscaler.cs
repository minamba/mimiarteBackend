using Microsoft.AspNetCore.Http;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Services.Ai
{
    /// <summary>Résultat d'un agrandissement : fichier obtenu, facteur appliqué, crédits consommés.</summary>
    public record UpscaleResult(byte[] Bytes, int Factor, decimal Credits);

    /// <summary>
    /// Agrandissement d'une image par kie.ai pour en faire un fichier d'impression HD, avec nouvelles tentatives
    /// quand kie.ai est momentanément saturé (cas fréquent : « The service is busy », erreur 500).
    /// Sert à la création par IA et au bouton « Créer le fichier HD avec l'IA » de la fiche œuvre.
    /// </summary>
    public class AiUpscaler
    {
        /// <summary>
        /// Essais par défaut (bouton « Créer le fichier HD avec l'IA », nouvelles tentatives en arrière-plan) : 3, espacés de 20 puis 40 s.
        /// Pendant une génération, on n'en fait que 2 (GenerationAttempts) : l'image 4K sert de fichier d'impression en attendant,
        /// et l'agrandissement est retenté en arrière-plan 10 puis 30 minutes plus tard. Personne n'attend donc kie.ai.
        /// </summary>
        public const int Attempts = 3;
        public const int GenerationAttempts = 2;
        /// <summary>Un agrandissement réussi prend 1 à 2 minutes : au-delà de 5, la tâche est considérée comme bloquée.</summary>
        private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

        private readonly KieClient _kie;
        private readonly ILogger<AiUpscaler> _logger;

        public AiUpscaler(KieClient kie, ILogger<AiUpscaler> logger)
        {
            _kie = kie;
            _logger = logger;
        }

        /// <summary>Agrandit l'image (×4 si elle est petite, sinon ×2). Lève la dernière erreur si tous les essais échouent.</summary>
        public async Task<UpscaleResult> UpscaleAsync(byte[] source, string name, Func<int, Task>? onAttempt, CancellationToken ct, int attempts = Attempts)
        {
            var (w, h) = ImageProcessor.Size(source);
            var factor = ImageProcessor.BestUpscaleFactor(w, h);
            var prepared = ImageProcessor.ForUpscale(source);   // JPEG ≤ 16,7 Mpx (≤ 20 Mo)
            string? url = null;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (onAttempt != null) await onAttempt(attempt);
                    url ??= await _kie.UploadAsync(prepared.Bytes, $"{name}.jpg", "image/jpeg", ct);
                    var task = await _kie.CreateUpscaleTaskAsync(url, factor, ct);
                    var done = await _kie.WaitAsync(task, Timeout, ct);
                    return new UpscaleResult(await _kie.DownloadAsync(done.Url, ct), factor, done.Credits);
                }
                catch (Exception ex) when ((ex is KieException or HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
                {
                    var retryable = ex is not KieException k || k.Retryable;
                    _logger.LogWarning("Agrandissement {Name}, essai {Attempt}/{Max} : {Message}", name, attempt, attempts, ex.Message);
                    if (!retryable || attempt >= attempts) throw;
                    await Task.Delay(TimeSpan.FromSeconds(20 * Math.Pow(2, attempt - 1)), ct);
                }
            }
        }
    }

    /// <summary>
    /// « Créer le fichier HD avec l'IA » depuis la fiche d'une œuvre : agrandit la meilleure image disponible
    /// (le fichier HD actuel s'il existe, sinon l'image du site) et l'enregistre comme fichier d'impression.
    /// </summary>
    public class AiPrintFileService
    {
        /// <summary>Au-delà, le fichier est déjà assez grand pour tous les formats (150 cm à 100 ppp = 5 906 px).</summary>
        public const int AlreadyHdLongSide = 9000;

        private readonly IArtworkService _artworks;
        private readonly IArtworkViewModelBuilder _builder;
        private readonly IFileStorageService _images;
        private readonly IPrintFileStorage _printFiles;
        private readonly AiUpscaler _upscaler;

        public AiPrintFileService(IArtworkService artworks, IArtworkViewModelBuilder builder, IFileStorageService images,
            IPrintFileStorage printFiles, AiUpscaler upscaler)
        {
            _artworks = artworks;
            _builder = builder;
            _images = images;
            _printFiles = printFiles;
            _upscaler = upscaler;
        }

        public async Task<OperationResult<ArtworkViewModel>> CreateAsync(int artworkId, CancellationToken ct)
        {
            var artwork = await _artworks.GetArtworkByIdAsync(artworkId);
            if (artwork == null) return OperationResult<ArtworkViewModel>.NotFound("Œuvre introuvable.");
            if (artwork.PrintWidth is int pw && artwork.PrintHeight is int ph && Math.Max(pw, ph) >= AlreadyHdLongSide)
                return OperationResult<ArtworkViewModel>.Invalid("Le fichier HD est déjà en très haute définition : rien à agrandir.");

            byte[]? source = null;
            if (!string.IsNullOrEmpty(artwork.PrintFilePath) && _printFiles.Open(artwork.PrintFilePath) is { } file)
            {
                await using var stream = file.Stream;
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, ct);
                source = copy.ToArray();
            }
            source ??= await _images.ReadImageAsync(artwork.ImagePath, ct);
            if (source == null) return OperationResult<ArtworkViewModel>.Invalid("Ajoutez d'abord l'image de l'œuvre.");

            UpscaleResult result;
            try
            {
                result = await _upscaler.UpscaleAsync(source, $"mimiarte-{artworkId}", null, ct);
            }
            catch (KieException ex)
            {
                return OperationResult<ArtworkViewModel>.Invalid($"{ex.Message} Réessayez dans quelques minutes.");
            }
            catch (HttpRequestException)
            {
                return OperationResult<ArtworkViewModel>.Invalid("kie.ai ne répond pas. Réessayez dans quelques minutes.");
            }

            var form = new FormFile(new MemoryStream(result.Bytes), 0, result.Bytes.Length, "file", "print.jpg")
            {
                Headers = new HeaderDictionary(),
                ContentType = "image/jpeg",
            };
            return await _builder.UpdatePrintFileAsync(artworkId, form, ct);
        }
    }
}
