using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Services
{
    public interface IPricingService
    {
        Task<IReadOnlyList<PrintCost>> GetCostsAsync(string provider);
        /// <summary>Importe la grille du fournisseur et l'inscrit au journal (succès ou échec : ne lève pas d'exception).</summary>
        Task<PriceImport> ImportAsync(IFulfillmentPriceSource source, string countryCode, string trigger, CancellationToken ct = default);

        Task<IReadOnlyList<PriceImport>> GetImportsAsync(string provider, int count = 10);
        Task<PrintCost?> UpdateCostAsync(int id, int costCents, int shippingCents, int matCents);
    }
}
