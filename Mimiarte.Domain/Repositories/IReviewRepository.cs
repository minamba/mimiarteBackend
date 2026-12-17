using Mimiarte.Domain.Reviews;

namespace Mimiarte.Domain.Repositories
{
    public interface IReviewRepository
    {
        /// <summary>Avis d'une commande (avec leurs photos), un par œuvre au plus.</summary>
        Task<IReadOnlyList<Review>> ListForOrderAsync(int orderId, CancellationToken ct = default);

        /// <summary>Avis complet : photos, signalements, historique.</summary>
        Task<Review?> GetByIdAsync(int id, CancellationToken ct = default);

        /// <summary>
        /// Enregistre un nouvel avis (photos et historique compris). Null si un avis existe déjà pour cette œuvre dans cette
        /// commande (index unique : deux envois simultanés ne créent jamais deux avis).
        /// </summary>
        Task<Review?> CreateAsync(Review review, CancellationToken ct = default);

        /// <summary>Enregistre les champs, synchronise les photos (ajoutées, retirées, masquées) et ajoute les nouvelles lignes d'historique (Id = 0).</summary>
        Task UpdateAsync(Review review, CancellationToken ct = default);

        /// <summary>Avis publiés (dans la durée de conservation), filtres, tri, pagination et résumé (moyenne, répartition).</summary>
        Task<PublicReviewPage> SearchPublishedAsync(PublicReviewSearch search, DateTime nowUtc, CancellationToken ct = default);

        /// <summary>Admin : recherche, filtres, pagination et chiffres d'ensemble.</summary>
        Task<AdminReviewPage> SearchAdminAsync(AdminReviewSearch search, DateTime nowUtc, CancellationToken ct = default);

        /// <summary>Compteurs du menu : avis en attente et avis avec un signalement ouvert.</summary>
        Task<(int Pending, int Reported)> CountToModerateAsync(CancellationToken ct = default);

        /// <summary>Ajoute un signalement (et sa ligne d'historique).</summary>
        Task AddReportAsync(ReviewReport report, ReviewEvent log, CancellationToken ct = default);

        /// <summary>Œuvres actuelles (adresse, titre, image) pour les liens des avis.</summary>
        Task<IReadOnlyDictionary<int, ReviewArtworkRef>> ArtworksAsync(IEnumerable<int> artworkIds, CancellationToken ct = default);
    }
}
