using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Services.Translations;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Reviews;
using Mimiarte.Domain.Showcase;

namespace Mimiarte.Api.Services.Seo
{
    /// <summary>
    /// Œuvres et collections PUBLIÉES dans une langue, pour les pages servies aux moteurs de recherche et le plan du site.
    /// Gardées 5 minutes en mémoire : une page vue par un robot ne coûte pas une lecture de la base à chaque fois.
    /// </summary>
    public class SeoCatalog
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
        private readonly IArtworkViewModelBuilder _artworks;
        private readonly ICollectionViewModelBuilder _collections;
        private readonly TranslationService _translations;
        private readonly IReviewRepository _reviews;
        private readonly IMemoryCache _cache;
        private readonly IBestSellerRepository? _sales;
        private readonly Mimiarte.Api.Services.Exhibitions.ExhibitionService? _exhibitions;

        public SeoCatalog(IArtworkViewModelBuilder artworks, ICollectionViewModelBuilder collections, TranslationService translations,
            IReviewRepository reviews, IMemoryCache cache, IBestSellerRepository? sales = null,
            Mimiarte.Api.Services.Exhibitions.ExhibitionService? exhibitions = null)
        {
            _sales = sales;
            _exhibitions = exhibitions;
            _artworks = artworks;
            _collections = collections;
            _translations = translations;
            _reviews = reviews;
            _cache = cache;
        }

        public record Snapshot(IReadOnlyList<ArtworkViewModel> Artworks, IReadOnlyList<CollectionViewModel> Collections);

        public Task<Snapshot> GetAsync(string lang, CancellationToken ct) => _cache.GetOrCreateAsync($"seo:catalog:{lang}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            var artworks = (await _artworks.GetArtworksAsync(null, false)).Where(a => a.IsPublished && !string.IsNullOrWhiteSpace(a.Slug)).ToList();
            var collections = (await _collections.GetCollectionsAsync()).Where(c => c.IsPublished && !string.IsNullOrWhiteSpace(c.Slug)).ToList();
            await _translations.LocalizeAsync(artworks, lang, ct);
            await _translations.LocalizeAsync(collections, lang, ct);
            return new Snapshot(artworks, collections);
        })!;

        /// <summary>
        /// Ce qui décide si une page mérite d'être indexée (gardé 5 minutes) : y a-t-il de VRAIES ventes (sinon /best-sellers
        /// renvoie vers les coups de cœur : page à ne pas indexer) et quelles collections ont une exposition visible du public
        /// (sinon /expositions/{slug} affiche « Exposition indisponible »). null = inconnu (tests) : on indexe comme avant.
        /// </summary>
        public record Signals(bool? HasSales, IReadOnlySet<string>? ExhibitionSlugs);

        public Task<Signals> SignalsAsync(CancellationToken ct) => _cache.GetOrCreateAsync("seo:signals", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            bool? hasSales = null;
            if (_sales != null)
                hasSales = BestSellerRules.Rank(await _sales.GetSalesSinceAsync(DateTime.UtcNow.AddDays(-BestSellerRules.PeriodDays), ct)).Count > 0;
            HashSet<string>? slugs = null;
            if (_exhibitions != null)
            {
                slugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in (await GetAsync("fr", ct)).Collections)
                    if ((await _exhibitions.ResolveForCollectionAsync(c.Slug!, ct)).Ok) slugs.Add(c.Slug!);
            }
            return new Signals(hasSales, slugs);
        })!;

        /// <summary>Avis publiés d'une œuvre (au plus 10, les plus récents) et leur résumé.</summary>
        public Task<PublicReviewPage> ReviewsAsync(int artworkId, CancellationToken ct) => _cache.GetOrCreateAsync($"seo:reviews:{artworkId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            return await _reviews.SearchPublishedAsync(new PublicReviewSearch(null, false, artworkId, "recent", 1, 10), DateTime.UtcNow, ct);
        })!;
    }
}
