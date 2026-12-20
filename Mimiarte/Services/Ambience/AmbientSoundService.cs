using System.Security.Cryptography;
using Mimiarte.Domain.Ambience;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Api.Services;

namespace Mimiarte.Api.Services.Ambience
{
    /// <summary>Résultat d'une opération : statut HTTP, valeur ou message d'erreur (en français, affiché tel quel dans l'admin).</summary>
    public sealed record AmbienceResult<T>(int Status, T? Value, string? Message)
    {
        public bool Ok => Status is >= 200 and < 300;
        public static AmbienceResult<T> Success(T value, int status = 200) => new(status, value, null);
        public static AmbienceResult<T> Fail(int status, string message) => new(status, default, message);
    }

    public sealed record AmbientSoundView(int Id, string Name, string Url, string ContentType, long Bytes, DateTime CreatedAt, IReadOnlyList<int> CollectionIds);
    public sealed record AmbienceCollectionView(int CollectionId, string? Slug, string? Name, int? SoundId);
    public sealed record AmbienceAdminView(IReadOnlyList<AmbientSoundView> Sounds, IReadOnlyList<AmbienceCollectionView> Collections);
    public sealed record PublicAmbientSoundView(string Name, string Url, string ContentType);

    /// <summary>
    /// Sons d'ambiance des expositions (Admin › Son d'ambiance, demande de l'utilisateur 20/12/2026) : import (fichier audio
    /// reconnu à ses octets, 25 Mo au plus, stocké sous son sha256 dans /media/ambiances), renommage, suppression et
    /// attribution à une collection. Sans son attribué, l'exposition garde son ambiance par défaut.
    /// </summary>
    public class AmbientSoundService
    {
        public const string Folder = "ambiances";

        private readonly IAmbientSoundRepository _repo;
        private readonly ICollectionService _collections;
        private readonly IFileStorageService? _files;
        private readonly ILogger<AmbientSoundService> _logger;

        public AmbientSoundService(IAmbientSoundRepository repo, ICollectionService collections, ILogger<AmbientSoundService> logger,
            IFileStorageService? files = null)
        {
            _repo = repo;
            _collections = collections;
            _logger = logger;
            _files = files;
        }

        public async Task<AmbienceAdminView> GetAdminAsync(CancellationToken ct = default)
        {
            var sounds = await _repo.GetAllAsync(ct);
            var assignments = await _repo.GetAssignmentsAsync(ct);
            var collections = (await _collections.GetCollectionsAsync()).OrderBy(c => c.SortOrder ?? int.MaxValue).ThenBy(c => c.Name).ToList();
            return new AmbienceAdminView(
                sounds.Select(s => ToView(s, assignments.Where(a => a.Value == s.Id).Select(a => a.Key).OrderBy(x => x).ToList())).ToList(),
                collections.Select(c => new AmbienceCollectionView(c.Id, c.Slug, c.Name, assignments.TryGetValue(c.Id, out var id) ? id : null)).ToList());
        }

        public async Task<AmbienceResult<AmbientSoundView>> UploadAsync(byte[]? bytes, string? name, string? user, CancellationToken ct = default)
        {
            if (bytes == null || bytes.Length == 0) return AmbienceResult<AmbientSoundView>.Fail(400, "Aucun fichier reçu.");
            if (bytes.LongLength > AudioFormats.MaxBytes) return AmbienceResult<AmbientSoundView>.Fail(400, "Fichier trop lourd : 25 Mo au plus.");
            if (AudioFormats.Detect(bytes) is not { } format)
                return AmbienceResult<AmbientSoundView>.Fail(400, "Ce fichier n'est pas un son accepté (MP3, OGG, WAV, M4A, FLAC ou WebM).");
            if (_files == null) return AmbienceResult<AmbientSoundView>.Fail(500, "Stockage des fichiers indisponible.");

            var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            // Même fichier déjà importé : on renvoie le son existant (pas de doublon).
            if (await _repo.GetBySha256Async(sha, ct) is { } existing)
                return AmbienceResult<AmbientSoundView>.Success(ToView(existing, await CollectionsOf(existing.Id, ct)));

            var url = await _files.SavePublicFileAsync(bytes, Folder, $"{sha}.{format.Extension}", ct);
            var added = await _repo.AddAsync(new AmbientSoundRecord
            {
                Name = AudioFormats.CleanName(name) ?? "Ambiance", FilePath = url, ContentType = format.ContentType,
                Bytes = bytes.LongLength, Sha256 = sha,
            }, ct);
            _logger.LogInformation("Son d'ambiance {Id} « {Name} » importé par {User} ({Bytes} octets, {Type}).", added.Id, added.Name, user ?? "?", added.Bytes, added.ContentType);
            return AmbienceResult<AmbientSoundView>.Success(ToView(added, Array.Empty<int>()), 201);
        }

