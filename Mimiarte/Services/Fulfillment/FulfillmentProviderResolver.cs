using Microsoft.Extensions.Options;
using Mimiarte.Domain.Fulfillment;

namespace Mimiarte.Api.Services.Fulfillment
{
    /// <summary>
    /// Choix du fournisseur. Les nouvelles commandes partent chez « Fulfillment:Provider » (relu à chaud) ;
    /// si ce fournisseur est inconnu ou pas prêt (clé absente), repli sur la fabrication manuelle :
    /// une commande payée n'est jamais perdue. Les commandes existantes restent chez leur fournisseur.
    /// </summary>
    public class FulfillmentProviderResolver : IFulfillmentProviderResolver
    {
        private readonly IReadOnlyList<IFulfillmentProvider> _providers;
        private readonly IOptionsSnapshot<FulfillmentOptions> _options;
        private readonly ILogger<FulfillmentProviderResolver> _logger;

        public FulfillmentProviderResolver(IEnumerable<IFulfillmentProvider> providers, IOptionsSnapshot<FulfillmentOptions> options,
            ILogger<FulfillmentProviderResolver> logger)
        {
            _providers = providers.ToList();
            _options = options;
            _logger = logger;
        }

        public IReadOnlyList<IFulfillmentProvider> All => _providers;

        public IFulfillmentProvider? Get(string name)
            => _providers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        public IFulfillmentProvider Current
        {
            get
            {
                var wanted = _options.Value.Provider;
                var provider = Get(wanted);
                if (provider is { IsConfigured: true }) return provider;

                _logger.LogWarning("Fournisseur « {Provider} » {Reason} : repli sur la fabrication manuelle.",
                    wanted, provider == null ? "inconnu" : "non configuré");
                return Get(ManualFulfillmentProvider.ProviderName)!;
            }
        }
    }
}
