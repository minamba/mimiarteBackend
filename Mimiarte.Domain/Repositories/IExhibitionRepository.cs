using Mimiarte.Domain.Exhibitions;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>
    /// Expositions virtuelles et réglages d'exposition par collection.
    /// Les conflits d'unicité (code, slug, une seule par défaut, une seule dédiée publiée par collection)
    /// remontent en <see cref="ExhibitionConflictException"/>.
    /// </summary>
    public interface IExhibitionRepository
    {
        Task<IReadOnlyList<ExhibitionRecord>> GetAllAsync(CancellationToken ct = default);
        Task<ExhibitionRecord?> GetByIdAsync(int id, CancellationToken ct = default);
        Task<ExhibitionRecord?> GetByCodeAsync(string code, CancellationToken ct = default);
        Task<ExhibitionRecord> AddAsync(ExhibitionRecord record, CancellationToken ct = default);
        /// <summary>Enregistre tous les champs modifiables (titre, collection, état, scène, config, réglages, dates).</summary>
        Task<ExhibitionRecord?> UpdateAsync(ExhibitionRecord record, CancellationToken ct = default);
        /// <summary>Supprime l'exposition ; les collections qui l'avaient choisie repassent en « Automatique » (clé étrangère SET NULL).</summary>
        Task<bool> DeleteAsync(int id, CancellationToken ct = default);

        Task<CollectionExhibitionSettingsRecord?> GetCollectionSettingsAsync(int collectionId, CancellationToken ct = default);
        Task<IReadOnlyList<CollectionExhibitionSettingsRecord>> GetAllCollectionSettingsAsync(CancellationToken ct = default);
        Task<CollectionExhibitionSettingsRecord> SaveCollectionSettingsAsync(int collectionId, string settingsJson, CancellationToken ct = default);
        /// <summary>Exposition choisie pour la collection (null : règle automatique) ; les réglages de la collection sont gardés.</summary>
        Task<CollectionExhibitionSettingsRecord> SaveCollectionExhibitionAsync(int collectionId, int? exhibitionId, CancellationToken ct = default);
    }
}
