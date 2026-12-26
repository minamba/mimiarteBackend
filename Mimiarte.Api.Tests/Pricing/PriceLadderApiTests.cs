using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Builders.impl;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.Pricing;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Api.Tests.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Promotions;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Security;
using Moq;

namespace Mimiarte.Api.Tests.Pricing
{
    /// <summary>
    /// Grille de prix par format (R064, R065, Min's 24/12/2026) dans l'API : VRAIS OfferCalculator, OrderPricer, CheckoutService,
    /// contrôleurs et PriceLadderService ; base, Stripe et Telegram en doublures (aucun appel réel).
    /// </summary>
    public class PriceLadderApiTests
    {
        // ------------------------------------------------------------------ banc

        private sealed class FakeLadder : IPriceLadderRepository
        {
            public List<PriceLadderEntry> Rows { get; set; } = PriceLadderSeed.Entries(new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc));
            public List<PriceLadderChange> History { get; } = new();
            public bool Broken { get; set; }
            public int Saves { get; private set; }

            public Task<List<PriceLadderEntry>> AllAsync(CancellationToken ct = default)
                => Broken ? throw new InvalidOperationException("base illisible") : Task.FromResult(Rows.Select(Copy).ToList());

            public Task SaveAsync(IReadOnlyList<PriceLadderEntry> changed, IReadOnlyList<PriceLadderEntry> added, IReadOnlyList<PriceLadderChange> history, CancellationToken ct = default)
            {
                Saves++;
                foreach (var c in changed) Rows.Single(r => r.Id == c.Id).Price = c.Price;
                Rows.AddRange(added);
                History.AddRange(history);
                return Task.CompletedTask;
            }

            public Task<List<PriceLadderChange>> HistoryAsync(int take, CancellationToken ct = default) => Task.FromResult(History.Take(take).ToList());

            private static PriceLadderEntry Copy(PriceLadderEntry e) => new()
            {
                Id = e.Id, Ratio = e.Ratio, Support = e.Support, Finish = e.Finish, Size = e.Size, WidthCm = e.WidthCm, HeightCm = e.HeightCm,
                Price = e.Price, UpdatedAt = e.UpdatedAt, UpdatedBy = e.UpdatedBy,
            };
        }

        private sealed class Bench
        {
            public FakeLadder Ladder { get; } = new();
            /// <summary>Copie en mémoire de la grille (singleton dans l'API) et le dépôt qui l'utilise, comme Program.cs.</summary>
            public PriceLadderCache Cache { get; } = new();
            public IPriceLadderRepository Repo => new CachedPriceLadderRepository(Ladder, Cache);
            /// <summary>Un coût par (support, format, encadré) de l'échelle : 10 € + 5 € de port.</summary>
            public List<PrintCost> Costs { get; } = PriceLadderSeedData.Rows
                .Select(r => (r.Support, r.Size, Framed: r.Finish != PriceLadderFinishes.CanvasBare)).Distinct()
                .Select(k => new PrintCost { Provider = "printumo", Support = k.Support, Size = k.Size, Framed = k.Framed, CostCents = 1000, ShippingCents = 500 }).ToList();
            public PricingOptions Options { get; } = new() { VatFranchise = true, SocialContributionRate = 0.123m };
            public Mock<IPriceLadderAlerts> Alerts { get; } = new();
            public Mock<IPriceHistoryRecorder> Recorder { get; } = new();

            public PricingSettingsProvider Settings()
            {
                var snapshot = new Mock<IOptionsSnapshot<PricingOptions>>();
                snapshot.SetupGet(o => o.Value).Returns(Options);
                return new PricingSettingsProvider(snapshot.Object, new Mock<IFiscalProfileRepository>().Object);
            }

            private static IOptionsSnapshot<FulfillmentOptions> Fulfillment()
            {
                var o = new Mock<IOptionsSnapshot<FulfillmentOptions>>();
                o.SetupGet(x => x.Value).Returns(new FulfillmentOptions { Provider = "printumo" });
                return o.Object;
            }

            private IPricingService Pricing()
            {
                var p = new Mock<IPricingService>();
                p.Setup(x => x.GetCostsAsync("printumo")).ReturnsAsync(() => Costs);
                return p.Object;
            }

            public OfferCalculator Offers() => new(Pricing(), new Mock<IFulfillmentProviderResolver>().Object, Fulfillment(), Settings(),
                Repo, NullLogger<OfferCalculator>.Instance);

