using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Domain.Fulfillment;
using Moq;

namespace Mimiarte.Api.Tests.PrintFiles
{
    /// <summary>
    /// Lot D : bord des toiles (https://printumo.com/api-docs, « Canvas wrapping », lu le 20/12/2026). On lit le JSON
    /// RÉELLEMENT envoyé à un faux client HTTP (aucun réseau, aucune clé réelle).
    /// </summary>
    public class PrintumoCanvasEdgeTests
    {
        private sealed class Capture : HttpMessageHandler
        {
            public List<string> Bodies { get; } = new();
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Bodies.Add(request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct));
                return new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("{\"api_image_order_id\":731}") };
            }
        }

        private static (PrintumoFulfillmentProvider Provider, Capture Http) Make(string? style, string? color)
        {
            var options = new FulfillmentOptions
            {
                Printumo = new PrintumoOptions
                {
                    ApiKey = "factice",   // clé factice (aucun appel réel)
                    CanvasEdge = new PrintumoCanvasEdge { Style = style, Color = color },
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

        private static FulfillmentOrderRequest Order(params PrintSpec[] specs) => new("MA-2026-0001",
            new FulfillmentAddress("Camille", "Test", "client@exemple.test", "1 rue", null, "75001", "Paris", "FR"),
            specs.Select(s => new FulfillmentItem(s, "https://api.test/api/print-files/signe/7-M", 1)).ToList());

        private static readonly PrintSpec Canvas = new("toile", "65x50", "aucun");
        private static readonly PrintSpec Paper = new("papier", "40x30", "noir");

        [Fact]
        public async Task Toile_porte_le_bord_uni_et_sa_couleur_papier_ne_le_porte_pas()
        {
            var (provider, http) = Make("solid_color", "#f8f5ef");
            await provider.SubmitAsync(Order(Canvas, Paper));

            using var doc = JsonDocument.Parse(http.Bodies.Single());
            var lines = doc.RootElement.GetProperty("line_items");
            var wrap = lines[0].GetProperty("canvas_wrapping");
            Assert.Equal("solid_color", wrap.GetProperty("wrap_type").GetString());
            Assert.Equal("#F8F5EF", wrap.GetProperty("wrap_color").GetString());
            Assert.False(lines[1].TryGetProperty("canvas_wrapping", out _));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task Couleur_unie_sans_couleur_aucun_envoi(string? color)
        {
            var (provider, http) = Make("solid_color", color);
            var ex = await Assert.ThrowsAsync<FulfillmentException>(() => provider.SubmitAsync(Order(Canvas)));
            Assert.Equal(PrintumoFulfillmentProvider.CanvasEdgeColorMissing, ex.Message);
            Assert.Empty(http.Bodies);
        }

        [Fact]
        public async Task Couleur_invalide_aucun_envoi()
        {
            var (provider, http) = Make("solid_color", "beige");
            await Assert.ThrowsAsync<FulfillmentException>(() => provider.SubmitAsync(Order(Canvas)));
            Assert.Empty(http.Bodies);
        }

        [Fact]
        public async Task Papier_seul_sans_couleur_part_normalement()
        {
            var (provider, http) = Make("solid_color", null);
            await provider.SubmitAsync(Order(Paper));
            Assert.DoesNotContain("canvas_wrapping", http.Bodies.Single());
        }

        [Fact]
        public async Task Sans_reglage_rien_ne_change()
        {
            var (provider, http) = Make(null, null);
            await provider.SubmitAsync(Order(Canvas));
            Assert.DoesNotContain("canvas_wrapping", http.Bodies.Single());
        }
    }
}
