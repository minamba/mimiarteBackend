using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Promotions;
using Mimiarte.Domain.Services;
using Moq;
using Xunit;

namespace Mimiarte.Api.Tests.Promotions
{
    /// <summary>
    /// Correction d'Omar (0935, art. L112-1-1) : le prix pratiqué est relevé à CHAQUE changement — enregistrement d'une offre,
    /// début et fin d'une offre à l'heure exacte, modification des tarifs — et non plus une fois par 24 h.
    /// </summary>
    public class PriceHistoryRecorderTests
    {
        private static readonly DateTime T0 = new(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
        private static readonly Artwork Confluence = new()
        { Id = 7, CollectionId = 3, Slug = "confluence", Title = "Confluence", Price = 100m, IsPublished = true, ImageWidth = 4000, ImageHeight = 3000 };

        /// <summary>Stockage des promotions en mémoire (offres et historique seulement).</summary>
        private sealed class MemoryStore : IPromotionStore
        {
            public List<PromoOffer> Offers { get; } = new();
            public List<(int ArtworkId, string Variant, PricePoint Point)> History { get; } = new();

            public Task<IReadOnlyList<PromoOffer>> ListOffersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PromoOffer>>(Offers.ToList());
            public Task<PromoOffer?> GetOfferAsync(int id, CancellationToken ct = default) => Task.FromResult(Offers.FirstOrDefault(o => o.Id == id));
            public Task<PromoOffer> SaveOfferAsync(PromoOffer offer, CancellationToken ct = default)
            {
                var saved = offer.Id == 0 ? offer with { Id = Offers.Count + 1 } : offer;
                Offers.RemoveAll(o => o.Id == saved.Id);
                Offers.Add(saved);
                return Task.FromResult(saved);
            }
            public Task<bool> DeleteOfferAsync(int id, CancellationToken ct = default) => Task.FromResult(Offers.RemoveAll(o => o.Id == id) > 0);
            public Task<IReadOnlyDictionary<(int ArtworkId, string Variant), IReadOnlyList<PricePoint>>> PriceHistoryAsync(IReadOnlyCollection<int> artworkIds, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyDictionary<(int, string), IReadOnlyList<PricePoint>>>(History.Where(h => artworkIds.Contains(h.ArtworkId))
                    .OrderBy(h => h.Point.AtUtc).GroupBy(h => (h.ArtworkId, h.Variant))
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<PricePoint>)g.Select(h => h.Point).ToList()));
            public Task AddPricePointsAsync(IReadOnlyList<(int ArtworkId, string Variant, PricePoint Point)> points, CancellationToken ct = default)
            { History.AddRange(points); return Task.CompletedTask; }
            public Task AddEventAsync(PromoEvent e, CancellationToken ct = default) => Task.CompletedTask;
            public Task<IReadOnlyList<PromoEvent>> ListEventsAsync(int limit, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PromoEvent>>(new List<PromoEvent>());
            public Task<IReadOnlyList<PromoVisualData>> ListVisualsAsync(CancellationToken ct = default) => throw new NotSupportedException();
            public Task<PromoVisualData?> GetVisualAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<PromoVisualData> SaveVisualAsync(PromoVisualData visual, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<bool> DeleteVisualAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
            public Task ShowVisualAsync(int? id, CancellationToken ct = default) => throw new NotSupportedException();
        }

        private sealed class Clock : TimeProvider
        {
            public DateTime Now { get; set; }
            public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
        }

        private static OfferContext Context() => new(
            new List<PrintCost> { new() { Provider = "t", Support = "toile", Size = "40x30", CostCents = 1000 } }, new PricingSettings(), _ => true);

        private static ServiceProvider Services(MemoryStore store)
        {
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworksAsync(null, false)).ReturnsAsync(new List<Artwork> { Confluence });
            var calc = new Mock<IOfferCalculator>();
            calc.Setup(c => c.LoadAsync()).ReturnsAsync(Context());
            return new ServiceCollection()
                .AddSingleton(artworks.Object).AddSingleton(calc.Object).AddSingleton<IPromotionStore>(store)
                .BuildServiceProvider();
        }

        private static PromoOffer Offer(int id, decimal percent, DateTime starts, DateTime ends, DateTime activated)
            => new(id, $"Offre {id}", $"Offre {id}", DiscountKinds.Percent, percent, OfferTargets.Site, Array.Empty<string>(),
                starts, ends, true, false, activated);

        private static async Task<AppliedDiscount?> ApplyAt(MemoryStore store, DateTime now)
        {
            var history = await store.PriceHistoryAsync(new[] { Confluence.Id });
            var pricing = new PromotionPricing(store.Offers, history, now);
            return pricing.Apply(Confluence, Context().Build(Confluence).Prices[0]);
        }

        [Fact]
        public async Task Promo_de_6_h_puis_nouvelle_offre_prix_barre_egal_au_prix_de_la_promo_de_6_h()
        {
            var store = new MemoryStore();
            var sp = Services(store);
            var basePrice = Context().Build(Confluence).Prices[0].Price;
            await PriceHistoryRecorder.RecordAsync(sp, T0, default);   // prix normal relevé il y a plus de 30 jours

            var startA = T0.AddDays(33).AddHours(1);
            store.Offers.Add(Offer(1, 10m, startA, startA.AddHours(6), T0.AddDays(32)));
            var (_, next) = await PriceHistoryRecorder.RecordAsync(sp, T0.AddDays(32), default);   // enregistrement de l'offre A
            Assert.Equal(startA, next);                                                             // réveil planifié à son début exact
            (_, next) = await PriceHistoryRecorder.RecordAsync(sp, startA, default);
            Assert.Equal(startA.AddHours(6), next);                                                 // puis à sa fin exacte
            await PriceHistoryRecorder.RecordAsync(sp, startA.AddHours(6), default);

            var startB = T0.AddDays(36);
            store.Offers.Add(Offer(2, 20m, startB, startB.AddDays(7), T0.AddDays(35)));
            await PriceHistoryRecorder.RecordAsync(sp, T0.AddDays(35), default);
            await PriceHistoryRecorder.RecordAsync(sp, startB, default);

            var priceA = PromotionRules.DiscountedPrice(basePrice, store.Offers[0])!.Value;
            var applied = await ApplyAt(store, startB.AddHours(1));
            Assert.Equal(PromotionRules.DiscountedPrice(basePrice, store.Offers[1]), applied!.Price);
            Assert.Equal(priceA, applied.ReferencePrice);   // et non le prix normal : la promo de 6 h compte
            Assert.True(priceA < basePrice);
        }

        [Fact]
        public async Task Bornes_manquees_rejouees_datees_de_leur_heure()
        {
            var store = new MemoryStore();
            var sp = Services(store);
            await PriceHistoryRecorder.RecordAsync(sp, T0, default);
            var startA = T0.AddDays(33).AddHours(1);
            store.Offers.Add(Offer(1, 10m, startA, startA.AddHours(6), T0.AddDays(32)));
            await PriceHistoryRecorder.RecordAsync(sp, T0.AddDays(34), default);   // API arrêtée pendant toute la promo
            Assert.Equal(new[] { T0, startA, startA.AddHours(6) }, store.History.Select(h => h.Point.AtUtc));
            var (added, _) = await PriceHistoryRecorder.RecordAsync(sp, T0.AddDays(34).AddMinutes(1), default);
            Assert.Equal(0, added);                                                  // relevé répété : rien de plus
        }

        [Fact]
        public async Task Enregistrement_d_une_offre_releve_avant_et_apres()
        {
            var store = new MemoryStore();
            var recorder = new Mock<IPriceHistoryRecorder>();
            var calls = new List<int>();
            recorder.Setup(r => r.RecordNowAsync(It.IsAny<CancellationToken>())).Callback(() => calls.Add(store.Offers.Count)).ReturnsAsync(0);
            var controller = new PromotionsController(store, new Mock<IPromotionPricingLoader>().Object, new Mock<IArtworkService>().Object,
                new Mock<IOfferCalculator>().Object, new Mock<IFileStorageService>().Object, NullLogger<PromotionsController>.Instance,
                new MemoryCache(new MemoryCacheOptions()), recorder.Object)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

            var body = new PromoOfferBody("Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, null, null, null, true, false);
            Assert.IsType<OkObjectResult>(await controller.CreateOffer(body));
            Assert.Equal(new[] { 0, 1 }, calls);   // avant l'enregistrement (bornes passées), puis après (nouveau prix)

            Assert.IsType<OkObjectResult>(await controller.UpdateOffer(1, body with { Enabled = false }));   // interrupteur
            Assert.Equal(4, calls.Count);
            Assert.IsType<OkObjectResult>(await controller.DeleteOffer(1));
            Assert.Equal(6, calls.Count);

            calls.Clear();
            Assert.IsType<BadRequestObjectResult>(await controller.CreateOffer(body with { Name = "" }));
            Assert.Empty(calls);                   // saisie refusée : aucun relevé
        }

        [Fact]
        public async Task Erreur_de_releve_ne_bloque_pas_l_enregistrement()
        {
            var store = new MemoryStore();
            var recorder = new Mock<IPriceHistoryRecorder>();
            recorder.Setup(r => r.RecordNowAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("base indisponible"));
            var controller = new PromotionsController(store, new Mock<IPromotionPricingLoader>().Object, new Mock<IArtworkService>().Object,
                new Mock<IOfferCalculator>().Object, new Mock<IFileStorageService>().Object, NullLogger<PromotionsController>.Instance,
                new MemoryCache(new MemoryCacheOptions()), recorder.Object)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            var body = new PromoOfferBody("Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, null, null, null, true, false);
            Assert.IsType<OkObjectResult>(await controller.CreateOffer(body));
            Assert.Single(store.Offers);
        }

        // ------------------------------------------------------------------ tarifs modifiés

        private static async Task<int> RunFilter(string method, IActionResult result)
        {
            var calls = 0;
            var recorder = new Mock<IPriceHistoryRecorder>();
            recorder.Setup(r => r.RecordNowAsync(It.IsAny<CancellationToken>())).Callback(() => calls++).ReturnsAsync(0);
            var services = new ServiceCollection().AddSingleton(recorder.Object).AddLogging().BuildServiceProvider();
            var http = new DefaultHttpContext { RequestServices = services };
            http.Request.Method = method;
            var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
            var executing = new ActionExecutingContext(action, new List<IFilterMetadata>(), new Dictionary<string, object?>(), new object());
            var executed = new ActionExecutedContext(action, new List<IFilterMetadata>(), new object()) { Result = result };
            await new RecordsPriceChangeAttribute().OnActionExecutionAsync(executing, () => Task.FromResult(executed));
            return calls;
        }

        [Fact]
        public async Task Tarif_modifie_avec_succes_releve_le_prix()
        {
            Assert.Equal(1, await RunFilter("PUT", new OkObjectResult(new { })));
            Assert.Equal(1, await RunFilter("POST", new NoContentResult()));
            Assert.Equal(1, await RunFilter("DELETE", new OkResult()));
            Assert.Equal(0, await RunFilter("PUT", new BadRequestObjectResult(new { })));
            Assert.Equal(0, await RunFilter("PUT", new NotFoundResult()));
            Assert.Equal(0, await RunFilter("GET", new OkObjectResult(new { })));
        }

        [Fact]
        public void Attente_jusqu_a_la_prochaine_borne_bornee_a_24_h()
        {
            Assert.Equal(TimeSpan.FromHours(3), PriceHistoryRecorder.WaitFor(T0.AddHours(3), T0));
            Assert.Equal(TimeSpan.FromHours(24), PriceHistoryRecorder.WaitFor(T0.AddDays(3), T0));
            Assert.Equal(TimeSpan.FromHours(24), PriceHistoryRecorder.WaitFor(null, T0));
            Assert.Equal(TimeSpan.FromSeconds(1), PriceHistoryRecorder.WaitFor(T0.AddMilliseconds(10), T0));
        }

        [Fact]
        public async Task Service_releve_a_la_demande_et_planifie_la_prochaine_borne()
        {
            var store = new MemoryStore();
            var sp = Services(store);
            var clock = new Clock { Now = T0 };
            var recorder = new PriceHistoryRecorder(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<PriceHistoryRecorder>.Instance, clock);
            var variants = await recorder.RecordNowAsync();
            Assert.True(variants > 0);
            store.Offers.Add(Offer(1, 10m, T0.AddHours(2), T0.AddHours(8), T0));
            Assert.Equal(0, await recorder.RecordNowAsync());
            Assert.Equal(T0.AddHours(2), recorder.NextBoundary);
            clock.Now = T0.AddHours(2);
            Assert.Equal(variants, await recorder.RecordNowAsync());   // toutes les variantes remisées, datées du début exact
            Assert.All(store.History.Skip(variants), h => Assert.Equal(T0.AddHours(2), h.Point.AtUtc));
            Assert.Equal(T0.AddHours(8), recorder.NextBoundary);
        }
    }
}
