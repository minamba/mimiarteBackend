using Mimiarte.Domain.Site;

namespace Mimiarte.Domain.Repositories
{
    public interface ISiteModeRepository
    {
        /// <summary>Mode actuel (null tant qu'aucun mode n'a été choisi : le site est alors ouvert).</summary>
        Task<SiteModeSetting?> GetCurrentAsync();
        Task<SiteModeSetting> AddAsync(SiteModeSetting setting);
        Task<IReadOnlyList<SiteModeSetting>> GetHistoryAsync(int count);
    }
}
