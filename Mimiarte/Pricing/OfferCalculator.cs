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
    /// <param name="Ladder">Grille de prix par format (R064 / R065). Absente (tests) ou illisible : l'affichage garde le
    /// calcul du moteur, une commande est refusée (<see cref="BuildForOrder"/>).</param>
    public sealed record OfferContext(IReadOnlyList<PrintCost> Costs, PricingSettings Settings, Func<PrintSpec, bool> ProviderSupports,
        PriceLadderSnapshot? Ladder = null)
    {
        /// <summary>
        /// Offre d'une œuvre : LE calcul unique, utilisé par la fiche (GET …/offer), le panier (OrderPricer)
        /// et le « À partir de » des listes.
        /// </summary>
        public ArtworkOffer Build(Artwork artwork) => Build(artwork, forOrder: false);

        /// <summary>
        /// Même offre pour un DEVIS, une COMMANDE ou un montant STRIPE : aucun repli. Grille illisible =
        /// <see cref="PriceLadderUnavailableException"/> (HTTP 503), jamais un prix recalculé.
        /// </summary>
        public ArtworkOffer BuildForOrder(Artwork artwork) => Build(artwork, forOrder: true);

        private ArtworkOffer Build(Artwork artwork, bool forOrder)
        {
            var known = artwork.ImageWidth is > 0 && artwork.ImageHeight is > 0;
            var ratio = known ? (double)artwork.ImageWidth!.Value / artwork.ImageHeight!.Value : 0;
            var offer = PricingEngine.BuildOffer(artwork.Price, ratio, MimiarteCatalog.Supports, Costs, Settings, ProviderSupports,
                PrintPixels(artwork), Ladder?.Entries);
            var ladderRatio = known ? PriceLadderRatios.Of(artwork.ImageWidth!.Value, artwork.ImageHeight!.Value) : null;
            return ApplyLadder(offer, Ladder ?? PriceLadderSnapshot.Unreadable, ladderRatio, forOrder, Settings);
        }

        /// <summary>
        /// Remplace par le prix de la grille chaque combinaison qu'elle couvre (fonction pure) ; les autres gardent le calcul
        /// du moteur. La version de base suit la même règle, et le « À partir de » est le minimum des prix obtenus.
        /// Passe-partout : supplément tiré des coûts (<see cref="PriceLadderPricing.MatSurcharge"/>, réglages <paramref name="settings"/>).
        /// </summary>
        public static ArtworkOffer ApplyLadder(ArtworkOffer offer, PriceLadderSnapshot ladder, string? ratio, bool forOrder, PricingSettings settings)
        {
            if (forOrder) PriceLadderPricing.RequireForOrder(ladder);
            if (offer.Prices.Count == 0) return offer;
            var prices = offer.Prices.Select(p =>
            {
                var bare = p.Mat == null ? null
                    : offer.Prices.FirstOrDefault(b => b.Support == p.Support && b.Size == p.Size && b.Frame == p.Frame && b.Mat == null);
                var mat = bare == null ? 0m   // supplément passe-partout tiré des COÛTS, jamais d'un écart de prix après plancher
                    : PriceLadderPricing.MatSurcharge(p.CostCents, bare.CostCents, settings.Coefficient, settings.VatRate);
                return p with
                {
                    Price = forOrder
                        ? PriceLadderPricing.OrderPriceFor(ladder, ratio, p.Support, p.Frame, p.Size, mat, () => p.Price)
                        : PriceLadderPricing.DisplayPriceFor(ladder, ratio, p.Support, p.Frame, p.Size, mat, () => p.Price),
                };
            }).ToList();
            var r = offer.Reference;
            return offer with
            {
                Prices = prices,
                Reference = r == null ? null : prices.First(p => p.Support == r.Support && p.Size == r.Size && p.Frame == r.Frame && p.Mat == r.Mat),
            };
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
        /// <summary>Lit les coûts du fournisseur configuré, les réglages en vigueur et ses capacités et la grille de prix (une fois).</summary>
        Task<OfferContext> LoadAsync();
    }

    public class OfferCalculator : IOfferCalculator
    {
        private readonly IPricingService _pricing;
        private readonly IFulfillmentProviderResolver _providers;
        private readonly IOptionsSnapshot<FulfillmentOptions> _fulfillment;
        private readonly PricingSettingsProvider _settings;
        private readonly IPriceLadderRepository _ladder;
        private readonly ILogger<OfferCalculator> _logger;

        public OfferCalculator(IPricingService pricing, IFulfillmentProviderResolver providers,
            IOptionsSnapshot<FulfillmentOptions> fulfillment, PricingSettingsProvider settings,
            IPriceLadderRepository ladder, ILogger<OfferCalculator> logger)
        {
            _ladder = ladder;
            _logger = logger;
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
            return new OfferContext(costs, settings, spec => provider?.Supports(spec) ?? true, await LadderAsync());
        }

        /// <summary>Grille en base ; lecture en échec ou table vide = « illisible » (journalisé) : l'affichage continue, les commandes sont refusées.</summary>
        private async Task<PriceLadderSnapshot> LadderAsync()
        {
            try
            {
                var ladder = PriceLadderSnapshot.Of(await _ladder.AllAsync());
                if (!ladder.Readable) _logger.LogError("Grille de prix vide : prix affichés par le calcul de repli, devis et commandes refusés.");
                return ladder;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Grille de prix illisible : prix affichés par le calcul de repli, devis et commandes refusés.");
                return PriceLadderSnapshot.Unreadable;
            }
        }
    }
}
