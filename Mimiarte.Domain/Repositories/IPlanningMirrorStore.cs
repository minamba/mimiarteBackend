using Mimiarte.Domain.Social;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>
    /// Image du planning automatique (table NEUVE social_planning_mirror, une seule ligne « instagram »).
    /// Implémentation EF : Mimiarte.Dal.Repositories.PlanningMirrorRepository. Jamais lue par la publication.
    /// </summary>
    public interface IPlanningMirrorStore
    {
        Task<PlanningMirrorRecord?> GetAsync(CancellationToken ct);

        /// <summary>Remplace l'image si son empreinte diffère ; false = même empreinte, rien écrit.</summary>
        Task<bool> SaveIfChangedAsync(PlanningMirrorRecord record, CancellationToken ct);
    }
}
