using AutoMapper;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Builders.impl
{
    public class CollectionViewModelBuilder : ICollectionViewModelBuilder
    {
        private readonly IMapper _mapper;
        private readonly ICollectionService _collectionService;
        private readonly IArtworkService _artworkService;
        private readonly IFileStorageService _storage;
        private readonly IOfferCalculator _offers;
        private readonly ILogger<CollectionViewModelBuilder> _logger;

        public CollectionViewModelBuilder(IMapper mapper, ICollectionService collectionService, IArtworkService artworkService, IFileStorageService storage,
            IOfferCalculator offers, ILogger<CollectionViewModelBuilder> logger)
        {
            _offers = offers ?? throw new ArgumentNullException(nameof(offers));
            _artworkService = artworkService ?? throw new ArgumentNullException(nameof(artworkService));
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _collectionService = collectionService ?? throw new ArgumentNullException(nameof(collectionService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<IEnumerable<CollectionViewModel>> GetCollectionsAsync()
        {
            var collections = await _collectionService.GetCollectionsAsync();
            var views = _mapper.Map<IEnumerable<CollectionViewModel>>(collections).ToList();
            await WithFromPricesAsync(views);
            return views;
        }

        public async Task<CollectionViewModel?> GetCollectionByIdAsync(int id)
        {
            var collection = await _collectionService.GetCollectionByIdAsync(id);
            if (collection == null) return null;
            var view = _mapper.Map<CollectionViewModel>(collection);
            await WithFromPricesAsync(new List<CollectionViewModel> { view });
            return view;
        }

        /// <summary>
        /// « À partir de » de chaque collection = plus petit « À partir de » de ses œuvres publiées (OfferContext).
        /// Une seule lecture des œuvres publiées et des coûts pour toutes les collections.
        /// </summary>
        private async Task WithFromPricesAsync(List<CollectionViewModel> views)
        {
            if (views.Count == 0) return;
            var published = (await _artworkService.GetArtworksAsync(null, false)).Where(a => a.IsPublished).ToList();
            var offers = await _offers.LoadAsync();
            var byCollection = published.GroupBy(a => a.CollectionId).ToDictionary(g => g.Key, g => offers.MinFromPrice(g));
            foreach (var view in views) view.FromPrice = byCollection.GetValueOrDefault(view.Id);
        }

        public async Task<OperationResult<CollectionViewModel>> AddCollectionAsync(CollectionRequest model)
        {
            var slug = SlugHelper.ToSlug(model.Name);
            if (string.IsNullOrEmpty(slug))
                return OperationResult<CollectionViewModel>.Invalid("Le nom de la collection est invalide.");

            var existing = await _collectionService.GetCollectionsAsync();
            if (existing.Any(c => string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase)))
                return OperationResult<CollectionViewModel>.Conflict("Une collection porte déjà ce nom.");

            var collection = _mapper.Map<Collection>(model);
            collection.Slug = slug;
            var saved = await _collectionService.AddCollectionAsync(collection);

            _logger.LogInformation("Collection {Id} créée ({Slug}).", saved.Id, saved.Slug);
            return OperationResult<CollectionViewModel>.Ok(_mapper.Map<CollectionViewModel>(saved));
        }

        public async Task<OperationResult<CollectionViewModel>> UpdateCollectionAsync(CollectionRequest model)
        {
            var slug = SlugHelper.ToSlug(model.Name);
            if (string.IsNullOrEmpty(slug))
                return OperationResult<CollectionViewModel>.Invalid("Le nom de la collection est invalide.");

            var existing = await _collectionService.GetCollectionsAsync();
            if (existing.All(c => c.Id != model.Id))
                return OperationResult<CollectionViewModel>.NotFound("Collection introuvable.");
            if (existing.Any(c => c.Id != model.Id && string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase)))
                return OperationResult<CollectionViewModel>.Conflict("Une collection porte déjà ce nom.");

            var collection = _mapper.Map<Collection>(model);
            collection.Slug = slug;
            var updated = await _collectionService.UpdateCollectionAsync(collection);

            return updated == null
                ? OperationResult<CollectionViewModel>.NotFound("Collection introuvable.")
                : OperationResult<CollectionViewModel>.Ok(_mapper.Map<CollectionViewModel>(updated));
        }

        public async Task<OperationResult<bool>> DeleteCollectionAsync(int id)
        {
            var collection = await _collectionService.GetCollectionByIdAsync(id);
            if (collection == null)
                return OperationResult<bool>.NotFound("Collection introuvable.");
            var artworks = (await _artworkService.GetArtworksAsync(id, includeDrafts: true)).Count();
            if (artworks > 0)
                return OperationResult<bool>.Conflict($"Impossible de supprimer : {artworks} œuvre(s) sont rattachées à cette collection.");
            if (collection.ThemeCount > 0)
                return OperationResult<bool>.Conflict(
                    $"Impossible de supprimer : {collection.ThemeCount} thème(s) sont rattachés à cette collection.");

            var deleted = await _collectionService.DeleteCollectionAsync(id);
            if (deleted) _logger.LogWarning("Collection {Id} supprimée.", id);
            return OperationResult<bool>.Ok(deleted);
        }

        public async Task<OperationResult<CollectionViewModel>> UpdateCoverAsync(int id, ImageUploadRequest request)
        {
            var collection = await _collectionService.GetCollectionByIdAsync(id);
            if (collection == null)
                return OperationResult<CollectionViewModel>.NotFound("Collection introuvable.");

            string newPath;
            try
            {
                newPath = await _storage.SaveImageAsync(request.File!, "collections");
            }
            catch (ImageValidationException ex)
            {
                return OperationResult<CollectionViewModel>.Invalid(ex.Message);
            }

            Collection? updated;
            try
            {
                updated = await _collectionService.SetCollectionCoverAsync(id, newPath, request.Alt?.Trim(),
                    FramingHelper.TryParseRequest(request.Framing) is { } f ? FramingHelper.Serialize(f) : null);
            }
            catch
            {
                _storage.DeleteImage(newPath);   // échec en base : on ne laisse pas de fichier orphelin
                throw;
            }

            // L'ancienne couverture n'est plus utilisée : supprimée pour ne pas encombrer le serveur.
            if (collection.CoverImagePath != newPath) _storage.DeleteImage(collection.CoverImagePath);

            _logger.LogInformation("Couverture de la collection {Id} remplacée.", id);
            return OperationResult<CollectionViewModel>.Ok(_mapper.Map<CollectionViewModel>(updated));
        }

        public async Task<OperationResult<CollectionViewModel>> UpdateCoverSettingsAsync(int id, ImageSettingsRequest request)
        {
            var collection = await _collectionService.GetCollectionByIdAsync(id);
            if (collection == null)
                return OperationResult<CollectionViewModel>.NotFound("Collection introuvable.");
            if (collection.CoverImagePath == null)
                return OperationResult<CollectionViewModel>.Invalid("Cette collection n'a pas encore de couverture à recadrer.");

            var updated = await _collectionService.SetCollectionCoverAsync(id, collection.CoverImagePath, request.Alt?.Trim(),
                FramingHelper.Serialize(request.Framing));

            _logger.LogInformation("Cadrage de la couverture de la collection {Id} mis à jour.", id);
            return OperationResult<CollectionViewModel>.Ok(_mapper.Map<CollectionViewModel>(updated));
        }

        public async Task<OperationResult<CollectionViewModel>> RemoveCoverAsync(int id)
        {
            var collection = await _collectionService.GetCollectionByIdAsync(id);
            if (collection == null)
                return OperationResult<CollectionViewModel>.NotFound("Collection introuvable.");

            var updated = await _collectionService.SetCollectionCoverAsync(id, null, null, null);
            _storage.DeleteImage(collection.CoverImagePath);

            _logger.LogInformation("Couverture de la collection {Id} retirée.", id);
            return OperationResult<CollectionViewModel>.Ok(_mapper.Map<CollectionViewModel>(updated));
        }

        public async Task<OperationResult<bool>> ReorderAsync(ReorderRequest request)
        {
            await _collectionService.ReorderAsync(request.Ids.Distinct().ToList());
            return OperationResult<bool>.Ok(true);
        }
    }
}