            public PriceLadderCosts LadderCosts() => new(Pricing(), Fulfillment(), Settings());
            public MarginFees Fees => PriceLadderFees.From(Options);
            public PriceLadderService Service() => new(Repo, LadderCosts(), Alerts.Object, Fees);
            public PriceLadderCostSync Sync() => new(Service(), Recorder.Object, NullLogger<PriceLadderCostSync>.Instance);

            public (PaymentTestKit Kit, CheckoutController Controller) Checkout(Artwork artwork, IPromoCodeStore? codes = null)
            {
                var artworks = new Mock<IArtworkService>();
                artworks.Setup(a => a.GetArtworkByIdAsync(artwork.Id)).ReturnsAsync(artwork);
                var pricer = new OrderPricer(artworks.Object, Offers(), Settings());
                var kit = new PaymentTestKit(codes);
                kit.Pricer.Setup(p => p.PriceAsync(It.IsAny<IReadOnlyList<CheckoutLine>>()))
                    .Returns((IReadOnlyList<CheckoutLine> l) => pricer.PriceAsync(l));
                return (kit, new CheckoutController(kit.Checkout, NullLogger<CheckoutController>.Instance)
                { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } });
            }

            public AdminPriceLadderController Admin(bool? superAdmin)
            {
                var access = new Mock<IAdminAccessReader>();
                access.Setup(a => a.GetProfileAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(superAdmin is { } s ? AccessProfile.Create("u1", "x@test", s, 1, "Rôle", SystemRoles.Admin, null) : null);
                return new AdminPriceLadderController(Service(), Repo, LadderCosts(), Fees, access.Object)
                { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            }
        }

        // Grand fichier : aucun format écarté par la résolution.
        private static Artwork Art(int w, int h) => new()
        {
            Id = 7, Slug = "essai", Title = "Essai", Price = 139m, IsPublished = true,
            ImageWidth = w, ImageHeight = h, PrintWidth = w * 4, PrintHeight = h * 4,
        };

        private static List<CheckoutLineRequest> Line(string size, string frame = "aucun") => new()
        { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = size, Frame = frame, Quantity = 1 } };

        private static CheckoutRequest Order(string size, string frame = "aucun")
        {
            var r = PaymentTestKit.Request();
            r.Lines = Line(size, frame);
            return r;
        }

        // ------------------------------------------------------------------ offre publique

        [Theory]
        [InlineData(3000, 3000, "1:1")]
        [InlineData(3000, 4000, "3:4")]
        [InlineData(4000, 2000, "2:1")]
        public async Task Offre_publique_chaque_combinaison_au_prix_de_la_grille(int w, int h, string ratio)
        {
            var bench = new Bench();
            var artwork = Art(w, h);
            artwork.Price = 777m;
            var offer = (await bench.Offers().LoadAsync()).Build(artwork);
            var expected = bench.Ladder.Rows.Where(r => r.Ratio == ratio).ToList();
            foreach (var row in expected)
            {
                var sold = offer.Prices.Where(p => p.Size == row.Size && p.Mat == null && PriceLadderFinishes.Of(p.Support, p.Frame) == row.Finish).ToList();
                Assert.NotEmpty(sold);
                Assert.All(sold, p => Assert.Equal(row.Price, p.Price));
            }
            Assert.All(offer.Prices, p => Assert.NotNull(PriceLadderLookup.Find(expected, ratio, p.Support, p.Frame, p.Size)));
            Assert.Equal(expected.Min(r => r.Price), offer.FromPrice);
            Assert.Contains(offer.Prices, p => p == offer.Reference);
            Assert.NotEqual(777m, offer.Reference!.Price);   // la grille remplace aussi le prix de base saisi
        }

        // ------------------------------------------------------------------ devis, commande, Stripe

        [Fact]
        public async Task Devis_commande_et_montant_Stripe_au_prix_de_la_grille()
        {
            var bench = new Bench();
            var price = bench.Ladder.Rows.Single(r => r.Ratio == "1:1" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "70x70").Price;
            var (kit, controller) = bench.Checkout(Art(3000, 3000));

            var quote = Assert.IsType<OkObjectResult>(await controller.Quote(new CartQuoteRequest { Lines = Line("70x70") }));
            Assert.Equal(price, JsonSerializer.SerializeToElement(quote.Value).GetProperty("subtotal").GetDecimal());

            Order? sent = null;
            kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .Callback((Order o, string _, string _, string? _, IReadOnlyDictionary<int, string>? _, CancellationToken _) => sent = o)
                .ReturnsAsync(new PaymentSession("cs_1", "https://checkout.stripe.test/cs_1"));
            Assert.IsType<OkObjectResult>(await controller.Create(Order("70x70")));
            Assert.Equal(price * 100L, sent!.Items.Single().UnitPriceCents);
            Assert.Equal(price * 100L, kit.Store.Values.Single().SubtotalCents);
        }

