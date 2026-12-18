using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Pricing
{
    /// <summary>
    /// Tout ce qu'il faut pour calculer l'offre d'une œuvre, lu UNE fois (coûts du fournisseur, réglages, fournisseur) :
    /// une liste de 100 œuvres coûte les mêmes lectures en base qu'une seule (le calcul lui-même est pur, en mémoire).
    /// </summary>
    public sealed record OfferContext(IReadOnlyList<PrintCost> Costs, PricingSettings Settings, Func<PrintSpec, bool> ProviderSupports)
    {
        /// <summary>
        /// Offre d'une œuvre : LE calcul unique, utilisé par la fiche (GET …/offer), le panier (OrderPricer)
        /// et le « À partir de » des listes.
        /// </summary>
        public ArtworkOffer Build(Artwork artwork)
        {
            var ratio = artwork.ImageWidth is > 0 && artwork.ImageHeight is > 0 ? (double)artwork.ImageWidth.Value / artwork.ImageHeight.Value : 0;
            return PricingEngine.BuildOffer(artwork.Price, ratio, MimiarteCatalog.Supports, Costs, Settings, ProviderSupports, PrintPixels(artwork));
        }

        /// <summary>« À partir de » d'une œuvre : plus petit prix de son offre ; null si elle n'est pas publiée ou pas vendable.</summary>
        public decimal? FromPrice(Artwork artwork) => artwork.IsPublished ? Build(artwork).FromPrice : null;

        /// <summary>« À partir de » d'une collection : plus petit « À partir de » de ses œuvres publiées ; null si aucune n'est vendable.</summary>
        public decimal? MinFromPrice(IEnumerable<Artwork> artworks) => artworks.Select(a => FromPrice(a)).Min();

        /// <summary>Fichier qui sera imprimé : le fichier HD s'il existe, sinon l'image du site.</summary>
        public static (int, int)? PrintPixels(Artwork a)
            => a.PrintWidth is > 0 && a.PrintHeight is > 0 ? (a.PrintWidth.Value, a.PrintHeight.Value)
             : a.ImageWidth is > 0 && a.ImageHeight is > 0 ? (a.ImageWidth.Value, a.ImageHeight.Value)
             : null;
    }

    public interface IOfferCalculator
    {
        /// <summary>Lit les coûts du fournisseur configuré, les réglages en vigueur et ses capacités (3 lectures, une fois).</summary>
        Task<OfferContext> LoadAsync();
    }

    public class OfferCalculator : IOfferCalculator
    {
        private readonly IPricingService _pricing;
        private readonly IFulfillmentProviderResolver _providers;
        private readonly IOptionsSnapshot<FulfillmentOptions> _fulfillment;
        private readonly PricingSettingsProvider _settings;

        public OfferCalculator(IPricingService pricing, IFulfillmentProviderResolver providers,
            IOptionsSnapshot<FulfillmentOptions> fulfillment, PricingSettingsProvider settings)
        {
            _pricing = pricing;
            _providers = providers;
            _fulfillment = fulfillment;
            _settings = settings;
        }

        public async Task<OfferContext> LoadAsync()
        {
            var providerName = _fulfillment.Value.Provider;
            var costs = await _pricing.GetCostsAsync(providerName);
            var provider = _providers.Get(providerName);
            var (settings, _, _) = await _settings.GetAsync();
            return new OfferContext(costs, settings, spec => provider?.Supports(spec) ?? true);
        }
    }
}
