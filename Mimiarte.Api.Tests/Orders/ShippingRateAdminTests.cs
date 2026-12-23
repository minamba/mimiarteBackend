using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Services.Notifications;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Telegram;
using Moq;

namespace Mimiarte.Api.Tests.Orders
{
    /// <summary>Dépôt en mémoire des tarifs de livraison (tests).</summary>
    public class FakeShippingRateRepository : IShippingRateRepository
    {
        public List<ShippingRate> Rates { get; } = new();
        public List<ShippingRateChange> Changes { get; } = new();
        public List<ShippingImportRun> Runs { get; } = new();

        public Task<IReadOnlyList<ShippingRate>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ShippingRate>>(Rates.Select(r => r.Clone()).ToList());

        public Task SaveAsync(IReadOnlyList<ShippingRate> rates, IReadOnlyList<ShippingRateChange> changes, CancellationToken ct = default)
        {
            foreach (var r in rates)
            {
                Rates.RemoveAll(x => x.Country == r.Country && x.Tier == r.Tier);
                Rates.Add(r.Clone());
            }
            Changes.AddRange(changes);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ShippingRateChange>> ListChangesAsync(int max, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ShippingRateChange>>(Changes.AsEnumerable().Reverse().Take(max).ToList());

        public Task<ShippingImportRun> AddImportAsync(ShippingImportRun run, CancellationToken ct = default)
        {
            run.Id = Runs.Count + 1;
            Runs.Add(run);
            return Task.FromResult(run);
        }

        public Task<ShippingImportRun?> GetImportAsync(int id, CancellationToken ct = default) => Task.FromResult(Runs.FirstOrDefault(r => r.Id == id));
        public Task UpdateImportAsync(ShippingImportRun run, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<ShippingImportRun>> ListImportsAsync(int max, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ShippingImportRun>>(Runs.AsEnumerable().Reverse().Take(max).ToList());
    }

    /// <summary>Admin « Livraison » : bouton Printumo (aperçu puis Appliquer), passage hebdomadaire, Telegram simulé, panier et grille.</summary>
    public class ShippingRateAdminTests
    {
        // Extrait réel de la grille publique Printumo (toile, 23/12/2026), identique à celui des tests du domaine.
        private const string Canvas = """
Aspect ratio,Size,Destination,Area,First item (EUR),Each additional item (EUR),Note
4:3,40 x 30 cm / 16 x 12″,European Union,,€8.00,€2.67,
4:3,40 x 30 cm / 16 x 12″,Switzerland,,€10.99,€3.66,
4:3,40 x 30 cm / 16 x 12″,United States,,€15.92,€5.31,
4:3,40 x 30 cm / 16 x 12″,Canada,Toronto Area,€18.50,€6.17,
4:3,40 x 30 cm / 16 x 12″,Canada,Rest of Canada,€24.00,€8.00,
4:3,40 x 30 cm / 16 x 12″,Hong Kong,,€101.00,€33.67,
3:2,90 x 60 cm / 36 x 24″,European Union,,€39.99,€13.33,
3:2,90 x 60 cm / 36 x 24″,Switzerland,,€39.90,€13.30,
3:2,90 x 60 cm / 36 x 24″,United States,,€33.45,€11.15,
3:2,90 x 60 cm / 36 x 24″,Canada,Rest of Canada,€71.00,€23.67,
""";

        private sealed class Kit
        {
            public FakeShippingRateRepository Repo { get; init; } = new();
            public Mock<IPrintumoShippingSource> Source { get; } = new();
            public Mock<ITelegramNotifier> Telegram { get; } = new();
            public ShippingRateService Service { get; }
            public string CanvasCsv { get; set; } = Canvas;

            public Kit(FakeShippingRateRepository? repo = null)
            {
                if (repo != null) Repo = repo;
                Source.Setup(s => s.DownloadAsync(It.IsAny<CancellationToken>()))
                    .ReturnsAsync(() => new[] { new PrintumoShippingFile("toile", false, CanvasCsv) });
                var orders = Mock.Of<IOptionsMonitor<OrderOptions>>(o => o.CurrentValue == new OrderOptions());
                var fulfillment = Mock.Of<IOptionsMonitor<FulfillmentOptions>>(o => o.CurrentValue == new FulfillmentOptions());
                var tg = Mock.Of<IOptionsMonitor<TelegramOptions>>(o => o.CurrentValue == new TelegramOptions { SiteUrl = "https://site.test" });
                Service = new ShippingRateService(Repo, Source.Object, orders, fulfillment, NullLogger<ShippingRateService>.Instance,
                    new TeamNotifications(Telegram.Object, tg));
            }

            public List<string> Sent() => Telegram.Invocations.Where(i => (string)i.Arguments[0] == TelegramChannels.Alerts).Select(i => (string)i.Arguments[1]).ToList();
        }

        private static async Task<Kit> Loaded(FakeShippingRateRepository? repo = null)
        {
            var kit = new Kit(repo);
            var preview = await kit.Service.PreviewAsync("mins");
            Assert.True(preview.Success);
            Assert.Empty(kit.Repo.Rates);                                   // aperçu : rien appliqué
            var applied = await kit.Service.ApplyPreviewAsync(preview.Run!.Id, "mins");
            Assert.True(applied.Success);
            kit.Telegram.Invocations.Clear();
            return kit;
        }

        [Fact]
        public async Task Bouton_apercu_puis_appliquer_historique_et_alerte()
        {
            var kit = new Kit();
            var preview = await kit.Service.PreviewAsync("mins");
            Assert.All(preview.Plan, l => Assert.Equal(ShippingChangeKind.New, l.Kind));
            Assert.Empty(kit.Sent());                                        // aperçu : pas de message
            var applied = await kit.Service.ApplyPreviewAsync(preview.Run!.Id, "mins");
            Assert.NotEmpty(kit.Repo.Rates);
            Assert.All(kit.Repo.Changes, c => Assert.Equal("mins", c.Actor));
            Assert.Single(kit.Sent());
            Assert.False((await kit.Service.ApplyPreviewAsync(preview.Run!.Id, "mins")).Success);   // pas deux fois
        }

        [Fact]
        public async Task Auto_sans_changement_aucun_message()
        {
            var kit = await Loaded();
            var r = await kit.Service.RunAutomaticAsync(DateTime.UtcNow);
            Assert.True(r.Success);
            Assert.Empty(kit.Sent());
        }

        [Fact]
        public async Task Auto_petite_hausse_appliquee_grosse_retenue_message_Alerts()
        {
            var kit = await Loaded();
            kit.CanvasCsv = Canvas.Replace("Switzerland,,€39.90", "Switzerland,,€41.90").Replace("United States,,€33.45", "United States,,€42.00");
            var r = await kit.Service.RunAutomaticAsync(DateTime.UtcNow);
            Assert.True(r.Success);
            Assert.Equal(4200, kit.Repo.Rates.Single(x => x.Country == "CH" && x.Tier == ShippingTiers.ToileL).PriceCents);
            var us = kit.Repo.Rates.Single(x => x.Country == "US" && x.Tier == ShippingTiers.ToileL);
            Assert.Equal(3400, us.PriceCents);
            Assert.NotNull(us.PendingReason);
            var msg = Assert.Single(kit.Sent());
            Assert.Contains("1 ligne appliquée", msg);
            Assert.Contains("1 à valider", msg);
        }

        [Fact]
        public async Task Auto_format_casse_rien_modifie_message_erreur()
        {
            var kit = await Loaded();
            var before = JsonSerializer.Serialize(kit.Repo.Rates.OrderBy(x => x.Country).ThenBy(x => x.Tier));
            kit.CanvasCsv = "Size;Destination;Price\n40 x 30;France;8";
            var r = await kit.Service.RunAutomaticAsync(DateTime.UtcNow);
            Assert.False(r.Success);
            Assert.Equal(before, JsonSerializer.Serialize(kit.Repo.Rates.OrderBy(x => x.Country).ThenBy(x => x.Tier)));
            Assert.Contains("aucun prix modifié", Assert.Single(kit.Sent()));
        }

        [Fact]
        public async Task Telechargement_en_echec_message_clair_rien_modifie()
        {
            var kit = await Loaded();
            var count = kit.Repo.Changes.Count;
            kit.Source.Setup(s => s.DownloadAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("503"));
            var r = await kit.Service.PreviewAsync("mins");
            Assert.False(r.Success);
            Assert.Contains("Téléchargement", r.Error);
            Assert.Equal(count, kit.Repo.Changes.Count);
        }

        [Fact]
        public async Task Echec_d_envoi_Telegram_n_empeche_pas_la_mise_a_jour()
        {
            var kit = await Loaded();
            kit.Telegram.Setup(t => t.Notify(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<TimeSpan?>())).Throws(new InvalidOperationException("réseau"));
            kit.CanvasCsv = Canvas.Replace("Switzerland,,€39.90", "Switzerland,,€41.90");
            var r = await kit.Service.RunAutomaticAsync(DateTime.UtcNow);
            Assert.True(r.Success);
            Assert.Equal(4190, kit.Repo.Rates.Single(x => x.Country == "CH" && x.Tier == ShippingTiers.ToileL).CostCents);
        }

        [Fact]
        public async Task Saisie_admin_validee_et_historisee()
        {
            var kit = await Loaded();
            var (_, error) = await kit.Service.UpdateAsync("CH", ShippingTiers.ToileS, new ShippingRateUpdate { PriceCents = -100 }, "mins");
            Assert.NotNull(error);
            var (rate, ok) = await kit.Service.UpdateAsync("ch", ShippingTiers.ToileS, new ShippingRateUpdate { PriceCents = 1490, MinDays = 4, MaxDays = 9 }, "mins");
            Assert.Null(ok);
            Assert.Equal(1490, rate!.PriceCents);
            Assert.Contains(kit.Repo.Changes, c => c.Field == "prix client" && c.OldValue == "11,00 €" && c.NewValue == "14,90 €" && c.Actor == "mins");
        }

        [Fact]
        public async Task Tarif_modifie_dans_l_admin_visible_au_panier_et_dans_la_grille()
        {
            var kit = new PaymentTestKit();
            var admin = await Loaded(kit.ShippingRates);
            await admin.Service.UpdateAsync("CH", ShippingTiers.ToileS, new ShippingRateUpdate { PriceCents = 1490 }, "mins");

            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Country = "CH",
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            }));
            Assert.Equal(14.90m, quote.GetProperty("shipping").GetDecimal());
            Assert.NotEqual(JsonValueKind.Null, quote.GetProperty("dutiesNotice").ValueKind);

            var grid = JsonSerializer.SerializeToElement(await kit.Checkout.ShippingGridAsync());
            Assert.Equal("FR", grid[0].GetProperty("country").GetString());                 // France en tête
            Assert.True(grid[0].GetProperty("free").GetBoolean());
            var ch = grid.EnumerateArray().Single(c => c.GetProperty("country").GetString() == "CH");
            Assert.Contains(ch.GetProperty("tiers").EnumerateArray(), t => t.GetProperty("price").GetDecimal() == 14.90m);

            // Commande : même frais envoyés à Stripe
            var request = PaymentTestKit.Request();
            request.Country = "CH"; request.PostalCode = "8001"; request.City = "Zürich";
            Order? sent = null;
            kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .Callback((Order o, string _, string _, string? _, IReadOnlyDictionary<int, string>? _, CancellationToken _) => sent = o)
                .ReturnsAsync(new PaymentSession("cs_test_1", "https://checkout.stripe.test/cs_test_1"));
            await kit.Checkout.CreateAsync(request, null);
            Assert.Equal(1490, sent!.ShippingCents);
        }

        [Fact]
        public async Task Toile_vers_Monaco_refusee_au_panier_et_a_la_commande()
        {
            var kit = new PaymentTestKit();   // sans tarifs enregistrés : zones de la configuration
            var request = PaymentTestKit.Request();
            request.Country = "MC"; request.PostalCode = "98000"; request.City = "Monaco";
            var result = await kit.Checkout.CreateAsync(request, null);
            Assert.Equal(OperationStatus.Invalid, result.Status);
            Assert.Contains("Monaco", result.Message);
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Country = "MC",
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            }));
            Assert.False(quote.GetProperty("shippingAvailable").GetBoolean());
        }
    }
}
