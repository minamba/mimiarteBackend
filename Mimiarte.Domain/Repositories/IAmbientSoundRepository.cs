using Mimiarte.Domain.Ambience;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>Sons d'ambiance et leur attribution aux collections (au plus un son par collection).</summary>
    public interface IAmbientSoundRepository
    {
        Task<IReadOnlyList<AmbientSoundRecord>> GetAllAsync(CancellationToken ct = default);
        Task<AmbientSoundRecord?> GetByIdAsync(int id, CancellationToken ct = default);
        Task<AmbientSoundRecord?> GetBySha256Async(string sha256, CancellationToken ct = default);
        Task<AmbientSoundRecord> AddAsync(AmbientSoundRecord record, CancellationToken ct = default);
        Task<AmbientSoundRecord?> RenameAsync(int id, string name, CancellationToken ct = default);
        /// <summary>Supprime le son ; les collections qui l'avaient reprennent l'ambiance par défaut (cascade).</summary>
        Task<bool> DeleteAsync(int id, CancellationToken ct = default);

        /// <summary>Collection → son attribué.</summary>
        Task<IReadOnlyDictionary<int, int>> GetAssignmentsAsync(CancellationToken ct = default);
        /// <summary>soundId = null : la collection reprend l'ambiance par défaut.</summary>
        Task SetAssignmentAsync(int collectionId, int? soundId, CancellationToken ct = default);
        Task<AmbientSoundRecord?> GetForCollectionAsync(int collectionId, CancellationToken ct = default);
    }
}
