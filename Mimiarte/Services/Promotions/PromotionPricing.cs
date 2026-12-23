using Mimiarte.Api.Pricing;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Promotions;
using Mimiarte.Domain.Services;
using Artwork = Mimiarte.Domain.Models.Artwork;

namespace Mimiarte.Api.Services.Promotions
{
    /// <summary>
    /// Offres en vigueur + historique des prix, lus UNE fois pour un lot d'œuvres. Le calcul (meilleure offre, prix barré légal)
    /// est celui de <see cref="PromotionRules.Apply"/> : le même pour la fiche, le panier, la commande et Stripe.
    /// </summary>
    public sealed class PromotionPricing
    {
        public static readonly PromotionPricing None = new(Array.Empty<PromoOffer>(),
            new Dictionary<(int, string), IReadOnlyList<PricePoint>>(), DateTime.UtcNow);

        private readonly IReadOnlyList<PromoOffer> _offers;
        private readonly IReadOnlyDictionary<(int ArtworkId, string Variant), IReadOnlyList<PricePoint>> _history;

        public PromotionPricing(IReadOnlyList<PromoOffer> offers, IReadOnlyDictionary<(int ArtworkId, string Variant), IReadOnlyList<PricePoint>> history, DateTime nowUtc)
        {
            NowUtc = nowUtc;
            _offers = offers.Where(o => PromotionRules.IsActive(o, nowUtc)).ToList();
            _history = history;
        }

        public DateTime NowUtc { get; }
        public IReadOnlyList<PromoOffer> ActiveOffers => _offers;

        public AppliedDiscount? Apply(Artwork artwork, OfferPrice price)
        {
            if (_offers.Count == 0) return null;
            var line = new PromoLine(artwork.Id, artwork.CollectionId, price.Support, price.Size);
            var key = (artwork.Id, PriceVariant.Key(price.Support, price.Size, price.Frame, price.Mat));
            var history = _history.TryGetValue(key, out var h) ? h : Array.Empty<PricePoint>();
            return PromotionRules.Apply(_offers, line, price.Price, NowUtc, history);
        }
    }

    public interface IPromotionPricingLoader
    {
        /// <summary>Offres actives et historique des prix des œuvres données (2 lectures). Erreur de lecture = aucune remise (jamais de blocage de vente).</summary>
        Task<PromotionPricing> LoadAsync(IReadOnlyCollection<int> artworkIds, CancellationToken ct = default);
    }

    public sealed class PromotionPricingLoader : IPromotionPricingLoader
    {
        private readonly IPromotionStore _store;
        private readonly ILogger<PromotionPricingLoader> _logger;
        private readonly TimeProvider _clock;

        public PromotionPricingLoader(IPromotionStore store, ILogger<PromotionPricingLoader> logger, TimeProvider? clock = null)
        { _store = store; _logger = logger; _clock = clock ?? TimeProvider.System; }

        public async Task<PromotionPricing> LoadAsync(IReadOnlyCollection<int> artworkIds, CancellationToken ct = default)
        {
            var now = _clock.GetUtcNow().UtcDateTime;
            try
            {
                var offers = (await _store.ListOffersAsync(ct)).Where(o => PromotionRules.IsActive(o, now)).ToList();
                if (offers.Count == 0 || artworkIds.Count == 0) return new PromotionPricing(offers, new Dictionary<(int, string), IReadOnlyList<PricePoint>>(), now);
                var history = await _store.PriceHistoryAsync(artworkIds, ct);
                return new PromotionPricing(offers, history, now);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Promotions illisibles : prix sans remise.");
                return new PromotionPricing(Array.Empty<PromoOffer>(), new Dictionary<(int, string), IReadOnlyList<PricePoint>>(), now);
            }
        }
    }

    /// <summary>
    /// Relève une fois par jour (et au démarrage) le prix PRATIQUÉ de chaque variante des œuvres publiées (remise comprise),
    /// seulement quand il change : c'est la preuve du « prix le plus bas des 30 jours » du prix barré.
    /// </summary>
    public sealed class PriceHistoryRecorder : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<PriceHistoryRecorder> _logger;

        public PriceHistoryRecorder(IServiceScopeFactory scopes, ILogger<PriceHistoryRecorder> logger) { _scopes = scopes; _logger = logger; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var added = await RecordAsync(scope.ServiceProvider, stoppingToken);
                    _logger.LogInformation("Historique des prix : {Count} relevé(s) ajouté(s).", added);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Historique des prix : relevé impossible.");
                }
                try { await Task.Delay(TimeSpan.FromHours(24), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        public static async Task<int> RecordAsync(IServiceProvider sp, CancellationToken ct)
        {
            var artworks = (await sp.GetRequiredService<IArtworkService>().GetArtworksAsync(null, false)).Where(a => a.IsOnSite).ToList();
            var context = await sp.GetRequiredService<IOfferCalculator>().LoadAsync();
            var store = sp.GetRequiredService<IPromotionStore>();
            var ids = artworks.Select(a => a.Id).ToList();
            var history = await store.PriceHistoryAsync(ids, ct);
            var promos = await sp.GetRequiredService<IPromotionPricingLoader>().LoadAsync(ids, ct);
            var now = DateTime.UtcNow;
            var points = new List<(int, string, PricePoint)>();
            foreach (var artwork in artworks)
            {
                var last = history.Where(h => h.Key.ArtworkId == artwork.Id)
                    .ToDictionary(h => h.Key.Variant, h => h.Value[^1].Price);
                var current = context.Build(artwork).Prices.Select(p =>
                    (PriceVariant.Key(p.Support, p.Size, p.Frame, p.Mat), promos.Apply(artwork, p)?.Price ?? p.Price));
                points.AddRange(PriceVariant.Changes(last, current).Select(c => (artwork.Id, c.Variant, new PricePoint(now, c.Price))));
            }
            await store.AddPricePointsAsync(points, ct);
            return points.Count;
        }
    }
}
