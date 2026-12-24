using System.Text.Json;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Orders;
using Moq;

namespace Mimiarte.Api.Tests.Orders
{
    /// <summary>
    /// Livraison internationale (23/12/2026) : frais dans le panier, la commande et la page Stripe. Correction Omar : hors UE,
    /// seulement avec un tarif par taille chargé dans l'admin (table vide = UE et Monaco seulement).
    /// </summary>
    public class InternationalShippingTests
    {
        /// <summary>Tarif de la toile 40 × 30 (article du kit) vers un pays hors UE, règle par défaut (coût × 1,20, à l'euro).</summary>
        private static void AddRate(PaymentTestKit kit, string country, int cost, int additional, int min = 4, int max = 10)
        {
            var r = ShippingImportPlanner.NewRate(new ShippingCost(country, "toile-40x30", cost, additional), DateTime.UnixEpoch, "test");
            r.MinDays = min; r.MaxDays = max;
            kit.ShippingRates.Rates.Add(r);
            foreach (var eu in new[] { "FR", "BE", "DE", "AT" })
                kit.ShippingRates.Rates.Add(ShippingImportPlanner.NewRate(new ShippingCost(eu, "toile-40x30", 800, 267), DateTime.UnixEpoch, "test"));
        }

        private static CheckoutRequest Request(string country, string postal, string city, int quantity = 1)
        {
            var r = PaymentTestKit.Request();
            r.Country = country; r.PostalCode = postal; r.City = city;
            r.Lines[0].Quantity = quantity;
            return r;
        }

        private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);

        [Theory]
        [InlineData("FR", "75001", "Paris", 0)]
        [InlineData("BE", "1050", "Ixelles", 0)]
        [InlineData("DE", "10115", "Berlin", 0)]
        [InlineData("AT", "1010", "Wien", 0)]
        [InlineData("CH", "8001", "Zürich", 1600)]        // tarif chargé : 10,99 × 1,2 × 1,2 (TVA du port) → 16 €
        [InlineData("GB", "SW1A 1AA", "London", 1200)]    // 8,00 × 1,44 = 11,52 → 12 €
        [InlineData("US", "10001", "New York", 2300)]     // 15,92 × 1,44 = 22,92 → 23 €
        [InlineData("CA", "H2X 1Y4", "Montréal", 3500)]   // 24,00 × 1,44 = 34,56 → 35 €
        public async Task Commande_frais_de_la_zone_ajoutes_au_total(string country, string postal, string city, long fee)
        {
            var kit = new PaymentTestKit();
            if (fee > 0) AddRate(kit, country, country switch { "CH" => 1099, "GB" => 800, "US" => 1592, _ => 2400 }, 300);
            Order? sent = null;
            kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .Callback((Order o, string _, string _, string? _, IReadOnlyDictionary<int, string>? _, CancellationToken _) => sent = o)
                .ReturnsAsync(new PaymentSession("cs_test_1", "https://checkout.stripe.test/cs_test_1"));

            var result = await kit.Checkout.CreateAsync(Request(country, postal, city), null);

            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.NotNull(sent);
            Assert.Equal(fee, sent!.ShippingCents);
            Assert.Equal(10900 + fee, sent.TotalCents);
            Assert.Equal(country, sent.Country);
        }

        [Fact]
        public async Task Commande_hors_zone_refusee_sans_commande()
        {
            var kit = new PaymentTestKit();
            var result = await kit.Checkout.CreateAsync(Request("JP", "100-0001", "Tokyo"), null);
            Assert.Equal(OperationStatus.Invalid, result.Status);
            kit.Orders.Verify(o => o.CreateAsync(It.IsAny<Order>()), Times.Never);
        }

        [Fact]
        public async Task Commande_code_postal_americain_invalide_refusee()
        {
            var kit = new PaymentTestKit();
            var result = await kit.Checkout.CreateAsync(Request("US", "1000", "New York"), null);
            Assert.Equal(OperationStatus.Invalid, result.Status);
            Assert.Contains("ZIP", result.Message);
        }

