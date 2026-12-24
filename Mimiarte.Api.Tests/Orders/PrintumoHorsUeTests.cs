using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Domain.Fulfillment;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace Mimiarte.Api.Tests.Orders
{
    /// <summary>
    /// Lot « livraison monde » (24/12/2026), étape 6 : une commande hors UE (Turquie, Singapour) part chez Printumo avec le
    /// pays ISO, le code postal et la ville de l'adresse. JSON RÉELLEMENT produit par PrintumoFulfillmentProvider, lu sur un
    /// faux client HTTP (aucun réseau, clé factice) ; rien n'est envoyé à Printumo. Le JSON est écrit dans la sortie du test
    /// (relevé joint au compte rendu).
    /// </summary>
    public class PrintumoHorsUeTests
    {
        private readonly ITestOutputHelper _out;
        public PrintumoHorsUeTests(ITestOutputHelper output) => _out = output;

        private sealed class Capture : HttpMessageHandler
        {
            public List<(string Url, string Body)> Requests { get; } = new();
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Requests.Add((request.RequestUri?.AbsolutePath ?? "", request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct)));
                return new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("{\"api_image_order_id\":731}") };
            }
        }

        private static (PrintumoFulfillmentProvider Provider, Capture Http) Make()
        {
            var options = new FulfillmentOptions
            {
                Printumo = new PrintumoOptions
                {
                    ApiKey = "factice",   // clé factice (aucun appel réel)
                    Supports = new(StringComparer.OrdinalIgnoreCase)
                    {
                        ["toile"] = new PrintumoSupport { PrintTypeId = 2, MarketId = 1, Sizes = new(StringComparer.OrdinalIgnoreCase) { ["65x50"] = 33 }, Frames = new(StringComparer.OrdinalIgnoreCase) { ["aucun"] = 2 } },
                        ["papier"] = new PrintumoSupport { PrintTypeId = 1, MarketId = 3, Sizes = new(StringComparer.OrdinalIgnoreCase) { ["40x30"] = 63 }, Frames = new(StringComparer.OrdinalIgnoreCase) { ["noir"] = 6 } },
                    },
                },
            };
            var snapshot = new Mock<IOptionsSnapshot<FulfillmentOptions>>();
            snapshot.SetupGet(s => s.Value).Returns(options);
            var http = new Capture();
            return (new PrintumoFulfillmentProvider(new HttpClient(http), snapshot.Object, NullLogger<PrintumoFulfillmentProvider>.Instance), http);
        }

        private static FulfillmentOrderRequest Order(string number, string postal, string city, string country) => new(number,
            new FulfillmentAddress("Client", "Test", "client@exemple.test", "1 rue de test", null, postal, city, country),
            new List<FulfillmentItem>
            {
                new(new PrintSpec("toile", "65x50", "aucun"), "https://api.test/api/print-files/signe/7-M", 1),
                new(new PrintSpec("papier", "40x30", "noir"), "https://api.test/api/print-files/signe/8-M", 2),
            });

        [Theory]
        [InlineData("MA-2026-0901", "34000", "Istanbul", "TR")]
        [InlineData("MA-2026-0902", "018956", "Singapore", "SG")]
        public async Task Commande_hors_UE_part_avec_pays_ISO_code_postal_et_ville(string number, string postal, string city, string country)
        {
            var (provider, http) = Make();
            await provider.SubmitAsync(Order(number, postal, city, country));

            var (url, body) = Assert.Single(http.Requests);
            _out.WriteLine($"POST {url}");
            using var doc = JsonDocument.Parse(body);
            _out.WriteLine(JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true }));

            // Pays ISO, code postal (zéro initial gardé pour Singapour) et ville de l'adresse.
            var address = doc.RootElement.GetProperty("shipping_address");
            Assert.Equal(country, address.GetProperty("country_code").GetString());
            Assert.Equal(postal, address.GetProperty("postcode").GetString());
            Assert.Equal(city, address.GetProperty("city").GetString());
            var lines = doc.RootElement.GetProperty("line_items");
            Assert.Equal(2, lines.GetArrayLength());
            Assert.Equal(33, lines[0].GetProperty("size_id").GetInt32());   // toile 65x50
            Assert.Equal(63, lines[1].GetProperty("size_id").GetInt32());   // papier 40x30
            Assert.Equal(2, lines[1].GetProperty("quantity").GetInt32());
        }
    }
}
