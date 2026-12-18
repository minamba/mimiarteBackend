namespace Mimiarte.Api.Services
{
    public interface IFileStorageService
    {
        /// <summary>
        /// Vérifie et enregistre une image dans le dossier public (hors de l'Api).
        /// Retourne l'URL publique (ex. /media/home/abc.webp) ou lève ImageValidationException.
        /// </summary>
        Task<string> SaveImageAsync(IFormFile file, string folder);

        /// <summary>Supprime un fichier précédemment enregistré (ignore les chemins inconnus).</summary>
        void DeleteImage(string? publicUrl);

        /// <summary>Lit une image enregistrée (null si le chemin est inconnu ou le fichier absent).</summary>
        Task<byte[]?> ReadImageAsync(string? publicUrl, CancellationToken ct = default);

        /// <summary>
        /// Enregistre un fichier public DÉJÀ VALIDÉ sous un nom choisi par l'appelant (ex. scene-&lt;sha12&gt;.glb, le contenu
        /// fait le nom) dans un sous-dossier (« expositions/CODE »). Fichier déjà présent au même sha256 : rien n'est réécrit
        /// (idempotent) ; présent mais différent (abîmé, même taille possible) : remplacé. Retourne l'URL publique.
        /// </summary>
        Task<string> SavePublicFileAsync(byte[] content, string folder, string fileName, CancellationToken ct = default);
    }

    public class ImageValidationException : Exception
    {
        public ImageValidationException(string message) : base(message) { }
    }

    public class FileStorageService : IFileStorageService
    {
        public const long MaxImageBytes = 10 * 1024 * 1024;   // 10 Mo

        private readonly string _publicPath;
        private readonly string _requestPath;
        private readonly ILogger<FileStorageService> _logger;

        public FileStorageService(IConfiguration config, ILogger<FileStorageService> logger)
        {
            _publicPath = config["Storage:PublicPath"]
                ?? throw new InvalidOperationException("Storage:PublicPath manquant.");
            _requestPath = (config["Storage:PublicRequestPath"] ?? "/media").TrimEnd('/');
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<string> SaveImageAsync(IFormFile file, string folder)
        {
            if (file == null || file.Length == 0)
                throw new ImageValidationException("Aucune image reçue.");
            if (file.Length > MaxImageBytes)
                throw new ImageValidationException("L'image dépasse 10 Mo.");

            // Le type est déterminé par le contenu réel du fichier, jamais par son nom ou son Content-Type.
            var header = new byte[12];
            await using (var probe = file.OpenReadStream())
            {
                var read = await probe.ReadAsync(header.AsMemory(0, header.Length));
                if (read < header.Length) throw new ImageValidationException("Fichier image invalide.");
            }
            var extension = DetectImageExtension(header)
                ?? throw new ImageValidationException("Format non pris en charge. Utilisez une image JPEG, PNG ou WebP.");

            var safeFolder = new string(folder.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
            var directory = Path.Combine(_publicPath, safeFolder);
            Directory.CreateDirectory(directory);

            var fileName = $"{Guid.NewGuid():N}{extension}";
            var fullPath = Path.Combine(directory, fileName);
            await using (var output = File.Create(fullPath))
            await using (var input = file.OpenReadStream())
            {
                await input.CopyToAsync(output);
            }

            _logger.LogInformation("Image enregistrée : {Folder}/{File} ({Size} octets).", safeFolder, fileName, file.Length);
            return $"{_requestPath}/{safeFolder}/{fileName}";
        }

        public async Task<string> SavePublicFileAsync(byte[] content, string folder, string fileName, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(content);
            var parts = (folder ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => new string(p.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray()))
                .Where(p => p.Length > 0).ToArray();
            var safeName = new string((fileName ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
            if (parts.Length == 0 || safeName.Length == 0 || safeName.StartsWith('.'))
                throw new ArgumentException("Dossier ou nom de fichier invalide.");

            var root = Path.GetFullPath(_publicPath);
            var directory = Path.GetFullPath(Path.Combine(new[] { root }.Concat(parts).ToArray()));
            if (!directory.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Dossier hors du stockage public.");
            Directory.CreateDirectory(directory);
            var fullPath = Path.Combine(directory, safeName);

            // Sha256 avant de garder (contrôle d'Omar, 18/12) : la taille seule laisserait en place un fichier abîmé de même
            // taille, dont le sha annoncé serait faux (le moteur se replierait sans bruit).
            var exists = File.Exists(fullPath);
            if (exists && await SameContentAsync(fullPath, content, ct))
            {
                _logger.LogInformation("Fichier public déjà présent : {Folder}/{File} (aucune réécriture).", string.Join('/', parts), safeName);
            }
            else
            {
                // Écriture dans un fichier temporaire puis renommage : jamais un fichier à moitié écrit servi au public.
                var temp = fullPath + ".partiel";
                await File.WriteAllBytesAsync(temp, content, ct);
                File.Move(temp, fullPath, overwrite: true);
                if (exists)
                    _logger.LogWarning("Fichier public abîmé remplacé : {Folder}/{File} ({Size} octets).", string.Join('/', parts), safeName, content.LongLength);
                else
                    _logger.LogInformation("Fichier public enregistré : {Folder}/{File} ({Size} octets).", string.Join('/', parts), safeName, content.LongLength);
            }
            return $"{_requestPath}/{string.Join('/', parts)}/{safeName}";
        }

        private static async Task<bool> SameContentAsync(string path, byte[] content, CancellationToken ct)
        {
            if (new FileInfo(path).Length != content.LongLength) return false;
            await using var stream = File.OpenRead(path);
            var onDisk = await System.Security.Cryptography.SHA256.HashDataAsync(stream, ct);
            return onDisk.AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(content));
        }

        public async Task<byte[]?> ReadImageAsync(string? publicUrl, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(publicUrl) || !publicUrl.StartsWith(_requestPath + "/")) return null;
            var relative = publicUrl[(_requestPath.Length + 1)..].Split('?')[0].Replace('/', Path.DirectorySeparatorChar);
            var fullPath = Path.GetFullPath(Path.Combine(_publicPath, relative));
            if (!fullPath.StartsWith(Path.GetFullPath(_publicPath), StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath)) return null;
            return await File.ReadAllBytesAsync(fullPath, ct);
        }

        public void DeleteImage(string? publicUrl)
        {
            if (string.IsNullOrWhiteSpace(publicUrl) || !publicUrl.StartsWith(_requestPath + "/")) return;

            var relative = publicUrl[(_requestPath.Length + 1)..].Replace('/', Path.DirectorySeparatorChar);
            var fullPath = Path.GetFullPath(Path.Combine(_publicPath, relative));

            // Sécurité : on ne supprime jamais en dehors du dossier public.
            if (!fullPath.StartsWith(Path.GetFullPath(_publicPath), StringComparison.OrdinalIgnoreCase)) return;

            try
            {
                if (File.Exists(fullPath)) File.Delete(fullPath);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Suppression impossible de l'ancienne image {Path}.", publicUrl);
            }
        }

        private static string? DetectImageExtension(byte[] h)
        {
            if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return ".jpg";
            if (h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return ".png";
            if (h[0] == 0x52 && h[1] == 0x49 && h[2] == 0x46 && h[3] == 0x46 &&            // RIFF
                h[8] == 0x57 && h[9] == 0x45 && h[10] == 0x42 && h[11] == 0x50) return ".webp"; // WEBP
            return null;
        }
    }
}
