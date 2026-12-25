using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Api.Tests.Orders;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Promotions;
using Moq;
using Xunit;

namespace Mimiarte.Api.Tests.Promotions
{
    /// <summary>
    /// Finitions des promotions : l'offre appliquée est gardée dans la commande (id, nom, mention dans la langue de la commande,
    /// remise d'un exemplaire), visible dans l'admin et dans les e-mails ; mention par langue (vide = français).
    /// </summary>
    public class PromotionFinitionsTests
    {
        private static readonly DateTime Now = DateTime.UtcNow;
        private static readonly Artwork Confluence = new() { Id = 7, CollectionId = 3, Title = "Confluence", IsPublished = true };
        private static readonly ArtworkOffer Offer = new(Array.Empty<OfferSupport>(),
            new[] { new OfferPrice("toile", "40x30", "aucun", null, 109m) }, null, true);

        private static PromoOffer Winter(IReadOnlyDictionary<string, string>? mentions = null)
            => new(4, "Hiver 2026 (interne)", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, Array.Empty<string>(),
                null, Now.AddDays(5), true, false, Now.AddDays(-1), mentions);

        private static readonly IReadOnlyDictionary<string, string> Translated = new Dictionary<string, string> { ["en"] = "Winter offer", ["de"] = "Winterangebot" };

        private static PaymentTestKit Kit(PromoOffer? offer)
        {
            var promos = new PromotionPricing(offer == null ? Array.Empty<PromoOffer>() : new[] { offer },
                new Dictionary<(int, string), IReadOnlyList<PricePoint>>(), Now);
            var kit = new PaymentTestKit();
            kit.Pricer.Setup(p => p.PriceAsync(It.IsAny<IReadOnlyList<CheckoutLine>>()))
                .ReturnsAsync((IReadOnlyList<CheckoutLine> lines) => lines
                    .Select((l, i) => OrderPricer.ApplyPromo(new PricedLine(i, PaymentTestKit.Item(), null), Confluence, Offer, promos)).ToList());
            return kit;
        }

        private static async Task<Order> CreatedOrder(PaymentTestKit kit, string language)
        {
            Order? created = null;
            kit.Orders.Setup(o => o.CreateAsync(It.IsAny<Order>())).Callback<Order>(o => created = o).ReturnsAsync((Order o) => { o.Id = 1; o.Number = "MA-2026-0001"; return o; });
            var request = PaymentTestKit.Request();
            request.Language = language;
            var result = await kit.Checkout.CreateAsync(request, null);
            Assert.True(result.Status == Mimiarte.Api.Utils.OperationStatus.Success, result.Message);
            return Assert.IsType<Order>(created);
        }

        // ------------------------------------------------------------------ l'offre gardée dans la commande

        [Fact]
        public void Ligne_remisee_garde_id_nom_mention_et_remise()
        {
            var promos = new PromotionPricing(new[] { Winter() }, new Dictionary<(int, string), IReadOnlyList<PricePoint>>(), Now);
            var line = OrderPricer.ApplyPromo(new PricedLine(0, PaymentTestKit.Item(), null), Confluence, Offer, promos);
            var item = line.Item!;
            Assert.Equal(8720, item.UnitPriceCents);
            Assert.Equal(4, item.PromoOfferId);
            Assert.Equal("Hiver 2026 (interne)", item.PromoName);
            Assert.Equal("Offre d’hiver", item.PromoMention);
            Assert.Equal(2180, item.PromoDiscountCents);   // 109,00 − 87,20 pour UN exemplaire
        }

        [Fact]
        public void Ligne_sans_offre_ne_garde_rien()
        {
            var line = OrderPricer.ApplyPromo(new PricedLine(0, PaymentTestKit.Item(), null), Confluence, Offer, PromotionPricing.None);
            Assert.Null(line.Item!.PromoOfferId);
            Assert.Null(line.Item.PromoName);
            Assert.Null(line.Item.PromoMention);
            Assert.Null(line.Item.PromoDiscountCents);
        }

        [Theory]
        [InlineData("fr", "Offre d’hiver")]
        [InlineData("en", "Winter offer")]
        [InlineData("de", "Winterangebot")]
        [InlineData("it", "Offre d’hiver")]    // pas de traduction italienne : le français
        public async Task Commande_enregistre_la_mention_dans_sa_langue(string language, string expected)
        {
            var order = await CreatedOrder(Kit(Winter(Translated)), language);
            var item = order.Items.Single();
            Assert.Equal(expected, item.PromoMention);
            Assert.Equal(4, item.PromoOfferId);
            Assert.Equal(2180, item.PromoDiscountCents);
            Assert.Equal(8720, order.TotalCents);
        }

        [Fact]
        public async Task Commande_sans_offre_aucun_champ_promo()
        {
            var order = await CreatedOrder(Kit(null), "fr");
            Assert.Null(order.Items.Single().PromoOfferId);
            Assert.Equal(10900, order.TotalCents);
        }