        [Theory]
        [InlineData(true)]    // lecture en échec
        [InlineData(false)]   // table vide
        public async Task Grille_illisible_503_sans_commande_ni_Stripe_mais_la_fiche_s_affiche(bool broken)
        {
            var bench = new Bench();
            if (broken) bench.Ladder.Broken = true; else bench.Ladder.Rows = new();
            var (kit, controller) = bench.Checkout(Art(3000, 3000));

            foreach (var response in new[] { await controller.Quote(new CartQuoteRequest { Lines = Line("70x70") }), await controller.Create(Order("70x70")) })
            {
                var refused = Assert.IsType<ObjectResult>(response);
                Assert.Equal(503, refused.StatusCode);
                Assert.Equal(PriceLadderUnavailableException.ClientMessage, JsonSerializer.SerializeToElement(refused.Value).GetProperty("message").GetString());
            }
            Assert.Empty(kit.Store);
            kit.Orders.Verify(o => o.CreateAsync(It.IsAny<Order>()), Times.Never);
            kit.Payments.Verify(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()), Times.Never);

            var context = await bench.Offers().LoadAsync();
            Assert.NotEmpty(context.Build(Art(3000, 3000)).Prices);
            Assert.Throws<PriceLadderUnavailableException>(() => context.BuildForOrder(Art(3000, 3000)));
        }

        // ------------------------------------------------------------------ code promo (R074 : la grille ne bloque jamais une promo)

        [Theory]
        [InlineData(DiscountKinds.Percent, 90, 3290)]    // 329 € − 90 %
        [InlineData(DiscountKinds.Amount, 5000, 0)]      // remise plus forte que le prix : tableau offert, jamais négatif
        public async Task Code_promo_sous_le_plancher_de_marge_devis_200_et_commande_au_prix_promo(string kind, int value, long expectedCents)
        {
            var bench = new Bench();
            bench.Costs.Single(c => c.Support == "toile" && c.Size == "70x70" && !c.Framed).CostCents = 9000;
            var row = bench.Ladder.Rows.Single(r => r.Ratio == "1:1" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "70x70");
            Assert.Equal(329, row.Price);
            var floor = MarginFloor.MinPrice(row, MarginFloor.PaidCost(95m, bench.Fees), bench.Fees);
            Assert.InRange(floor, expectedCents / 100m + 1, row.Price);   // le prix promo est bien SOUS le plancher de la grille

            var codes = new Mimiarte.Api.Tests.Promotions.MemoryPromoCodeStore();
            codes.Codes.Add(new PromoCode(1, "ESSAI74", null, kind, value, PromoCodeScopes.Site, Array.Empty<string>(), false, false, null, null, null, true));
            var (kit, controller) = bench.Checkout(Art(3000, 3000), codes);

            var quote = Assert.IsType<OkObjectResult>(await controller.Quote(new CartQuoteRequest { Lines = Line("70x70"), PromoCode = "ESSAI74" }));
            var json = JsonSerializer.SerializeToElement(quote.Value);
            Assert.True(json.GetProperty("promoCode").GetProperty("valid").GetBoolean());
            Assert.Equal(expectedCents / 100m, json.GetProperty("subtotal").GetDecimal());
            Assert.Equal(row.Price - expectedCents / 100m, json.GetProperty("promoCode").GetProperty("discount").GetDecimal());   // remise calculée SUR le prix de la grille

            Order? sent = null;
            kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .Callback((Order o, string _, string _, string? _, IReadOnlyDictionary<int, string>? _, CancellationToken _) => sent = o)
                .ReturnsAsync(new PaymentSession("cs_1", "https://checkout.stripe.test/cs_1"));
            var order = Order("70x70");
            order.PromoCode = "ESSAI74";
            Assert.IsType<OkObjectResult>(await controller.Create(order));
            var stored = kit.Store.Values.Single();
            Assert.Equal(expectedCents, stored.SubtotalCents);
            if (stored.TotalCents == 0)
            {
                // Commande gratuite (tableau offert, livraison offerte) : validée sans page de paiement Stripe.
                Assert.Null(sent);
                Assert.NotNull(stored.PaidAt);
            }
            else Assert.Equal(expectedCents, sent!.Items.Single().UnitPriceCents);
        }

        // ------------------------------------------------------------------ hors grille : plancher de marge

        [Fact]
        public async Task Hors_grille_plancher_50_ou_35_pour_cent_au_9_superieur()
        {
            var bench = new Bench();
            bench.Ladder.Rows.RemoveAll(r => r.Ratio == "1:1");           // grille lisible, sans les carrés
            foreach (var c in bench.Costs) c.CostCents = 20000;           // coût élevé : c'est le plancher qui fixe le prix
            var offer = (await bench.Offers().LoadAsync()).BuildForOrder(Art(3000, 3000));
            var fees = bench.Fees;
            decimal cost = MarginFloor.PaidCost(205m, fees);
            int Floor(decimal rate) => MarginFloor.MinPrice(cost, fees, rate);

            decimal Price(string support, string size) => offer.Prices.First(p => p.Support == support && p.Size == size && p != offer.Reference).Price;
            Assert.Equal(Floor(0.50m), Price("toile", "50x50"));
            Assert.Equal(Floor(0.35m), Price("toile", "70x70"));
            Assert.Equal(Floor(0.50m), Price("papier", "70x70"));
            Assert.All(offer.Prices.Where(p => p.Support == "toile"), p =>
            {
                Assert.Equal(9m, p.Price % 10);
                var large = FormatArea.Cm2(p.Support, p.Size) >= 4600m;
                Assert.True(MarginFloor.Rate(p.Price, cost, fees) >= (large ? 0.35m : 0.50m));
            });
        }

        [Fact]
        public void Toile_80x60_meme_tranche_au_moteur_et_a_la_grille()
        {
            var bench = new Bench();
            var row = bench.Ladder.Rows.First(r => r.Ratio == "3:4" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "80x60");
            Assert.InRange(row.AreaCm2, 4950m, 4970m);
            Assert.Equal(row.AreaCm2, FormatArea.Cm2("toile", "80x60"));
            Assert.Equal(MarginFloor.MinPrice(row, MarginFloor.PaidCost(100m, bench.Fees), bench.Fees),
                PricingEngine.FloorPrice("toile", "80x60", 10000, bench.Options, bench.Ladder.Rows));
            // Seuil relevé à 4 900 cm² : 80x60 (4 959 cm² réels, 4 800 au libellé) reste une grande toile.
            bench.Options.LargeCanvasMinAreaCm2 = 4900m;
            Assert.Equal(0.35m, bench.Fees.MinRateForFormat("toile", "80x60"));
        }

        // ------------------------------------------------------------------ démarrage

        private static IHost Host(string? key = null, string? value = null)
        {
            var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
            if (key != null) builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [key] = value });
            builder.Services.AddPricingOptions(builder.Configuration);   // la même ligne que Program.cs
            return builder.Build();
        }

        [Theory]
        [InlineData("Pricing:MinMarginRate", "0.40")]
        [InlineData("Pricing:LargeCanvasMinMarginRate", "0.34")]
        [InlineData("Pricing:LargeCanvasMinAreaCm2", "4599")]
        public async Task Reglage_hors_regle_l_api_ne_demarre_pas(string key, string value)
        {
            using var host = Host(key, value);
            await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        }

        [Theory]
        [InlineData(null, null, 4600)]
        [InlineData("Pricing:LargeCanvasMinAreaCm2", "4900", 4900)]
        public async Task Reglage_conforme_demarre(string? key, string? value, int area)
        {
            using var host = Host(key, value);
            await host.StartAsync();
            Assert.Equal(area, host.Services.GetRequiredService<IOptions<PricingOptions>>().Value.LargeCanvasMinAreaCm2);
            await host.StopAsync();
        }

        // ------------------------------------------------------------------ admin

        [Theory]
        [InlineData(false)]
        [InlineData(null)]
        public async Task Non_super_admin_403_sur_les_5_actions_rien_lu_ni_ecrit(bool? superAdmin)
        {
            var bench = new Bench();
            bench.Ladder.Broken = true;   // toute lecture ferait échouer le test
            var c = bench.Admin(superAdmin);
            foreach (var r in new[] { await c.Get(default), await c.Put(1, new(99), default), await c.Import("x", false), await c.Export(default), await c.History() })
                Assert.Equal(403, Assert.IsType<ObjectResult>(r).StatusCode);
            Assert.Equal(0, bench.Ladder.Saves);
            Assert.Equal(Roles.Admin, ((AuthorizeAttribute)Attribute.GetCustomAttribute(typeof(AdminPriceLadderController), typeof(AuthorizeAttribute))!).Roles);
            Assert.NotNull(Attribute.GetCustomAttribute(typeof(AdminPriceLadderController), typeof(RecordsPriceChangeAttribute)));
        }

        [Fact]
        public async Task Super_admin_prix_refuse_422_sans_ecriture_puis_prix_valide_200_et_historique()
        {
            var bench = new Bench();
            var row = bench.Ladder.Rows.Single(r => r.Ratio == "1:1" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "50x50");
            var c = bench.Admin(true);
            Assert.IsType<OkObjectResult>(await c.Get(default));

            Assert.IsType<UnprocessableEntityObjectResult>(await c.Put(row.Id, new(210), default));   // ne finit pas par 9
            Assert.Equal(0, bench.Ladder.Saves);

            Assert.IsType<OkObjectResult>(await c.Put(row.Id, new(219), default));
            Assert.Equal(219, bench.Ladder.Rows.Single(r => r.Id == row.Id).Price);
            var change = Assert.Single(bench.Ladder.History);
            Assert.Equal((209, 219, PriceLadderChangeReasons.Admin), (change.OldPrice, change.NewPrice, change.Reason));
        }

        // ------------------------------------------------------------------ import des coûts

        [Fact]
        public async Task Import_cout_en_hausse_releve_le_prix_alerte_une_fois_et_rejoue_sans_effet()
        {
            var bench = new Bench();
            bench.Costs.Single(c => c.Support == "toile" && c.Size == "50x50" && !c.Framed).CostCents = 9000;
            await bench.Sync().AfterImportAsync();

            var row = bench.Ladder.Rows.Single(r => r.Ratio == "1:1" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "50x50");
            Assert.Equal(MarginFloor.MinPrice(row, MarginFloor.PaidCost(95m, bench.Fees), bench.Fees), row.Price);
            Assert.True(row.Price > 209);
            Assert.Contains(bench.Ladder.History, h => h.Reason == PriceLadderChangeReasons.CostFloor && h.Actor == PriceLadderCostSync.Actor);

            var written = bench.Ladder.History.Count;
            await bench.Sync().AfterImportAsync();
            Assert.Equal(written, bench.Ladder.History.Count);
            bench.Alerts.Verify(a => a.SendAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
            bench.Recorder.Verify(r => r.RecordNowAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Import_grille_illisible_ne_casse_pas_l_import()
        {
            var bench = new Bench();
            bench.Ladder.Broken = true;
            await bench.Sync().AfterImportAsync();   // journalisé, aucune exception
            bench.Alerts.VerifyNoOtherCalls();
        }

        // ------------------------------------------------------------------ copie en mémoire (Min's, Telegram 24/12 12:43)

        private static async Task<decimal> QuoteSubtotal(CheckoutController controller, string size)
        {
            var quote = Assert.IsType<OkObjectResult>(await controller.Quote(new CartQuoteRequest { Lines = Line(size) }));
            return JsonSerializer.SerializeToElement(quote.Value).GetProperty("subtotal").GetDecimal();
        }

        [Fact]
        public async Task Base_en_panne_apres_une_lecture_devis_commande_et_Stripe_au_prix_de_la_grille_sans_503()
        {
            var bench = new Bench();
            var price = bench.Ladder.Rows.Single(r => r.Ratio == "1:1" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "70x70").Price;
            await bench.Offers().LoadAsync();   // une lecture réussie (première fiche vue)
            bench.Ladder.Broken = true;
            var (kit, controller) = bench.Checkout(Art(3000, 3000));

            Assert.Equal(price, await QuoteSubtotal(controller, "70x70"));
            Order? sent = null;
            kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .Callback((Order o, string _, string _, string? _, IReadOnlyDictionary<int, string>? _, CancellationToken _) => sent = o)
                .ReturnsAsync(new PaymentSession("cs_1", "https://checkout.stripe.test/cs_1"));
            Assert.IsType<OkObjectResult>(await controller.Create(Order("70x70")));
            Assert.Equal(price * 100L, sent!.Items.Single().UnitPriceCents);

            var context = await bench.Offers().LoadAsync();
            Assert.True(PriceLadderAvailability.OrderAvailable(context.Ladder));
            Assert.Equal(price, context.BuildForOrder(Art(3000, 3000)).Prices.First(p => p.Support == "toile" && p.Size == "70x70" && p.Frame == "aucun").Price);
        }

        [Fact]
        public async Task Sans_grille_ni_copie_indicateur_commande_indisponible_et_503()
        {
            var bench = new Bench();
            bench.Ladder.Broken = true;   // démarrage à froid, base en panne
            var context = await bench.Offers().LoadAsync();
            Assert.False(PriceLadderAvailability.OrderAvailable(context.Ladder));
            Assert.NotEmpty(context.Build(Art(3000, 3000)).Prices);   // la fiche s'affiche quand même
            var (_, controller) = bench.Checkout(Art(3000, 3000));
            Assert.Equal(503, Assert.IsType<ObjectResult>(await controller.Quote(new CartQuoteRequest { Lines = Line("70x70") })).StatusCode);
        }

        [Fact]
        public async Task Modification_admin_puis_base_en_panne_le_devis_suit_le_nouveau_prix()
        {
            var bench = new Bench();
            var row = bench.Ladder.Rows.Single(r => r.Ratio == "1:1" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "50x50");
            await bench.Offers().LoadAsync();
            Assert.IsType<OkObjectResult>(await bench.Admin(true).Put(row.Id, new(219), default));   // 209 → 219
            bench.Ladder.Broken = true;
            var (_, controller) = bench.Checkout(Art(3000, 3000));
            Assert.Equal(219m, await QuoteSubtotal(controller, "50x50"));   // jamais l'ancien 209
        }

        /// <summary>GET api/artworks/slug/{slug}/offer par le VRAI contrôleur et le vrai constructeur de vue, en JSON comme l'API.</summary>
        private static async Task<JsonElement> PublicOffer(Bench bench)
        {
            var artwork = Art(3000, 3000);
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworkBySlugAsync(artwork.Slug)).ReturnsAsync(artwork);
            // Dépendances inutiles à l'offre publique : absentes.
            var builder = new PricingViewModelBuilder(artworks.Object, null!, null!, null!, null!, null!, null!, null!, null!, bench.Offers(), null!,
                NullLogger<PricingViewModelBuilder>.Instance);
            var result = await new PricingController(builder, NullLogger<PricingController>.Instance).GetOffer(artwork.Slug);
            return JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        [Fact]
        public async Task Offre_publique_orderAvailable_faux_sans_grille_ni_copie_vrai_avec_la_copie()
        {
            var cold = new Bench();
            cold.Ladder.Broken = true;   // démarrage à froid, grille illisible
            var offer = await PublicOffer(cold);
            Assert.False(offer.GetProperty("orderAvailable").GetBoolean());
            Assert.NotEqual(0, offer.GetProperty("prices").GetArrayLength());   // les prix restent affichés

            var warm = new Bench();
            var before = await PublicOffer(warm);
            Assert.True(before.GetProperty("orderAvailable").GetBoolean());
            warm.Ladder.Broken = true;
            var after = await PublicOffer(warm);
            Assert.True(after.GetProperty("orderAvailable").GetBoolean());
            Assert.Equal(before.GetRawText(), after.GetRawText());   // mêmes prix, même réponse

            // Un seul champ ajouté à la réponse publique.
            Assert.Equal(new[] { "currency", "freeShipping", "orderAvailable", "prices", "reference", "supports" },
                after.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        }

        // ------------------------------------------------------------------ prix pratiqués (prix barré légal)

        [Fact]
        public async Task Grille_illisible_aucun_prix_de_repli_dans_l_historique_legal()
        {
            var bench = new Bench();
            bench.Ladder.Broken = true;
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworksAsync(null, false)).ReturnsAsync(new List<Artwork> { Art(3000, 3000) });
            var store = new Mock<IPromotionStore>();
            store.Setup(s => s.ListOffersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<PromoOffer>());
            using var sp = new ServiceCollection().AddSingleton(artworks.Object).AddSingleton<IOfferCalculator>(bench.Offers()).AddSingleton(store.Object).BuildServiceProvider();
            var now = new DateTime(2026, 12, 24, 6, 0, 0, DateTimeKind.Utc);
            var (added, next) = await PriceHistoryRecorder.RecordAsync(sp, now, default);
            Assert.Equal(0, added);
            Assert.Equal(now.AddMinutes(10), next);
            store.Verify(s => s.AddPricePointsAsync(It.IsAny<IReadOnlyList<(int, string, PricePoint)>>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
