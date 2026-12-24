using System.Text.Json;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Orders;
using Moq;

namespace Mimiarte.Api.Tests.Orders
{
    /// <summary>
    /// Lot « livraison monde » (24/12/2026) au niveau du service : devis et commande hors UE (paiement de TEST simulé),
    /// Malte (B013), motif de refus traduit par le site (B010). Les tarifs sont ceux qu'« Appliquer » crée (NewRate).
    /// À LANCER SUR LE PC (PaymentTestKit et CheckoutService n'existent pas sur le serveur).
    /// </summary>
    public class LivraisonMondeApiTests
    {
        private static void AddRate(PaymentTestKit kit, string country, string tier, int cost, int additional)
            => kit.ShippingRates.Rates.Add(ShippingImportPlanner.NewRate(new ShippingCost(country, tier, cost, additional), DateTime.UnixEpoch, "test"));

        /// <summary>Table comme en production : la France chargée (toile 40 × 30 du kit et papier A4), pas Malte.</summary>
        private static PaymentTestKit Kit()
        {
            var kit = new PaymentTestKit();
            AddRate(kit, "FR", "toile-40x30", 800, 267);
            AddRate(kit, "FR", "papier-29.7x21", 1399, 0);
            return kit;
        }

        private static CheckoutRequest Request(string country, string postal, string city)
        {
            var r = PaymentTestKit.Request();
            r.Country = country; r.PostalCode = postal; r.City = city;
            return r;
        }

        private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);

        // Turquie : tarif « Appliquer » (40 € × 1,44 = 57,60 → 58 €), port ajouté au total, pays et code postal transmis.
        [Fact]
        public async Task Commande_hors_UE_nouveau_pays_frais_et_adresse_transmis_au_paiement()
        {
            var kit = Kit();
            AddRate(kit, "TR", "toile-40x30", 4000, 1333);
            Order? sent = null;
            kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .Callback((Order o, string _, string _, string? _, IReadOnlyDictionary<int, string>? _, CancellationToken _) => sent = o)
                .ReturnsAsync(new PaymentSession("cs_test_tr", "https://checkout.stripe.test/cs_test_tr"));

            var result = await kit.Checkout.CreateAsync(Request("TR", "34000", "Istanbul"), null);

            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.NotNull(sent);
            Assert.Equal(5800, sent!.ShippingCents);
            Assert.Equal(10900 + 5800, sent.TotalCents);
            Assert.Equal("TR", sent.Country);
            Assert.Equal("34000", sent.PostalCode);
        }

        [Fact]
        public async Task Devis_hors_UE_avant_application_refuse_avec_motif()
        {
            var quote = Json(await Kit().Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, Country = "SG" }));
            Assert.False(quote.GetProperty("shippingAvailable").GetBoolean());
            Assert.Equal(ShippingErrorCodes.CountryNotServed, quote.GetProperty("shippingErrorCode").GetString());
        }

        [Fact]
        public async Task Commande_hors_UE_sans_tarif_refusee_sans_commande()
        {
            var kit = Kit();
            var result = await kit.Checkout.CreateAsync(Request("SG", "018956", "Singapore"), null);
            Assert.Equal(OperationStatus.Invalid, result.Status);
            kit.Orders.Verify(o => o.CreateAsync(It.IsAny<Order>()), Times.Never);
        }

        // B013 : la toile du kit vers Malte est refusée (Printumo ne la livre pas), avec le motif « format ».
        [Fact]
        public async Task Malte_toile_refusee_motif_format()
        {
            var quote = Json(await Kit().Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, Country = "MT" }));
            Assert.False(quote.GetProperty("shippingAvailable").GetBoolean());
            Assert.Equal(ShippingErrorCodes.FormatNotDeliverable, quote.GetProperty("shippingErrorCode").GetString());
        }

        // B013 : Malte proposée à la commande (pays de l'UE sans ligne, livré aux tarifs papier de la France).
        [Fact]
        public async Task Malte_proposee_dans_les_pays_de_la_commande()
        {
            var quote = Json(await Kit().Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, Country = "FR" }));
            var countries = quote.GetProperty("shippingCountries").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert.Contains("MT", countries);
            Assert.DoesNotContain("SG", countries);   // hors UE : seulement avec un tarif appliqué
        }

        // PC : ajouter ici le cas PAPIER vers Malte (offert) avec une ligne papier du kit, si PaymentTestKit.Request() le permet
        // (support = « papier », taille 29.7 x 21) : attendu shippingAvailable = true, shipping = 0, dutiesNotice = null.
    }
}
