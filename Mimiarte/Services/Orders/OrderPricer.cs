using System.Globalization;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>Une ligne demandée par le client : l'œuvre (id ou slug), ses options et la quantité. Aucun prix.</summary>
    public record CheckoutLine(int? ArtworkId, string? Slug, string Support, string Size, string Frame, string? Mat, int Quantity);

    /// <summary>Ligne recalculée par le serveur : la ligne de commande prête à enregistrer, ou la raison du refus.</summary>
    public record PricedLine(int Index, OrderItem? Item, string? Error);

    /// <summary>Prix réels des lignes d'un panier (jamais ceux envoyés par le navigateur).</summary>
    public interface IOrderPricer
    {
        Task<IReadOnlyList<PricedLine>> PriceAsync(IReadOnlyList<CheckoutLine> lines);

        /// <summary>Franchise de TVA en vigueur (profil fiscal de l'admin, sinon configuration).</summary>
        Task<bool> VatFranchiseAsync();
    }

    /// <summary>
    /// Recalcule chaque ligne avec l'offre réelle de l'œuvre : même calcul que la fiche œuvre
    /// (PricingViewModelBuilder.GetOfferAsync → PricingEngine.BuildOffer), donc même prix que celui affiché.
    /// Une combinaison absente de l'offre (format retiré, œuvre dépubliée, fournisseur incapable…) est refusée.
    /// </summary>
    public class OrderPricer : IOrderPricer
    {
        private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

        private readonly IArtworkService _artworks;
        private readonly IPricingService _pricing;
        private readonly IFulfillmentProviderResolver _providers;
        private readonly IOptionsSnapshot<FulfillmentOptions> _fulfillment;
        private readonly PricingSettingsProvider _settings;

        public OrderPricer(IArtworkService artworks, IPricingService pricing, IFulfillmentProviderResolver providers,
            IOptionsSnapshot<FulfillmentOptions> fulfillment, PricingSettingsProvider settings)
        {
            _artworks = artworks;
            _pricing = pricing;
            _providers = providers;
            _fulfillment = fulfillment;
            _settings = settings;
        }

        public async Task<bool> VatFranchiseAsync() => (await _settings.GetAsync()).Settings.VatFranchise;

        public async Task<IReadOnlyList<PricedLine>> PriceAsync(IReadOnlyList<CheckoutLine> lines)
        {
            var providerName = _fulfillment.Value.Provider;
            var costs = await _pricing.GetCostsAsync(providerName);
            var provider = _providers.Get(providerName);
            var (settings, _, _) = await _settings.GetAsync();
            var offers = new Dictionary<int, (Domain.Models.Artwork Artwork, ArtworkOffer Offer)>();
            var result = new List<PricedLine>();

            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var artwork = line.ArtworkId is int id ? await _artworks.GetArtworkByIdAsync(id)
                    : !string.IsNullOrWhiteSpace(line.Slug) ? await _artworks.GetArtworkBySlugAsync(line.Slug) : null;
                if (artwork == null || !artwork.IsPublished)
                {
                    result.Add(new PricedLine(index, null, "Cette œuvre n’est plus disponible."));
                    continue;
                }

                if (!offers.TryGetValue(artwork.Id, out var cached))
                {
                    var ratio = artwork.ImageWidth is > 0 && artwork.ImageHeight is > 0 ? (double)artwork.ImageWidth.Value / artwork.ImageHeight.Value : 0;
                    var offer = PricingEngine.BuildOffer(artwork.Price, ratio, MimiarteCatalog.Supports, costs, settings,
                        spec => provider?.Supports(spec) ?? true, PrintPixels(artwork));
                    cached = (artwork, offer);
                    offers[artwork.Id] = cached;
                }

                result.Add(Price(index, line, cached.Artwork, cached.Offer));
            }
            return result;
        }

        /// <summary>Prix d'une ligne d'après une offre déjà calculée (fonction pure, testée).</summary>
        public static PricedLine Price(int index, CheckoutLine line, Domain.Models.Artwork artwork, ArtworkOffer offer)
        {
            var mat = string.IsNullOrWhiteSpace(line.Mat) ? null : line.Mat;
            var price = offer.Prices.FirstOrDefault(p => p.Support == line.Support && p.Size == line.Size && p.Frame == line.Frame && p.Mat == mat);
            var support = offer.Supports.FirstOrDefault(s => s.Code == line.Support);
            var size = support?.Sizes.FirstOrDefault(z => z.Code == line.Size);
            var frame = support?.Frames.FirstOrDefault(f => f.Code == line.Frame);
            if (price == null || support == null || size == null || frame == null)
                return new PricedLine(index, null, "Cette finition n’est plus proposée pour cette œuvre : choisissez-en une autre sur sa fiche.");
            if (line.Quantity < 1)
                return new PricedLine(index, null, "Quantité invalide.");

            var catalog = MimiarteCatalog.Supports.FirstOrDefault(c => c.Code == support.Code);
            var matLabel = mat == null ? null : support.Mats.FirstOrDefault(m => m.Code == mat)?.Label;
            var frameLabel = catalog?.AlwaysFramed == true ? $"Cadre {Lower(frame.Label)}" : frame.Label;
            var finish = string.Join(" · ", new[] { support.Label, frameLabel, matLabel }.Where(x => !string.IsNullOrWhiteSpace(x)));

            return new PricedLine(index, new OrderItem
            {
                ArtworkId = artwork.Id,
                ArtworkSlug = artwork.Slug ?? string.Empty,
                ArtworkTitle = artwork.Title ?? string.Empty,
                ArtworkImage = artwork.ImagePath,
                CollectionName = artwork.CollectionName,
                Support = support.Code,
                Size = size.Code,
                Frame = frame.Code,
                Mat = mat,
                SizeLabel = SizeLabel(size),
                FinishLabel = finish,
                Quantity = line.Quantity,
                UnitPriceCents = (long)Math.Round(price.Price * 100m, MidpointRounding.AwayFromZero),
                EstimatedCostCents = price.CostCents,
            }, null);
        }

        /// <summary>« 60 × 90 cm » : largeur × hauteur dans le sens de l'œuvre.</summary>
        public static string SizeLabel(OfferSize size)
            => $"{(size.WidthMm / 10m).ToString("0.#", Fr)} × {(size.HeightMm / 10m).ToString("0.#", Fr)} cm";

        private static string Lower(string s) => s.Length == 0 ? s : char.ToLower(s[0], Fr) + s[1..];

        private static (int, int)? PrintPixels(Domain.Models.Artwork a)
            => a.PrintWidth is > 0 && a.PrintHeight is > 0 ? (a.PrintWidth.Value, a.PrintHeight.Value)
             : a.ImageWidth is > 0 && a.ImageHeight is > 0 ? (a.ImageWidth.Value, a.ImageHeight.Value)
             : null;
    }
}