        [Fact]
        public async Task Plusieurs_exemplaires_supplement_par_exemplaire()
        {
            var kit = new PaymentTestKit();
            kit.Pricer.Setup(p => p.PriceAsync(It.IsAny<IReadOnlyList<CheckoutLine>>()))
                .ReturnsAsync((IReadOnlyList<CheckoutLine> lines) => lines.Select((l, i) =>
                {
                    var item = PaymentTestKit.Item(); item.Quantity = l.Quantity; return new PricedLine(i, item, null);
                }).ToList());
            AddRate(kit, "CH", 1099, 366);   // 16 € puis 3,66 × 1,44 = 5,27 → 6 € par exemplaire en plus
            var result = await kit.Checkout.CreateAsync(Request("CH", "8001", "Zürich", quantity: 3), null);
            var order = kit.Store.Values.Single();
            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.Equal(1600 + 2 * 600, order.ShippingCents);
            Assert.Equal(3 * 10900 + 2800, order.TotalCents);
        }

        [Fact]
        public async Task Zones_configurees_remplacent_la_grille_mais_jamais_hors_UE()
        {
            var kit = new PaymentTestKit();
            kit.OrderOptions = new OrderOptions
            {
                ShippingZones = new() { new ShippingZone { Code = "FR", Countries = new() { "FR" } }, new ShippingZone { Code = "BE", Countries = new() { "BE", "CH" }, FirstItemCents = 990 } },
            };
            Assert.Equal(OperationStatus.Invalid, (await kit.Checkout.CreateAsync(Request("US", "10001", "New York"), null)).Status);
            Assert.Equal(OperationStatus.Invalid, (await kit.Checkout.CreateAsync(Request("CH", "8001", "Zürich"), null)).Status);   // CH ignoré
            Assert.Equal(OperationStatus.Success, (await kit.Checkout.CreateAsync(Request("BE", "1050", "Ixelles"), null)).Status);
            Assert.Equal(990, kit.Store.Values.Single().ShippingCents);
        }

        [Fact]
        public async Task Panier_sans_pays_france_offerte_comme_avant()
        {
            var kit = new PaymentTestKit();
            var quote = Json(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines }));
            Assert.Equal(0m, quote.GetProperty("shipping").GetDecimal());
            Assert.Equal(109m, quote.GetProperty("total").GetDecimal());
            Assert.True(quote.GetProperty("freeShipping").GetBoolean());
            Assert.Equal("FR", quote.GetProperty("shippingCountry").GetString());
            Assert.Equal(JsonValueKind.Null, quote.GetProperty("dutiesNotice").ValueKind);
            Assert.Equal(28, quote.GetProperty("shippingCountries").GetArrayLength());   // table vide : UE (Malte comprise, B013) + Monaco
        }

        [Fact]
        public async Task Panier_vers_les_etats_unis_frais_delai_et_douane()
        {
            var kit = new PaymentTestKit();
            AddRate(kit, "US", 1592, 531);
            var quote = Json(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, Country = "us" }));
            Assert.Equal(23m, quote.GetProperty("shipping").GetDecimal());   // 15,92 × 1,44 = 22,92 → 23 €
            Assert.Equal(132m, quote.GetProperty("total").GetDecimal());
            Assert.False(quote.GetProperty("freeShipping").GetBoolean());
            Assert.Equal(ShippingRules.DutiesText, quote.GetProperty("dutiesNotice").GetString());
            Assert.Equal(10, quote.GetProperty("shippingZone").GetProperty("maxDays").GetInt32());
        }

        [Fact]
        public async Task Panier_pays_non_livre_signale()
        {
            var kit = new PaymentTestKit();
            var quote = Json(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, Country = "JP" }));
            Assert.False(quote.GetProperty("shippingAvailable").GetBoolean());
            Assert.Equal(109m, quote.GetProperty("total").GetDecimal());
        }
    }
}
