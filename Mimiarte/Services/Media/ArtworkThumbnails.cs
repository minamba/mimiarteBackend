using System.Text.RegularExpressions;
using Mimiarte.Api.ViewModels;
using SkiaSharp;

namespace Mimiarte.Api.Services.Media
{
    /// <summary>
    /// Vignettes WebP des images d'œuvres, pour les cartes et les grilles (srcset).
    /// L'image d'origine (<c>imagePath</c>) n'est jamais modifiée : la page de l'œuvre et le zoom la gardent.
    /// Aucune donnée en base : le nom de chaque vignette se déduit de celui de l'image d'origine.
    /// </summary>
    public interface IArtworkThumbnails
    {
        /// <summary>Vignettes déjà présentes sur le disque pour cette image (liste vide : le site garde imagePath).</summary>
        IReadOnlyList<ThumbnailViewModel> List(string? imagePath);

        /// <summary>Crée les vignettes manquantes (idempotent, une image à la fois). Rien à faire : résultat vide.</summary>
        Task<ThumbnailRun> EnsureAsync(string? imagePath, CancellationToken ct = default);

        /// <summary>Supprime les vignettes d'une image (quand l'image d'origine est remplacée ou supprimée).</summary>
        void Delete(string? imagePath);
    }

    /// <summary>Bilan d'une génération : vignettes créées et déjà présentes (largeurs en px).</summary>
    public sealed record ThumbnailRun(IReadOnlyList<int> Created, IReadOnlyList<int> Existing);

    /// <summary>Règles pures (sans disque) : largeurs, taille homothétique, noms des fichiers.</summary>
    public static class ThumbnailRules
    {
        /// <summary>Largeurs proposées au navigateur (px). Grille : 800 px environ.</summary>
        public static readonly IReadOnlyList<int> Widths = new[] { 400, 800, 1200 };

        /// <summary>Version des réglages de génération : la changer crée de nouveaux noms (cache « immutable » sans risque).</summary>
        public const int Version = 1;

        /// <summary>Qualité WebP (0-100) : ~70-120 Ko à 800 px pour les œuvres du site.</summary>
        public const int Quality = 78;

        /// <summary>Largeur de la vignette de grille et son poids maximal (signalement d'Adam : &lt; 150 Ko).</summary>
        public const int GridWidth = 800;
        public const int MaxGridBytes = 150 * 1024;
        public const int MinQuality = 54;

        public const string Folder = "artworks";
        public const string SubFolder = "vignettes";

        /// <summary>Largeurs utiles pour une image de cette largeur : jamais d'agrandissement (ni de copie à l'identique).</summary>
        public static IReadOnlyList<int> WidthsFor(int originalWidth)
            => Widths.Where(w => w < originalWidth).ToList();

        /// <summary>Hauteur homothétique (arrondie au pixel le plus proche) : même proportion que l'original, à 1 px près.</summary>
        public static int HeightFor(int originalWidth, int originalHeight, int width)
            => Math.Max(1, (int)Math.Round((double)width * originalHeight / originalWidth, MidpointRounding.AwayFromZero));

        // Image d'origine d'une œuvre : /media/artworks/<nom>.<ext>, nom fait de lettres, chiffres, - ou _.
        private static readonly Regex Original = new(@"^/artworks/(?<stem>[A-Za-z0-9_-]{1,100})\.(webp|jpg|jpeg|png)$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>Nom de base de l'image d'origine (sans extension), ou null si ce n'est pas une image d'œuvre.</summary>
        public static string? StemOf(string? imagePath, string requestPath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !imagePath.StartsWith(requestPath + "/", StringComparison.Ordinal)) return null;
            var m = Original.Match(imagePath[requestPath.Length..]);
            return m.Success ? m.Groups["stem"].Value : null;
        }

        /// <summary>Nom du fichier d'une vignette : &lt;nom&gt;-&lt;largeur&gt;w-v&lt;version&gt;.webp (versionné, donc cache long).</summary>
        public static string FileName(string stem, int width) => $"{stem}-{width}w-v{Version}.webp";
    }

    public class ArtworkThumbnails : IArtworkThumbnails
    {
        // Une seule image traitée à la fois (mémoire du serveur) ; partagé par toute l'application.
        private static readonly SemaphoreSlim OneAtATime = new(1, 1);

        private readonly string? _publicPath;
        private readonly string _requestPath;
        private readonly ILogger<ArtworkThumbnails> _logger;

