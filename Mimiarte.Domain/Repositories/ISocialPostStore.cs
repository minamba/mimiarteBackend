using Mimiarte.Domain.Social;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>Une ligne du journal du planning (transition, appel Meta, erreur exacte).</summary>
    public sealed record SocialPostEvent(int PostId, DateTime AtUtc, string By, string? From, string? To, string Detail);

    /// <summary>Relevé quotidien des abonnés d'un compte (l'API ne donne pas l'historique complet).</summary>
    public sealed record SocialFollowerSnapshot(string Network, DateOnly Day, long Followers, DateTime TakenAtUtc);

    /// <summary>
    /// Dernier relevé des stats d'une publication du réseau (stories : relevé toutes les heures pendant 24 h,
    /// dernière valeur et miniature gardées pour que la ligne reste remplie après expiration).
    /// </summary>
    public sealed record SocialMediaSnapshot(string Network, string MediaId, string? ProductType, string? MediaType,
        string? Caption, string? Permalink, DateTime? PublishedAtUtc, string MetricsJson, byte[]? Thumbnail,
        string? ThumbnailType, DateTime TakenAtUtc);

    /// <summary>Persistance du planning (tables social_*). Implémentation EF : Mimiarte.Dal.Repositories.SocialPostRepository.</summary>
    public interface ISocialPostStore
    {
        Task<SocialPost?> GetAsync(int id, CancellationToken ct);
        Task<IReadOnlyList<SocialPost>> ListAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct);
        Task<SocialPost> AddAsync(SocialPost post, CancellationToken ct);
        /// <summary>
        /// Écrit le post SEULEMENT s'il est encore dans l'état <paramref name="expectedStatus"/> lu avant la modification
        /// (UPDATE … WHERE id = … AND status = attendu). Faux = rien écrit, l'état a changé entre-temps (« ETAT_CHANGE »).
        /// </summary>
        Task<bool> UpdateAsync(SocialPost post, string expectedStatus, CancellationToken ct);
        /// <summary>Supprime SEULEMENT si le post est encore dans l'état attendu. Faux = rien supprimé.</summary>
        Task<bool> DeleteAsync(int id, string expectedStatus, CancellationToken ct);
        /// <summary>
        /// Passe le post de <paramref name="expected"/> à <paramref name="next"/> SEULEMENT s'il y est encore
        /// (UPDATE … WHERE status = expected) : un seul travailleur gagne, l'opération est idempotente.
        /// </summary>
        Task<bool> TryMoveAsync(int id, string expected, string next, DateTime nowUtc, CancellationToken ct);
        Task<IReadOnlyList<int>> ListDueAsync(DateTime nowUtc, CancellationToken ct);
        Task<IReadOnlyList<int>> ListStuckPublishingAsync(DateTime startedBeforeUtc, CancellationToken ct);
        Task AddEventAsync(SocialPostEvent e, CancellationToken ct);
        Task<IReadOnlyList<SocialPostEvent>> ListEventsAsync(int postId, CancellationToken ct);

        Task<IReadOnlyList<SocialLabel>> ListLabelsAsync(CancellationToken ct);
        Task<SocialLabel> SaveLabelAsync(SocialLabel label, CancellationToken ct);
        Task<bool> DeleteLabelAsync(int id, CancellationToken ct);

        /// <summary>Un relevé par réseau et par jour (le relevé du jour est remplacé).</summary>
        Task UpsertFollowerSnapshotAsync(SocialFollowerSnapshot s, CancellationToken ct);
        Task<IReadOnlyList<SocialFollowerSnapshot>> ListFollowerSnapshotsAsync(string network, CancellationToken ct);
        Task UpsertMediaSnapshotAsync(SocialMediaSnapshot s, CancellationToken ct);
        Task<IReadOnlyList<SocialMediaSnapshot>> ListMediaSnapshotsAsync(string network, CancellationToken ct);
        Task<SocialMediaSnapshot?> GetMediaSnapshotAsync(string network, string mediaId, CancellationToken ct);
    }
}