        [Fact]
        public async Task Devis_mention_dans_la_langue_du_site_vide_egale_francais()
        {
            var kit = Kit(Winter(new Dictionary<string, string> { ["en"] = "Winter offer", ["de"] = "  " }));
            async Task<string?> Mention(string? lang) => JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Language = lang,
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            })).GetProperty("lines")[0].GetProperty("promoMention").GetString();
            Assert.Equal("Winter offer", await Mention("en"));
            Assert.Equal("Offre d’hiver", await Mention("de"));   // allemand vide → français
            Assert.Equal("Offre d’hiver", await Mention(null));
        }

        // ------------------------------------------------------------------ admin et e-mails

        private static Order PaidOrder(string language, string mention)
        {
            var item = PaymentTestKit.Item();
            item.UnitPriceCents = 8720; item.PromoOfferId = 4; item.PromoName = "Hiver 2026 (interne)"; item.PromoMention = mention; item.PromoDiscountCents = 2180;
            return new Order
            {
                Id = 1, Number = "MA-2026-0001", TrackingToken = "jeton", Status = OrderStatuses.Confirmed, Email = "client@exemple.test",
                FirstName = "Camille", LastName = "Test", AddressLine1 = "1 rue de l’Essai", PostalCode = "75001", City = "Paris", Country = "FR",
                Language = language, Currency = "EUR", SubtotalCents = 8720, TotalCents = 8720, CreatedAt = Now, Items = new List<OrderItem> { item },
            };
        }

        [Fact]
        public void Vue_admin_montre_offre_nom_remise_et_prix_avant_remise()
        {
            var view = JsonSerializer.SerializeToElement(OrderViews.Admin(PaidOrder("fr", "Offre d’hiver"), null));
            var promo = view.GetProperty("items")[0].GetProperty("promo");
            Assert.Equal(4, promo.GetProperty("offerId").GetInt32());
            Assert.Equal("Hiver 2026 (interne)", promo.GetProperty("name").GetString());
            Assert.Equal(21.8m, promo.GetProperty("discountUnit").GetDecimal());
            Assert.Equal(109m, promo.GetProperty("originalUnitPrice").GetDecimal());
            Assert.Equal(87.2m, view.GetProperty("items")[0].GetProperty("unitPrice").GetDecimal());
        }

        [Fact]
        public void Vue_admin_sans_offre_promo_null()
        {
            var order = PaidOrder("fr", "x");
            order.Items[0].PromoOfferId = null;
            var view = JsonSerializer.SerializeToElement(OrderViews.Admin(order, null));
            Assert.Equal(JsonValueKind.Null, view.GetProperty("items")[0].GetProperty("promo").ValueKind);
        }

        private static SiteUrls Urls()
        {
            var monitor = new Mock<IOptionsMonitor<OrderOptions>>();
            monitor.SetupGet(o => o.CurrentValue).Returns(new OrderOptions { SiteUrl = "https://site.test" });
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["PrintFiles:PublicBaseUrl"] = "https://api.test" }).Build();
            return new SiteUrls(config, env.Object, monitor.Object);
        }

        [Theory]
        [InlineData("fr", "Offre d’hiver")]
        [InlineData("en", "Winter offer")]
        public void Email_de_confirmation_montre_la_mention(string language, string mention)
        {
            var (_, html) = OrderEmails.Confirmation(PaidOrder(language, mention), Urls());
            Assert.Contains(System.Net.WebUtility.HtmlEncode(mention), html);
        }

        [Fact]
        public void Email_interne_montre_offre_numero_et_remise()
        {
            var (_, html) = OrderEmails.NewOrderInternal(PaidOrder("en", "Winter offer"), Urls());
            Assert.Contains("Hiver 2026 (interne)", html);
            Assert.Contains(System.Net.WebUtility.HtmlEncode("(n° 4)"), html);
            Assert.Contains("21,80", html);
        }

        [Fact]
        public void Email_sans_offre_inchange()
        {
            var order = PaidOrder("fr", "Offre d’hiver");
            order.Items[0].PromoMention = null; order.Items[0].PromoOfferId = null;
            Assert.DoesNotContain("Offre", OrderEmails.NewOrderInternal(order, Urls()).Html);
            Assert.Equal("", OrderEmails.PromoSuffix(order.Items[0]));
        }

        // ------------------------------------------------------------------ saisie admin des mentions

        [Fact]
        public void Saisie_des_mentions_vides_retirees_cles_normalisees()
        {
            var body = new PromoOfferBody("Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, null, null, null, true, false,
                new Dictionary<string, string?> { ["EN"] = " Winter offer ", ["de"] = "", ["it"] = null });
            var offer = PromotionsController.ToOffer(1, body, null);
            Assert.Equal(new Dictionary<string, string> { ["en"] = "Winter offer" }, offer.Mentions);
            Assert.Null(PromotionRules.Validate(offer));
        }

        [Fact]
        public void Saisie_langue_inconnue_refusee()
        {
            var body = new PromoOfferBody("Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, null, null, null, true, false,
                new Dictionary<string, string?> { ["xx"] = "Oferta" });   // es, it, ar, zh acceptées depuis les codes promo (24/12)
            Assert.Equal("Langue de mention inconnue : xx.", PromotionRules.Validate(PromotionsController.ToOffer(1, body, null)));
        }
    }
}