        public ArtworkThumbnails(IConfiguration config, ILogger<ArtworkThumbnails> logger)
        {
            _publicPath = string.IsNullOrWhiteSpace(config["Storage:PublicPath"]) ? null : config["Storage:PublicPath"];
            _requestPath = (config["Storage:PublicRequestPath"] ?? "/media").TrimEnd('/');
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        private string Directory_ => Path.Combine(_publicPath!, ThumbnailRules.Folder, ThumbnailRules.SubFolder);
        private string Url(string fileName) => $"{_requestPath}/{ThumbnailRules.Folder}/{ThumbnailRules.SubFolder}/{fileName}";

        public IReadOnlyList<ThumbnailViewModel> List(string? imagePath)
        {
            var stem = _publicPath == null ? null : ThumbnailRules.StemOf(imagePath, _requestPath);
            if (stem == null) return Array.Empty<ThumbnailViewModel>();
            return ThumbnailRules.Widths
                .Where(w => File.Exists(Path.Combine(Directory_, ThumbnailRules.FileName(stem, w))))
                .Select(w => new ThumbnailViewModel { Width = w, Url = Url(ThumbnailRules.FileName(stem, w)) })
                .ToList();
        }

        public async Task<ThumbnailRun> EnsureAsync(string? imagePath, CancellationToken ct = default)
        {
            var empty = new ThumbnailRun(Array.Empty<int>(), Array.Empty<int>());
            var stem = _publicPath == null ? null : ThumbnailRules.StemOf(imagePath, _requestPath);
            if (stem == null) return empty;
            var source = Path.Combine(_publicPath!, ThumbnailRules.Folder, Path.GetFileName(imagePath!));
            if (!File.Exists(source)) return empty;

            await OneAtATime.WaitAsync(ct);
            try
            {
                using var codec = SKCodec.Create(source) ?? throw new InvalidOperationException("Image illisible.");
                int width = codec.Info.Width, height = codec.Info.Height;
                var wanted = ThumbnailRules.WidthsFor(width);
                var existing = wanted.Where(w => File.Exists(Path.Combine(Directory_, ThumbnailRules.FileName(stem, w)))).ToList();
                var missing = wanted.Except(existing).ToList();
                if (missing.Count == 0) return new ThumbnailRun(Array.Empty<int>(), existing);

                Directory.CreateDirectory(Directory_);
                using var original = SKBitmap.Decode(codec) ?? throw new InvalidOperationException("Image illisible.");
                var created = new List<int>();
                foreach (var w in missing)
                {
                    ct.ThrowIfCancellationRequested();
                    var h = ThumbnailRules.HeightFor(width, height, w);
                    using var resized = original.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque),
                        new SKSamplingOptions(SKCubicResampler.Mitchell)) ?? throw new InvalidOperationException("Redimensionnement impossible.");
                    using var image = SKImage.FromBitmap(resized);
                    var bytes = Encode(image, ThumbnailRules.Quality);
                    // Taille de grille (≤ 800 px) : 150 Ko au plus ; qualité baissée par paliers si une œuvre très détaillée dépasse.
                    for (var q = ThumbnailRules.Quality - 8; w <= ThumbnailRules.GridWidth && bytes.Length > ThumbnailRules.MaxGridBytes && q >= ThumbnailRules.MinQuality; q -= 8)
                        bytes = Encode(image, q);

                    // Écriture dans un fichier temporaire puis renommage : jamais de vignette à moitié écrite servie (et mise en cache).
                    var target = Path.Combine(Directory_, ThumbnailRules.FileName(stem, w));
                    var temp = target + $".{Guid.NewGuid():N}.tmp";
                    await File.WriteAllBytesAsync(temp, bytes, ct);
                    try { File.Move(temp, target, overwrite: false); created.Add(w); }
                    catch (IOException) when (File.Exists(target)) { File.Delete(temp); existing.Add(w); }
                }
                _logger.LogInformation("Vignettes de {Stem} : {Created} créée(s), {Existing} déjà présente(s).", stem, created.Count, existing.Count);
                return new ThumbnailRun(created, existing);
            }
            finally
            {
                OneAtATime.Release();
            }
        }

        private static byte[] Encode(SKImage image, int quality)
        {
            using var data = image.Encode(SKEncodedImageFormat.Webp, quality) ?? throw new InvalidOperationException("Encodage impossible.");
            return data.ToArray();
        }

        public void Delete(string? imagePath)
        {
            var stem = _publicPath == null ? null : ThumbnailRules.StemOf(imagePath, _requestPath);
            if (stem == null) return;
            foreach (var w in ThumbnailRules.Widths)
            {
                var file = Path.Combine(Directory_, ThumbnailRules.FileName(stem, w));
                try { if (File.Exists(file)) File.Delete(file); }
                catch (IOException ex) { _logger.LogWarning(ex, "Suppression impossible de la vignette {File}.", file); }
            }
        }
    }
}
