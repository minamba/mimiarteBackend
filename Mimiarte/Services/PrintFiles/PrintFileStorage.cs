using Mimiarte.Api.Services;

namespace Mimiarte.Api.Services.PrintFiles
{
    public record StoredPrintFile(string RelativePath, int Width, int Height, long Bytes, string ContentType);

    public interface IPrintFileStorage
    {
        /// <summary>Vérifie (format réel, taille) et range le fichier HD dans le stockage privé. Lève ImageValidationException.</summary>
        Task<StoredPrintFile> SaveAsync(IFormFile file, CancellationToken ct = default);

        /// <summary>Ouvre un fichier HD en lecture (null s'il n'existe plus).</summary>
        (Stream Stream, string ContentType)? Open(string relativePath);

        void Delete(string? relativePath);
    }

    public static class PrintFileStorageExtensions
    {
        /// <summary>sha256 (hexadécimal minuscule) du fichier HD, lu en flux ; null si le chemin est vide ou le fichier absent.</summary>
        public static string? Sha256Of(this IPrintFileStorage storage, string? relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            var opened = storage.Open(relativePath);
            if (opened == null) return null;
            using var stream = opened.Value.Stream;
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
        }
    }

    /// <summary>
    /// Fichiers d'impression HD : rangés dans Storage:PrivatePath/print, JAMAIS servis par /media.
    /// Le fournisseur les télécharge par un lien temporaire signé (PrintFileLinkService).
    /// </summary>
    public class PrintFileStorage : IPrintFileStorage
    {
        public const long MaxBytes = 100L * 1024 * 1024;   // limite du fournisseur (Printumo : 100 Mo)
        private const string Folder = "print";

        private readonly string _root;
        private readonly ILogger<PrintFileStorage> _logger;

        public PrintFileStorage(IConfiguration config, ILogger<PrintFileStorage> logger)
        {
            _root = Path.GetFullPath(config["Storage:PrivatePath"]
                ?? throw new InvalidOperationException("Storage:PrivatePath manquant."));
            _logger = logger;
        }

        public async Task<StoredPrintFile> SaveAsync(IFormFile file, CancellationToken ct = default)
        {
            if (file == null || file.Length == 0) throw new ImageValidationException("Aucun fichier reçu.");
            if (file.Length > MaxBytes) throw new ImageValidationException("Le fichier dépasse 100 Mo (limite du fournisseur d'impression).");

            var directory = Path.Combine(_root, Folder);
            Directory.CreateDirectory(directory);
            var temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var output = File.Create(temp))
                await using (var input = file.OpenReadStream())
                    await input.CopyToAsync(output, ct);

                ImageHeaderReader.ImageInfo? info;
                await using (var check = File.OpenRead(temp))
                    info = ImageHeaderReader.Read(check);
                if (info == null)
                    throw new ImageValidationException("Format non pris en charge. Utilisez un fichier JPEG, PNG ou TIFF.");

                var name = $"{Guid.NewGuid():N}{info.Extension}";
                File.Move(temp, Path.Combine(directory, name));
                _logger.LogInformation("Fichier d'impression enregistré : {Name} ({Width}×{Height}, {Bytes} octets).", name, info.Width, info.Height, file.Length);
                return new StoredPrintFile($"{Folder}/{name}", info.Width, info.Height, file.Length, info.ContentType);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        public (Stream Stream, string ContentType)? Open(string relativePath)
        {
            var path = Resolve(relativePath);
            if (path == null || !File.Exists(path)) return null;
            var type = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".tif" or ".tiff" => "image/tiff",
                _ => "image/jpeg",
            };
            return (File.OpenRead(path), type);
        }

        public void Delete(string? relativePath)
        {
            var path = Resolve(relativePath);
            if (path == null || !File.Exists(path)) return;
            try { File.Delete(path); }
            catch (IOException ex) { _logger.LogWarning(ex, "Fichier d'impression {Path} non supprimé.", relativePath); }
        }

        /// <summary>Chemin absolu, uniquement à l'intérieur du dossier privé « print » (aucune sortie possible).</summary>
        private string? Resolve(string? relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            var full = Path.GetFullPath(Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            var allowed = Path.GetFullPath(Path.Combine(_root, Folder)) + Path.DirectorySeparatorChar;
            return full.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) ? full : null;
        }
    }
}
