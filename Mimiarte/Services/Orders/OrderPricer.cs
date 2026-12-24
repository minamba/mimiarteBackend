using System.Globalization;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>Une ligne demandée par le client : l'œuvre (id ou slug), ses options et la quantité. Aucun prix.</summary>
    public record CheckoutLine(int? ArtworkId, string? Slug, string Support, string Size, string Frame, string? Mat, int Quantity);

    /// <summary>
    /// Ligne recalculée par le serveur ; Promo = remise appliquée au prix unitaire (null sans offre en vigueur) ;
    /// CollectionId = collection de l'œuvre (portée des codes promo).
    /// </summary>
    public record PricedLine(int Index, OrderItem? Item, string? Error, Domain.Promotions.AppliedDiscount? Promo = null, int CollectionId = 0);

    /// <summary>Prix réels des lignes d'un panier (jamais ceux envoyés par le navigateur).</summary>
    public interface IOrderPricer
    {
        Task<IReadOnlyList<PricedLine>> PriceAsync(IReadOnlyList<CheckoutLine> lines);

        /// <summary>Franchise de TVA en vigueur (profil fiscal de l'admin, sinon configuration).</summary>
        Task<bool> VatFranchiseAsync();
    }

    /// <summary>
    /// Recalcule chaque ligne avec l'offre réelle de l'œuvre : même calcul que la fiche œuvre
    /// (OfferContext, partagé avec PricingViewModelBuilder.GetOfferAsync), donc même prix que celui affiché.
    /// Grille de prix illisible : devis et commande REFUSÉS (PriceLadderUnavailableException → 503), jamais un prix recalculé.
    /// Une combinaison absente de l'offre (format retiré, œuvre dépubliée, fournisseur incapable…) est refusée.
    /// </summary>
    public class OrderPricer : IOrderPricer
    {
        private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

        private readonly IArtworkService _artworks;
        private readonly IOfferCalculator _offers;
        private readonly PricingSettingsProvider _settings;
        private readonly IPromotionPricingLoader? _promotions;

        public OrderPricer(IArtworkService artworks, IOfferCalculator offers, PricingSettingsProvider settings, IPromotionPricingLoader? promotions = null)
        {
            _artworks = artworks;
            _offers = offers;
            _settings = settings;
            _promotions = promotions;
        }

        public async Task<bool> VatFranchiseAsync() => (await _settings.GetAsync()).Settings.VatFranchise;

        public async Task<IReadOnlyList<PricedLine>> PriceAsync(IReadOnlyList<CheckoutLine> lines)
        {
            var context = await _offers.LoadAsync();   // même calcul que la fiche œuvre (OfferContext)
            PriceLadderPricing.RequireForOrder(context.Ladder ?? PriceLadderSnapshot.Unreadable);
            var offers = new Dictionary<int, (Domain.Models.Artwork Artwork, ArtworkOffer Offer)>();
            var result = new List<PricedLine>();

            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var artwork = line.ArtworkId is int id ? await _artworks.GetArtworkByIdAsync(id)
                    : !string.IsNullOrWhiteSpace(line.Slug) ? await _artworks.GetArtworkBySlugAsync(line.Slug) : null;
                if (artwork == null || !artwork.IsOnSite)   // œuvre ou collection dépubliée : invendable
                {
                    result.Add(new PricedLine(index, null, "Cette œuvre n’est plus disponible."));
                    continue;
                }

                if (!offers.TryGetValue(artwork.Id, out var cached))
                {
                    cached = (artwork, context.BuildForOrder(artwork));
                    offers[artwork.Id] = cached;
                }

                result.Add(Price(index, line, cached.Artwork, cached.Offer));
            }

            // Offres (Admin · Promotions) : une seule par article, la plus avantageuse, calculée ICI (panier, commande, Stripe).
            if (_promotions != null && result.Any(r => r.Item != null))
            {
                var promos = await _promotions.LoadAsync(offers.Keys.ToList());
                for (var i = 0; i < result.Count; i++)
                    if (result[i].Item is { } item && offers.TryGetValue(item.ArtworkId, out var o))
                        result[i] = ApplyPromo(result[i], o.Artwork, o.Offer, promos);
            }
            return result;
        }

        /// <summary>Remise d'une ligne déjà tarifée (fonction pure, testée) : prix unitaire remplacé par le prix remisé.</summary>
        public static PricedLine ApplyPromo(PricedLine line, Domain.Models.Artwork artwork, ArtworkOffer offer, PromotionPricing promos)
        {
            if (line.Item is not { } item) return line;
            var price = offer.Prices.FirstOrDefault(p => p.Support == item.Support && p.Size == item.Size && p.Frame == item.Frame && p.Mat == item.Mat);
            if (price == null || promos.Apply(artwork, price) is not { } promo) return line;
            var before = item.UnitPriceCents;
            item.UnitPriceCents = (long)Math.Round(promo.Price * 100m, MidpointRounding.AwayFromZero);
            // L'offre est gardée dans la ligne de commande (admin, e-mail) : id, nom, mention (français ; la langue de la commande la remplace à la création), remise d'un exemplaire.
            item.PromoOfferId = promo.OfferId;
            item.PromoName = promo.OfferName;
            item.PromoMention = promo.Mention;
            item.PromoDiscountCents = before - item.UnitPriceCents;
            return line with { Promo = promo };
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
            }, null, null, artwork.CollectionId);
        }

        /// <summary>« 60 × 90 cm » : largeur × hauteur dans le sens de l'œuvre.</summary>
        public static string SizeLabel(OfferSize size)
            => $"{(size.WidthMm / 10m).ToString("0.#", Fr)} × {(size.HeightMm / 10m).ToString("0.#", Fr)} cm";

        private static string Lower(string s) => s.Length == 0 ? s : char.ToLower(s[0], Fr) + s[1..];
    }
}
