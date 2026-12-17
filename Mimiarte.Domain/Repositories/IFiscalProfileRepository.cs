using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Repositories
{
    public interface IFiscalProfileRepository
    {
        /// <summary>Statut en vigueur (null tant qu'aucun n'a été enregistré dans l'admin).</summary>
        Task<FiscalProfile?> GetCurrentAsync();

        /// <summary>Enregistre un nouveau statut (l'historique est conservé).</summary>
        Task<FiscalProfile> AddAsync(FiscalProfile profile);

        Task<IReadOnlyList<FiscalProfile>> GetHistoryAsync(int count);

        /// <summary>Repères de marché en vigueur (null tant qu'aucun n'a été enregistré dans l'admin).</summary>
        Task<MarketProfile?> GetMarketAsync();

        Task<MarketProfile> AddMarketAsync(MarketProfile profile);
    }
}
