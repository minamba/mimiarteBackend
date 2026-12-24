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

    /// <summary>Relevé du prix pratiqué à la demande (après une offre enregistrée ou un tarif modifié).</summary>
    public interface IPriceHistoryRecorder
    {
        /// <summary>Relève tout de suite (bornes d'offres passées comprises, datées de leur heure exacte) ; rend le nombre de relevés ajoutés.</summary>
        Task<int> RecordNowAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// Historique du prix PRATIQUÉ de chaque variante des œuvres en ligne (remise comprise), seulement quand il change :
    /// c'est la preuve du « prix le plus bas des 30 jours » du prix barré (art. L112-1-1). Relevé :
    /// - à chaque enregistrement, interrupteur ou suppression d'une offre, et à chaque modification des tarifs (RecordNowAsync) ;
    /// - à l'heure EXACTE du début et de la fin de chaque offre (réveil planifié sur la prochaine borne) ;
    /// - au démarrage et au moins une fois par 24 h (filet). Une borne manquée (API arrêtée) est rejouée au réveil suivant,
    ///   datée de sa vraie heure, sans jamais réécrire un relevé existant (<see cref="PriceVariant.Replay"/>).
    /// </summary>
    public sealed class PriceHistoryRecorder : BackgroundService, IPriceHistoryRecorder
    {
        /// <summary>Bornes rejouées : la fenêtre du prix barré, plus un jour de marge.</summary>
        public static readonly TimeSpan ReplayWindow = PromotionRules.ReferenceWindow + TimeSpan.FromDays(1);
        public static readonly TimeSpan SafetyInterval = TimeSpan.FromHours(24);

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<PriceHistoryRecorder> _logger;
        private readonly TimeProvider _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);     // un relevé à la fois (pas de doublon)
        private readonly SemaphoreSlim _wake = new(0, 1);     // réveil de la boucle : replanifier la prochaine borne
        private DateTime? _next;

        public PriceHistoryRecorder(IServiceScopeFactory scopes, ILogger<PriceHistoryRecorder> logger, TimeProvider? clock = null)
        { _scopes = scopes; _logger = logger; _clock = clock ?? TimeProvider.System; }

        /// <summary>Prochaine borne d'offre planifiée (null = aucune ; lecture pour les tests et le journal).</summary>
        public DateTime? NextBoundary => _next;

        public async Task<int> RecordNowAsync(CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct);
            try
            {
                using var scope = _scopes.CreateScope();
                var (added, next) = await RecordAsync(scope.ServiceProvider, _clock.GetUtcNow().UtcDateTime, ct);
                _next = next;
                if (added > 0) _logger.LogInformation("Historique des prix : {Count} relevé(s) ajouté(s).", added);
                return added;
            }
            finally
            {
                _gate.Release();
                if (_wake.CurrentCount == 0) { try { _wake.Release(); } catch (SemaphoreFullException) { } }
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Démarrage : un court délai (migrations, préchauffage) ; une offre enregistrée entre-temps réveille la boucle.
            try { await _wake.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await RecordNowAsync(stoppingToken); }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { _logger.LogError(ex, "Historique des prix : relevé impossible."); }
                // RecordNowAsync a lui-même libéré le réveil : on le consomme pour ne pas reboucler aussitôt.
                while (_wake.CurrentCount > 0) await _wake.WaitAsync(0, stoppingToken);
                var wait = WaitFor(_next, _clock.GetUtcNow().UtcDateTime);
                try { await _wake.WaitAsync(wait, stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        /// <summary>Attente jusqu'à la prochaine borne (au plus 24 h, au moins 1 s).</summary>
        public static TimeSpan WaitFor(DateTime? next, DateTime nowUtc)
        {
            var wait = next is { } n ? n - nowUtc : SafetyInterval;
            if (wait > SafetyInterval) wait = SafetyInterval;
            return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait;
        }

        /// <summary>Relevé à l'instant nowUtc : bornes d'offres des 31 derniers jours rejouées dans l'ordre, puis maintenant.</summary>
        public static async Task<(int Added, DateTime? Next)> RecordAsync(IServiceProvider sp, DateTime nowUtc, CancellationToken ct)
        {
            var artworks = (await sp.GetRequiredService<IArtworkService>().GetArtworksAsync(null, false)).Where(a => a.IsOnSite).ToList();
            var context = await sp.GetRequiredService<IOfferCalculator>().LoadAsync();
            var store = sp.GetRequiredService<IPromotionStore>();
            var offers = await store.ListOffersAsync(ct);
            // Grille de prix illisible : les prix de repli affichés ne sont pas des prix pratiqués (aucune vente possible).
            // Rien n'est relevé ; nouvel essai dans 10 minutes, les bornes manquées sont rejouées.
            if (context.Ladder is { Readable: false }) return (0, nowUtc.AddMinutes(10));
            var ids = artworks.Select(a => a.Id).ToList();
            var history = ids.Count == 0 ? new Dictionary<(int, string), IReadOnlyList<PricePoint>>() : await store.PriceHistoryAsync(ids, ct);
            var instants = PriceVariant.Instants(offers, nowUtc - ReplayWindow, nowUtc);
            var noHistory = new Dictionary<(int, string), IReadOnlyList<PricePoint>>();
            var pricingAt = instants.ToDictionary(t => t, t => new PromotionPricing(offers, noHistory, t));
            var points = new List<(int, string, PricePoint)>();
            foreach (var artwork in artworks)
            {
                var last = history.Where(h => h.Key.ArtworkId == artwork.Id && h.Value.Count > 0)
                    .ToDictionary(h => h.Key.Variant, h => h.Value.MaxBy(p => p.AtUtc)!);
                var prices = context.Build(artwork).Prices;
                var added = PriceVariant.Replay(last, instants, t => prices.Select(p =>
                    (PriceVariant.Key(p.Support, p.Size, p.Frame, p.Mat), pricingAt[t].Apply(artwork, p)?.Price ?? p.Price)));
                points.AddRange(added.Select(a => (artwork.Id, a.Variant, a.Point)));
            }
            await store.AddPricePointsAsync(points, ct);
            return (points.Count, PriceVariant.NextBoundary(offers, nowUtc));
        }
    }

    /// <summary>
    /// Sur une action d'admin qui modifie un tarif (prix d'une œuvre, coûts, réglages, fichier HD, publication) : relevé du
    /// prix pratiqué juste après la réussite. Une erreur de relevé ne fait jamais échouer l'action (journalisée).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class RecordsPriceChangeAttribute : Attribute, Microsoft.AspNetCore.Mvc.Filters.IAsyncActionFilter
    {
        public async Task OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context, Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
        {
            var executed = await next();
            if (HttpMethods.IsGet(context.HttpContext.Request.Method) || HttpMethods.IsHead(context.HttpContext.Request.Method)) return;
            if (executed.Exception != null && !executed.ExceptionHandled) return;
            var status = executed.Result switch
            {
                Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult s => s.StatusCode ?? 200,
                _ => 200,
            };
            if (status >= 400) return;
            var recorder = context.HttpContext.RequestServices.GetService<IPriceHistoryRecorder>();
            if (recorder == null) return;
            try { await recorder.RecordNowAsync(CancellationToken.None); }   // même si le navigateur coupe : le changement est relevé
            catch (Exception ex)
            {
                context.HttpContext.RequestServices.GetRequiredService<ILogger<RecordsPriceChangeAttribute>>()
                    .LogError(ex, "Historique des prix : relevé après modification des tarifs impossible.");
            }
        }
    }
}
