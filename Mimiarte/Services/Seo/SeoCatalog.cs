using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Services.Translations;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Reviews;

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

        public SeoCatalog(IArtworkViewModelBuilder artworks, ICollectionViewModelBuilder collections, TranslationService translations,
            IReviewRepository reviews, IMemoryCache cache)
        {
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

        /// <summary>Avis publiés d'une œuvre (au plus 10, les plus récents) et leur résumé.</summary>
        public Task<PublicReviewPage> ReviewsAsync(int artworkId, CancellationToken ct) => _cache.GetOrCreateAsync($"seo:reviews:{artworkId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            return await _reviews.SearchPublishedAsync(new PublicReviewSearch(null, false, artworkId, "recent", 1, 10), DateTime.UtcNow, ct);
        })!;
    }
}
