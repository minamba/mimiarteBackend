using System.Security.Cryptography;
using System.Text.Json;
using Mimiarte.Domain.Fulfillment;

namespace Mimiarte.Api.Services.PrintFiles
{
    /// <summary>Une tranche déposée, telle que notée dans le manifeste.</summary>
    public sealed record SignedFileEntry(string Tranche, string Sha256, int Width, int Height, long Bytes, DateTime Date, string? Source, string? Author);

    /// <summary>
    /// Ok : fichier intact ET tiré du HD actuel. Missing : absent. Altered : sha256 du fichier ≠ manifeste.
    /// Obsolete : intact, mais tiré d'un autre HD (source du manifeste ≠ sha256 du HD actuel, ou HD absent / illisible).
    /// </summary>
    public enum SignedFileState { Ok, Missing, Altered, Obsolete }

    public interface ISignedPrintFileStore
    {
        /// <summary>Tranches déposées pour une œuvre (manifeste), par tranche.</summary>
        IReadOnlyDictionary<string, SignedFileEntry> List(int artworkId);

        /// <summary>
        /// Relit le fichier d'une tranche et compare son sha256 à celui du manifeste, PUIS la source notée au manifeste au
        /// sha256 du HD actuel (<paramref name="currentHdSha256"/> ; null = HD absent ou illisible → Obsolete). Un
        /// remplacement du HD se juge par l'empreinte, jamais par le nom.
        /// </summary>
        (SignedFileState State, SignedFileEntry? Entry) Verify(int artworkId, string tranche, string? currentHdSha256);

        /// <summary>Range un fichier déjà contrôlé (temporaire dans le dossier de l'œuvre) et met le manifeste à jour.</summary>
        void Commit(int artworkId, string tempPath, SignedFileEntry entry);

        /// <summary>Fichier temporaire dans le dossier de l'œuvre (même volume : renommage atomique).</summary>
        string NewTempPath(int artworkId);

        /// <summary>Chemin absolu d'une tranche (null si absente).</summary>
        string? PathOf(int artworkId, string tranche);

        /// <summary>Supprime tous les fichiers signés d'une œuvre (HD remplacé ou supprimé).</summary>
        void DeleteAll(int artworkId);

        /// <summary>sha256 en hexadécimal minuscule.</summary>
        static string Sha256Of(string path)
        {
            using var f = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
        }
    }

    /// <summary>
    /// Fichiers d'impression signés, SANS migration (même principe que les vignettes : convention de nom) :
    /// Storage:PrivatePath/print/signe/&lt;artworkId&gt;/&lt;P|M|G&gt;.jpg et manifeste.json (sha256, pixels, octets, date,
    /// sha256 du HD source, auteur). Écriture atomique (temporaire puis renommage). Jamais servi par /media.
    /// Le HD non signé (PrintFilePath) n'est ni remplacé ni effacé.
    /// </summary>
    public class SignedPrintFileStore : ISignedPrintFileStore
    {
        public const string Folder = "print/signe";
        private const string ManifestName = "manifeste.json";
        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        private static readonly object Lock = new();

        private readonly string _root;
        private readonly ILogger<SignedPrintFileStore> _logger;

        public SignedPrintFileStore(IConfiguration config, ILogger<SignedPrintFileStore> logger)
            : this(config["Storage:PrivatePath"] ?? throw new InvalidOperationException("Storage:PrivatePath manquant."), logger) { }

        public SignedPrintFileStore(string privateRoot, ILogger<SignedPrintFileStore> logger)
        {
            _root = Path.GetFullPath(privateRoot);
            _logger = logger;
        }

        private string Dir(int artworkId) => Path.Combine(_root, "print", "signe", artworkId.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public IReadOnlyDictionary<string, SignedFileEntry> List(int artworkId)
        {
            var path = Path.Combine(Dir(artworkId), ManifestName);
            if (!File.Exists(path)) return new Dictionary<string, SignedFileEntry>();
            try
            {
                var entries = JsonSerializer.Deserialize<List<SignedFileEntry>>(File.ReadAllText(path), Json) ?? new();
                return entries.Where(e => SignatureTranche.IsValid(e.Tranche)).ToDictionary(e => e.Tranche);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Manifeste des fichiers signés illisible pour l'œuvre {Id}.", artworkId);
                return new Dictionary<string, SignedFileEntry>();
            }
        }

        public (SignedFileState State, SignedFileEntry? Entry) Verify(int artworkId, string tranche, string? currentHdSha256)
        {
            if (!SignatureTranche.IsValid(tranche)) return (SignedFileState.Missing, null);
            var file = PathOf(artworkId, tranche);
            if (file == null || !List(artworkId).TryGetValue(tranche, out var entry)) return (SignedFileState.Missing, null);
            var sha = ISignedPrintFileStore.Sha256Of(file);
            if (!string.Equals(sha, entry.Sha256, StringComparison.OrdinalIgnoreCase)) return (SignedFileState.Altered, entry);
            return IsFromHd(entry, currentHdSha256) ? (SignedFileState.Ok, entry) : (SignedFileState.Obsolete, entry);
        }

        /// <summary>Vrai si l'entrée a été tirée du HD dont le sha256 est donné (null ou vide = jamais).</summary>
        public static bool IsFromHd(SignedFileEntry entry, string? currentHdSha256) =>
            !string.IsNullOrWhiteSpace(currentHdSha256) && !string.IsNullOrWhiteSpace(entry.Source)
            && string.Equals(entry.Source, currentHdSha256, StringComparison.OrdinalIgnoreCase);

        public string NewTempPath(int artworkId)
        {
            var dir = Dir(artworkId);
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"{Guid.NewGuid():N}.tmp");
        }

        public void Commit(int artworkId, string tempPath, SignedFileEntry entry)
        {
            if (!SignatureTranche.IsValid(entry.Tranche)) throw new ArgumentException("Tranche inconnue.", nameof(entry));
            var dir = Dir(artworkId);
            lock (Lock)
            {
                File.Move(tempPath, Path.Combine(dir, $"{entry.Tranche}.jpg"), overwrite: true);
                var entries = List(artworkId).Values.Where(e => e.Tranche != entry.Tranche).Append(entry).OrderBy(e => e.Tranche).ToList();
                var tmp = Path.Combine(dir, $"{ManifestName}.{Guid.NewGuid():N}.tmp");
                File.WriteAllText(tmp, JsonSerializer.Serialize(entries, Json));
                File.Move(tmp, Path.Combine(dir, ManifestName), overwrite: true);
            }
        }

        public string? PathOf(int artworkId, string tranche)
        {
            if (!SignatureTranche.IsValid(tranche)) return null;
            var path = Path.Combine(Dir(artworkId), $"{tranche}.jpg");
            return File.Exists(path) ? path : null;
        }

        public void DeleteAll(int artworkId)
        {
            var dir = Dir(artworkId);
            if (!Directory.Exists(dir)) return;
            try
            {
                Directory.Delete(dir, recursive: true);
                _logger.LogInformation("Fichiers signés de l'œuvre {Id} supprimés (HD remplacé ou retiré).", artworkId);
            }
            catch (IOException ex) { _logger.LogWarning(ex, "Fichiers signés de l'œuvre {Id} non supprimés.", artworkId); }
        }
    }
}
