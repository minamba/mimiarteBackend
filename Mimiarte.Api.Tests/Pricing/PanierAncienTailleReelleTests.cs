using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Pricing;

namespace Mimiarte.Api.Tests.Pricing
{
    /// <summary>
    /// Lot A : un panier ancien d'une œuvre 4:3 contenant la toile « 65x50 » (25 × 20″, 5:4, plus proposée en 4:3) est refusé
    /// proprement par le serveur (message existant du panier périmé), donc jamais envoyé au fabricant.
    /// </summary>
    public class PanierAncienTailleReelleTests
    {
        [Fact]
        public void Toile_65x50_d_un_panier_ancien_d_une_oeuvre_4_3_est_refusee_70x55_est_acceptee()
        {
            var artwork = new Artwork { Id = 1, Slug = "a", Title = "A", Price = 100m, IsPublished = true, ImageWidth = 4000, ImageHeight = 3000 };
            var costs = new[] { "40x30", "65x50", "70x55" }.Select(s => new PrintCost { Provider = "t", Support = "toile", Size = s, CostCents = 1000 })
                .Append(new PrintCost { Provider = "t", Support = "papier", Size = "40x30", Framed = true, CostCents = 1000 })
                .ToList();
            var offer = new OfferContext(costs, new PricingSettings(), _ => true).Build(artwork);

            var stale = OrderPricer.Price(0, new CheckoutLine(1, null, "toile", "65x50", "aucun", null, 1), artwork, offer);
            Assert.Null(stale.Item);
            Assert.Equal("Cette finition n’est plus proposée pour cette œuvre : choisissez-en une autre sur sa fiche.", stale.Error);

            var good = OrderPricer.Price(0, new CheckoutLine(1, null, "toile", "70x55", "aucun", null, 1), artwork, offer);
            Assert.NotNull(good.Item);
        }
    }
}
