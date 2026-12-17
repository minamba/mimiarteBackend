using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Domain.Services.impl
{
    public class PricingService : IPricingService
    {
        private readonly IPrintCostRepository _costs;

        public PricingService(IPrintCostRepository costs)
        {
            _costs = costs ?? throw new ArgumentNullException(nameof(costs));
        }

        public Task<IReadOnlyList<PrintCost>> GetCostsAsync(string provider) => _costs.GetAsync(provider);

        public async Task<PriceImport> ImportAsync(IFulfillmentPriceSource source, string countryCode, string trigger, CancellationToken ct = default)
        {
            var log = new PriceImport { Provider = source.Provider, Trigger = trigger, StartedAt = DateTime.UtcNow };
            try
            {
                var fetched = await source.FetchCostsAsync(countryCode, ct);
                if (fetched.Count == 0) throw new FulfillmentException($"Aucun tarif reçu de {source.Provider}.");
                (log.Added, log.Updated) = await _costs.UpsertImportedAsync(source.Provider, fetched);
                log.Success = true;
                log.Message = $"{fetched.Count} tarifs lus.";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;   // arrêt de l'application : rien à journaliser
            }
            catch (Exception ex)
            {
                log.Success = false;
                log.Message = ex.Message.Length > 480 ? ex.Message[..480] : ex.Message;
            }
            log.FinishedAt = DateTime.UtcNow;
            return await _costs.AddImportAsync(log);
        }

        public Task<IReadOnlyList<PriceImport>> GetImportsAsync(string provider, int count = 10) => _costs.GetImportsAsync(provider, count);

        public Task<PrintCost?> UpdateCostAsync(int id, int costCents, int shippingCents, int matCents)
            => _costs.UpdateAsync(id, costCents, shippingCents, matCents);
    }
}
