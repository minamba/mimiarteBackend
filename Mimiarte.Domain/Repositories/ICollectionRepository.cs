using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Repositories
{
    public interface ICollectionRepository
    {
        Task<IEnumerable<Collection>> GetCollectionsAsync();
        Task<Collection?> GetCollectionByIdAsync(int id);
        Task<Collection> AddCollectionAsync(Collection model);
        Task<Collection?> UpdateCollectionAsync(Collection model);
        Task<bool> DeleteCollectionAsync(int id);
        /// <summary>Définit (ou retire si path = null) l'image de couverture.</summary>
        Task<Collection?> SetCollectionCoverAsync(int id, string? path, string? alt, string? framing);
        /// <summary>Ordre d'affichage : ids dans l'ordre voulu (les autres collections suivent).</summary>
        Task ReorderAsync(IReadOnlyList<int> ids);
        /// <summary>Collection en vitrine de l'accueil (une seule) ; on = false : aucune.</summary>
        Task<bool> SetShowcaseAsync(int id, bool on);
        /// <summary>Publie (on = true) ou dépublie la collection.</summary>
        Task<bool> SetPublishedAsync(int id, bool on);
    }
}
