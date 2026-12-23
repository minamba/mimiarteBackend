using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Pricing;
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
        // Grille publique Printumo COMPLÈTE (toile non encadrée, 23/12/2026), partagée avec les tests du domaine.
        private static readonly string Canvas = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Orders", "Fixtures", "printumo-port-canvas-false-20261223.csv"));
        private const string Ch100x80 = "5:4,100 x 80 cm / 40 x 32″,Switzerland,,€39.90";
        private const string Us100x80 = "5:4,100 x 80 cm / 40 x 32″,United States,,€33.45";

        private sealed class Kit
        {
            public FakeShippingRateRepository Repo { get; init; } = new();
            public Mock<IPrintumoShippingSource> Source { get; } = new();
            public Mock<ITelegramNotifier> Telegram { get; } = new();
            public ShippingRateService Service { get; }
            public string CanvasCsv { get; set; } = Canvas;

            public Kit(FakeShippingRateRepository? repo = null, decimal? vatRate = null)
            {
                if (repo != null) Repo = repo;
                Source.Setup(s => s.DownloadAsync(It.IsAny<CancellationToken>()))
                    .ReturnsAsync(() => new[] { new PrintumoShippingFile("toile", false, CanvasCsv) });
                var orders = Mock.Of<IOptionsMonitor<OrderOptions>>(o => o.CurrentValue == new OrderOptions());
                var fulfillment = Mock.Of<IOptionsMonitor<FulfillmentOptions>>(o => o.CurrentValue == new FulfillmentOptions());
                var tg = Mock.Of<IOptionsMonitor<TelegramOptions>>(o => o.CurrentValue == new TelegramOptions { SiteUrl = "https://site.test" });
                PricingSettingsProvider? pricing = null;
                if (vatRate is decimal v)   // réglages de prix réels du site (Pricing:VatRate), statut fiscal non enregistré
                    pricing = new PricingSettingsProvider(Mock.Of<IOptionsSnapshot<PricingOptions>>(o => o.Value == new PricingOptions { VatRate = v }),
                        Mock.Of<IFiscalProfileRepository>());
                Service = new ShippingRateService(Repo, Source.Object, orders, fulfillment, NullLogger<ShippingRateService>.Instance,
                    new TeamNotifications(Telegram.Object, tg), pricing: pricing);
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

        // TVA sur les frais de port (Min's, 23/12 16:54) : taux lu dans les réglages de prix, appliqué au chargement, à la
        // saisie et à la règle « toutes les lignes hors UE » ; l'UE reste offerte.
        [Fact]
        public async Task TVA_du_port_lue_dans_les_reglages_de_prix()
        {
            var kit = new Kit(vatRate: 0.10m);
            Assert.Equal(0.10m, await kit.Service.VatRateAsync());
            var preview = await kit.Service.PreviewAsync("mins");
            await kit.Service.ApplyPreviewAsync(preview.Run!.Id, "mins");
            Assert.Equal(1500, kit.Repo.Rates.Single(x => x.Country == "CH" && x.Tier == "toile-65x50").PriceCents);   // 10,99 × 1,2 × 1,1 = 14,51 → 15 €
            Assert.Equal(0, kit.Repo.Rates.Single(x => x.Country == "FR" && x.Tier == "toile-65x50").PriceCents);
            await kit.Service.ApplyNonEuRuleAsync(new ShippingRateUpdate { RuleKind = ShippingRuleKinds.MargeEuros, RuleValue = 2, RoundCents = 0 }, "mins");
            Assert.Equal(1429, kit.Repo.Rates.Single(x => x.Country == "CH" && x.Tier == "toile-65x50").PriceCents);   // (10,99 + 2) × 1,1 = 14,289
            var (rate, _) = await kit.Service.UpdateAsync("CH", "toile-65x50", new ShippingRateUpdate { PriceCents = 2200 }, "mins");
            Assert.Equal(2200, rate!.PriceCents);                                                                      // saisie TTC gardée
            Assert.Equal(9.01m, rate.RuleValue);                                                                       // 22 ÷ 1,1 − 10,99
            Assert.Equal(ShippingDefaults.StandardVatRate, await new Kit().Service.VatRateAsync());                     // sans réglages : 20 %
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
            kit.CanvasCsv = Replace1(Replace1(Canvas, Ch100x80, "5:4,100 x 80 cm / 40 x 32″,Switzerland,,€41.90"), Us100x80, "5:4,100 x 80 cm / 40 x 32″,United States,,€42.00");
            var r = await kit.Service.RunAutomaticAsync(DateTime.UtcNow);
            Assert.True(r.Success);
            Assert.Equal(6100, kit.Repo.Rates.Single(x => x.Country == "CH" && x.Tier == "toile-100x80").PriceCents);   // 41,90 × 1,2 × 1,2 (TVA) = 60,34 → 61 €
            var us = kit.Repo.Rates.Single(x => x.Country == "US" && x.Tier == "toile-100x80");
            Assert.Equal(4900, us.PriceCents);   // inchangé : 33,45 × 1,2 × 1,2 (TVA) → 49 €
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
            kit.CanvasCsv = Replace1(Canvas, Ch100x80, "5:4,100 x 80 cm / 40 x 32″,Switzerland,,€41.90");
            var r = await kit.Service.RunAutomaticAsync(DateTime.UtcNow);
            Assert.True(r.Success);
            Assert.Equal(4190, kit.Repo.Rates.Single(x => x.Country == "CH" && x.Tier == "toile-100x80").CostCents);
        }

        [Fact]
        public async Task Saisie_admin_validee_et_historisee()
        {
            var kit = await Loaded();
            var (_, error) = await kit.Service.UpdateAsync("CH", "toile-40x30", new ShippingRateUpdate { PriceCents = -100 }, "mins");
            Assert.NotNull(error);
            var (rate, ok) = await kit.Service.UpdateAsync("ch", "toile-40x30", new ShippingRateUpdate { PriceCents = 1490, MinDays = 4, MaxDays = 9 }, "mins");
            Assert.Null(ok);
            Assert.Equal(1490, rate!.PriceCents);
            Assert.Contains(kit.Repo.Changes, c => c.Field == "prix client" && c.OldValue == "16,00 €" && c.NewValue == "14,90 €" && c.Actor == "mins");
        }

        [Fact]
        public async Task Tarif_modifie_dans_l_admin_visible_au_panier_et_dans_la_grille()
        {
            var kit = new PaymentTestKit();
            var admin = await Loaded(kit.ShippingRates);
            await admin.Service.UpdateAsync("CH", "toile-40x30", new ShippingRateUpdate { PriceCents = 1490 }, "mins");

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
            var toile = ch.GetProperty("tiers").EnumerateArray().Single(t => t.GetProperty("tier").GetString() == "toile");
            Assert.Contains(toile.GetProperty("sizes").EnumerateArray(), t => t.GetProperty("tier").GetString() == "toile-40x30" && t.GetProperty("price").GetDecimal() == 14.90m);
            Assert.Equal(14.90m, toile.GetProperty("price").GetDecimal());     // plus petit prix toile vers CH : le 40 × 30 saisi (20 × 20 : 10,99 × 1,44 → 16 €)
            Assert.True(toile.GetProperty("priceMax").GetDecimal() > 14.90m);   // jusqu'au plus grand format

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

        private static string Replace1(string text, string oldValue, string newValue)
        {
            Assert.Equal(1, text.Split(oldValue).Length - 1);   // une seule ligne visée
            return text.Replace(oldValue, newValue);
        }

        // Correction Omar : table vide (juste après la MEP) = UE et Monaco seulement, aucun forfait hors UE.
        [Theory]
        [InlineData("CH", "8001", "Zürich")]
        [InlineData("US", "10001", "New York")]
        [InlineData("GB", "SW1A 1AA", "London")]
        public async Task Table_vide_hors_UE_refuse_au_panier_et_a_la_commande(string country, string postal, string city)
        {
            var kit = new PaymentTestKit();
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Country = country,
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            }));
            Assert.False(quote.GetProperty("shippingAvailable").GetBoolean());
            Assert.Equal(0m, quote.GetProperty("shipping").GetDecimal());
            var countries = quote.GetProperty("shippingCountries").EnumerateArray().Select(c => c.GetString()).ToList();
            Assert.DoesNotContain(country, countries);
            Assert.Contains("DE", countries);
            Assert.Contains("MC", countries);
            var grid = JsonSerializer.SerializeToElement(await kit.Checkout.ShippingGridAsync());
            Assert.DoesNotContain(grid.EnumerateArray(), c => c.GetProperty("country").GetString() == country);

            var request = PaymentTestKit.Request();
            request.Country = country; request.PostalCode = postal; request.City = city;
            var result = await kit.Checkout.CreateAsync(request, null);
            Assert.Equal(OperationStatus.Invalid, result.Status);
        }

        [Fact]
        public async Task Apres_chargement_applique_le_pays_hors_UE_s_ouvre_au_cout_par_taille()
        {
            var kit = new PaymentTestKit();
            await Loaded(kit.ShippingRates);
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Country = "US",
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            }));
            Assert.True(quote.GetProperty("shippingAvailable").GetBoolean());
            Assert.Equal(23m, quote.GetProperty("shipping").GetDecimal());     // 15,92 × 1,2 × 1,2 (TVA) = 22,92 → 23 €
            Assert.Contains("US", quote.GetProperty("shippingCountries").EnumerateArray().Select(c => c.GetString()));
        }

        [Fact]
        public async Task Regle_hors_UE_modifiable_dans_l_admin_pour_toutes_les_lignes()
        {
            var kit = await Loaded();
            Assert.Equal(ShippingDefaults.Standard, kit.Service.NonEuDefault());
            var (_, refused) = await kit.Service.ApplyNonEuRuleAsync(new ShippingRateUpdate { RuleKind = ShippingRuleKinds.Offerte }, "mins");
            Assert.NotNull(refused);
            var (count, error) = await kit.Service.ApplyNonEuRuleAsync(new ShippingRateUpdate { RuleKind = ShippingRuleKinds.MargeEuros, RuleValue = 2, RoundCents = 0 }, "mins");
            Assert.Null(error);
            Assert.True(count > 0);
            Assert.Equal(1559, kit.Repo.Rates.Single(x => x.Country == "CH" && x.Tier == "toile-40x30").PriceCents);   // (10,99 + 2) × 1,20 (TVA)
            Assert.Equal(0, kit.Repo.Rates.Single(x => x.Country == "FR" && x.Tier == "toile-40x30").PriceCents);      // UE intacte
            Assert.Contains(kit.Repo.Changes, c => c.Country == "CH" && c.Field == "règle" && c.Actor == "mins");
        }

        [Theory]
        [InlineData("https://printumo.com/shipping/download?id=canvas", true)]
        [InlineData("https://PRINTUMO.com/shipping/download", true)]
        [InlineData("http://printumo.com/shipping/download", false)]
        [InlineData("https://printumo.com.evil.test/shipping", false)]
        [InlineData("https://evil.test/?u=https://printumo.com/", false)]
        [InlineData("https://user@printumo.com/shipping", false)]
        [InlineData("https://printumo.com:8443/shipping", false)]
        [InlineData("", false)]
        public void Adresse_de_grille_limitee_a_printumo(string url, bool ok)
            => Assert.Equal(ok, PrintumoShippingSource.IsAllowedUrl(url));

        private sealed class BigHandler : HttpMessageHandler
        {
            public int Calls;
            public long Size = PrintumoShippingSource.MaxResponseBytes + 1;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Calls++;
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Size]) });
            }
        }

        [Fact]
        public async Task Reponse_trop_grosse_ou_adresse_refusee_erreur_sans_lecture()
        {
            var handler = new BigHandler();
            var opts = Mock.Of<IOptionsMonitor<ShippingRateOptions>>(o => o.CurrentValue == new ShippingRateOptions());
            var source = new PrintumoShippingSource(new HttpClient(handler), opts);
            await Assert.ThrowsAsync<HttpRequestException>(() => source.DownloadAsync());      // > 5 Mo
            handler.Size = 1000;
            Assert.Equal(4, (await source.DownloadAsync()).Count);                               // ≤ 5 Mo : lu

            var evil = Mock.Of<IOptionsMonitor<ShippingRateOptions>>(o => o.CurrentValue == new ShippingRateOptions
            {
                Sources = new() { new ShippingCsvSource { Support = "toile", Url = "https://evil.test/port.csv" } },
            });
            handler.Calls = 0;
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new PrintumoShippingSource(new HttpClient(handler), evil).DownloadAsync());
            Assert.Contains("refusée", ex.Message);
            Assert.Equal(0, handler.Calls);                                                     // aucune requête envoyée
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
