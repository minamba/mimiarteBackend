using Microsoft.Extensions.Options;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Pricing
{
    /// <summary>
    /// Réglages de prix en vigueur : configuration (valeurs par défaut) + choix enregistrés dans l'admin
    /// (statut fiscal, repères de prix de marché). Utilisé partout où un prix ou une marge est calculé.
    /// </summary>
    public class PricingSettingsProvider
    {
        private readonly IOptionsSnapshot<PricingOptions> _options;
        private readonly IFiscalProfileRepository _profiles;
        private (PricingOptions, FiscalProfile?, MarketProfile?)? _cache;

        public PricingSettingsProvider(IOptionsSnapshot<PricingOptions> options, IFiscalProfileRepository profiles)
        {
            _options = options;
            _profiles = profiles;
        }

        public async Task<(PricingOptions Settings, FiscalProfile? Fiscal, MarketProfile? Market)> GetAsync()
        {
            if (_cache is { } c) return c;
            var o = _options.Value;   // instance propre à la requête
            var fiscal = await _profiles.GetCurrentAsync();
            if (fiscal != null)
            {
                o.VatFranchise = fiscal.VatFranchise;
                o.SocialContributionRate = fiscal.SocialContributionRate;
            }
            var market = await _profiles.GetMarketAsync();
            if (market != null)
            {
                o.MarketAnchors = new Dictionary<string, decimal> { ["papier"] = market.PaperAnchor, ["toile"] = market.CanvasAnchor };
            }
            _cache = (o, fiscal, market);
            return _cache.Value;
        }
    }
}
