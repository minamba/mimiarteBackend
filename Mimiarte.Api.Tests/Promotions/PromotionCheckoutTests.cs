using System.Text.Json;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Api.Tests.Orders;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Promotions;
using Moq;
using Xunit;

namespace Mimiarte.Api.Tests.Promotions
{
    /// <summary>
    /// Panier → commande → Stripe (simulé) avec une offre : le montant envoyé à Stripe est le prix REMISÉ calculé par le
    /// serveur (OrderPricer.ApplyPromo), jamais un prix venu du navigateur.
    /// </summary>
    public class PromotionCheckoutTests
    {
        private static readonly DateTime Now = DateTime.UtcNow;
        private static readonly Artwork Confluence = new() { Id = 7, CollectionId = 3, Title = "Confluence", IsPublished = true };
        private static readonly ArtworkOffer Offer = new(Array.Empty<OfferSupport>(),
            new[] { new OfferPrice("toile", "40x30", "aucun", null, 109m), new OfferPrice("papier", "40x30", "noir", null, 89m) }, null, true);

        private static PromoOffer Winter(string target = OfferTargets.Site, params string[] keys)
            => new(1, "Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, target, keys, null, Now.AddDays(5), true, true, Now.AddDays(-1));

        private static PromotionPricing Pricing(PromoOffer? offer, decimal? priceDaysAgo40 = null)
        {
            var history = new Dictionary<(int, string), IReadOnlyList<PricePoint>>();
            if (priceDaysAgo40 is { } p) history[(7, "toile|40x30|aucun|")] = new[] { new PricePoint(Now.AddDays(-40), p) };
            return new PromotionPricing(offer == null ? Array.Empty<PromoOffer>() : new[] { offer }, history, Now);
        }

        private static PaymentTestKit Kit(PromotionPricing promos)
        {
            var kit = new PaymentTestKit();
            kit.Pricer.Setup(p => p.PriceAsync(It.IsAny<IReadOnlyList<CheckoutLine>>()))
                .ReturnsAsync((IReadOnlyList<CheckoutLine> lines) => lines
                    .Select((l, i) => OrderPricer.ApplyPromo(new PricedLine(i, WithQuantity(PaymentTestKit.Item(), l.Quantity), null), Confluence, Offer, promos)).ToList());
            return kit;
        }

        private static OrderItem WithQuantity(OrderItem item, int quantity) { item.Quantity = quantity; return item; }

        [Fact]
        public async Task Stripe_recoit_le_prix_remise()
        {
            var kit = Kit(Pricing(Winter()));
            var result = await kit.Checkout.CreateAsync(PaymentTestKit.Request(), null);
            Assert.True(result.Status == Mimiarte.Api.Utils.OperationStatus.Success, result.Message);
            kit.Payments.Verify(p => p.CreateSessionAsync(
                It.Is<Order>(o => o.Items.Single().UnitPriceCents == 8720 && o.TotalCents == 8720),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Sans_offre_le_prix_reste_entier()
        {
            var kit = Kit(Pricing(null));
            await kit.Checkout.CreateAsync(PaymentTestKit.Request(), null);
            kit.Payments.Verify(p => p.CreateSessionAsync(It.Is<Order>(o => o.TotalCents == 10900),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Offre_sur_une_autre_collection_ne_touche_pas_le_panier()
        {
            var kit = Kit(Pricing(Winter(OfferTargets.Collections, "9")));
            await kit.Checkout.CreateAsync(PaymentTestKit.Request(), null);
            kit.Payments.Verify(p => p.CreateSessionAsync(It.Is<Order>(o => o.TotalCents == 10900),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Devis_du_panier_montre_mention_prix_barre_legal_et_fin()
        {
            var kit = Kit(Pricing(Winter(), priceDaysAgo40: 109m));
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 2 } },
            }));
            var line = quote.GetProperty("lines")[0];
            Assert.Equal(87.2m, line.GetProperty("unitPrice").GetDecimal());
            Assert.Equal(109m, line.GetProperty("referenceUnitPrice").GetDecimal());
            Assert.Equal("Offre d’hiver", line.GetProperty("promoMention").GetString());
            Assert.Equal(JsonValueKind.String, line.GetProperty("promoEndsAt").ValueKind);
            Assert.Equal(174.4m, quote.GetProperty("total").GetDecimal());
        }

        [Fact]
        public async Task Devis_sans_historique_barre_le_prix_normal()
        {
            var kit = Kit(Pricing(Winter()));
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            }));
            var line = quote.GetProperty("lines")[0];
            Assert.Equal(JsonValueKind.Number, line.GetProperty("referenceUnitPrice").ValueKind);   // prix barré = prix normal
            Assert.True(line.GetProperty("referenceUnitPrice").GetDecimal() > line.GetProperty("unitPrice").GetDecimal());
        }

        // ------------------------------------------------------------------ saisie admin

        [Fact]
        public void Activation_horodatee_au_passage_a_allume_seulement()
        {
            var body = new PromoOfferBody("Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, null, null, null, true, false);
            var first = PromotionsController.ToOffer(1, body, null);
            Assert.NotNull(first.ActivatedAtUtc);
            var kept = PromotionsController.ToOffer(1, body, first with { ActivatedAtUtc = Now.AddDays(-9) });
            Assert.Equal(Now.AddDays(-9), kept.ActivatedAtUtc);                                  // reste allumée : date gardée
            Assert.Null(PromotionsController.ToOffer(1, body with { Enabled = false }, kept).ActivatedAtUtc);
        }

        [Fact]
        public void Offre_expiree_puis_prolongee_reactivee_et_prix_barre_recalcule()
        {
            // Hiver -20 % du J-20 au J-10 (109 → 87,20), puis prolongée aujourd'hui jusqu'au J+5.
            var previous = Winter() with { ActivatedAtUtc = Now.AddDays(-20), EndsAtUtc = Now.AddDays(-10) };
            var body = new PromoOfferBody("Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, null, null, Now.AddDays(5), true, true);

            var prolonged = PromotionsController.ToOffer(1, body, previous, Now);
            Assert.Equal(Now, prolonged.ActivatedAtUtc);                                          // nouvelle remise : nouvelle activation
            Assert.Equal(Now.AddDays(-20),                                                         // pas encore expirée : date gardée
                PromotionsController.ToOffer(1, body, previous with { EndsAtUtc = Now.AddDays(1) }, Now).ActivatedAtUtc);

            // Prix barré = prix normal du tableau (109 €), quel que soit l'historique.
            var history = new Dictionary<(int, string), IReadOnlyList<PricePoint>>
            {
                [(7, "toile|40x30|aucun|")] = new[] { new PricePoint(Now.AddDays(-60), 109m), new PricePoint(Now.AddDays(-20), 87.2m), new PricePoint(Now.AddDays(-10), 109m) },
            };
            var applied = new PromotionPricing(new[] { prolonged }, history, Now).Apply(Confluence, Offer.Prices[0]);
            Assert.NotNull(applied);
            Assert.Equal(87.2m, applied!.Price);
            Assert.Equal(109m, applied.ReferencePrice);
        }

        [Theory]
        [InlineData("/collections/horizons", "/collections/horizons")]
        [InlineData("https://ailleurs.test", null)]
        [InlineData("//ailleurs.test", null)]
        [InlineData("javascript:alert(1)", null)]
        [InlineData("/\\ailleurs", null)]
        public void Lien_de_destination_interne_seulement(string input, string? expected)
            => Assert.Equal(expected, PromotionsController.CleanLink(input));
    }
}