        public async Task<AmbienceResult<AmbientSoundView>> RenameAsync(int id, string? name, CancellationToken ct = default)
        {
            if (AudioFormats.CleanName(name) is not { } clean) return AmbienceResult<AmbientSoundView>.Fail(400, "Le nom est obligatoire.");
            var renamed = await _repo.RenameAsync(id, clean, ct);
            return renamed == null
                ? AmbienceResult<AmbientSoundView>.Fail(404, "Son introuvable.")
                : AmbienceResult<AmbientSoundView>.Success(ToView(renamed, await CollectionsOf(id, ct)));
        }

        /// <summary>Supprime le son et son fichier ; ses collections reprennent l'ambiance par défaut.</summary>
        public async Task<AmbienceResult<bool>> DeleteAsync(int id, string? user, CancellationToken ct = default)
        {
            var current = await _repo.GetByIdAsync(id, ct);
            if (current == null || !await _repo.DeleteAsync(id, ct)) return AmbienceResult<bool>.Fail(404, "Son introuvable.");
            _files?.DeleteImage(current.FilePath);
            _logger.LogInformation("Son d'ambiance {Id} « {Name} » supprimé par {User}.", id, current.Name, user ?? "?");
            return AmbienceResult<bool>.Success(true);
        }

        /// <summary>soundId = null : la collection reprend l'ambiance par défaut des expositions.</summary>
        public async Task<AmbienceResult<AmbienceCollectionView>> AssignAsync(int collectionId, int? soundId, string? user, CancellationToken ct = default)
        {
            var collection = await _collections.GetCollectionByIdAsync(collectionId);
            if (collection == null) return AmbienceResult<AmbienceCollectionView>.Fail(404, "Collection introuvable.");
            if (soundId is { } sid && await _repo.GetByIdAsync(sid, ct) == null) return AmbienceResult<AmbienceCollectionView>.Fail(404, "Son introuvable.");
            await _repo.SetAssignmentAsync(collectionId, soundId, ct);
            _logger.LogInformation("Son d'ambiance de la collection {CollectionId} : {Sound} (par {User}).", collectionId, soundId?.ToString() ?? "par défaut", user ?? "?");
            return AmbienceResult<AmbienceCollectionView>.Success(new AmbienceCollectionView(collection.Id, collection.Slug, collection.Name, soundId));
        }

        /// <summary>Son d'une collection publiée (null : ambiance par défaut).</summary>
        public async Task<PublicAmbientSoundView?> ForCollectionAsync(string? slug, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(slug)) return null;
            var collection = (await _collections.GetCollectionsAsync())
                .FirstOrDefault(c => string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase) && c.IsPublished);
            if (collection == null) return null;
            var sound = await _repo.GetForCollectionAsync(collection.Id, ct);
            return sound == null ? null : new PublicAmbientSoundView(sound.Name, sound.FilePath, sound.ContentType);
        }

        private async Task<IReadOnlyList<int>> CollectionsOf(int soundId, CancellationToken ct)
            => (await _repo.GetAssignmentsAsync(ct)).Where(a => a.Value == soundId).Select(a => a.Key).OrderBy(x => x).ToList();

        private static AmbientSoundView ToView(AmbientSoundRecord s, IReadOnlyList<int> collectionIds)
            => new(s.Id, s.Name, s.FilePath, s.ContentType, s.Bytes, s.CreatedAt, collectionIds);
    }
}
