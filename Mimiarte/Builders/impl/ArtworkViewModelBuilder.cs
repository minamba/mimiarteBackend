using AutoMapper;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Media;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Builders.impl
{
    public class ArtworkViewModelBuilder : IArtworkViewModelBuilder
    {
        /// <summary>Technique affichée quand aucune n'est saisie (jamais enregistrée : elle peut évoluer).</summary>
        public const string DefaultTechnique = "Tirage d’art · papier Fine Art ou toile";
        private const string NoImageToPublish = "Ajoutez l'image de l'œuvre avant de la publier.";

        private readonly IMapper _mapper;
        private readonly IArtworkService _artworkService;
        private readonly ICollectionService _collectionService;
        private readonly IFileStorageService _storage;
        private readonly IPrintFileStorage _printFiles;
        private readonly IPrintFileLinkService _printLinks;
        private readonly IOfferCalculator _offers;
        private readonly ILogger<ArtworkViewModelBuilder> _logger;
        private readonly IArtworkThumbnails? _thumbnails;
        private readonly ISignedPrintFileStore? _signedFiles;

        /// <param name="thumbnails">Vignettes des cartes (facultatif : sans lui, l'API ne renvoie que imagePath, comme avant).</param>
        public ArtworkViewModelBuilder(IMapper mapper, IArtworkService artworkService, ICollectionService collectionService,
            IFileStorageService storage, IPrintFileStorage printFiles, IPrintFileLinkService printLinks, IOfferCalculator offers,
            ILogger<ArtworkViewModelBuilder> logger, IArtworkThumbnails? thumbnails = null, ISignedPrintFileStore? signedFiles = null)
        {
            _signedFiles = signedFiles;   // fichiers signés : supprimés quand le HD dont ils sont tirés change ou disparaît
            _thumbnails = thumbnails;
            _offers = offers ?? throw new ArgumentNullException(nameof(offers));
            _printFiles = printFiles ?? throw new ArgumentNullException(nameof(printFiles));
            _printLinks = printLinks ?? throw new ArgumentNullException(nameof(printLinks));
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _artworkService = artworkService ?? throw new ArgumentNullException(nameof(artworkService));
            _collectionService = collectionService ?? throw new ArgumentNullException(nameof(collectionService));
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        // collection : identifiant (« 7 ») ou slug (« horizons »)
        public async Task<IEnumerable<ArtworkViewModel>> GetArtworksAsync(string? collection, bool includeDrafts)
        {
            int? collectionId = null;
            if (!string.IsNullOrWhiteSpace(collection))
            {
                if (int.TryParse(collection, out var id)) collectionId = id;
                else
                {
                    var match = (await _collectionService.GetCollectionsAsync())
                        .FirstOrDefault(c => string.Equals(c.Slug, collection, StringComparison.OrdinalIgnoreCase));
                    if (match == null) return Enumerable.Empty<ArtworkViewModel>();
                    collectionId = match.Id;
                }
            }
            return await WithFromPricesAsync((await _artworkService.GetArtworksAsync(collectionId, includeDrafts)).ToList());
        }

        public async Task<ArtworkViewModel?> GetArtworkByIdAsync(int id, bool includeDrafts)
            => await VisibleAsync(await _artworkService.GetArtworkByIdAsync(id), includeDrafts);

        public async Task<ArtworkViewModel?> GetArtworkBySlugAsync(string slug, bool includeDrafts)
            => await VisibleAsync(await _artworkService.GetArtworkBySlugAsync(slug), includeDrafts);

        private async Task<ArtworkViewModel?> VisibleAsync(Artwork? artwork, bool includeDrafts)
            => artwork == null || (!artwork.IsOnSite && !includeDrafts) ? null : (await WithFromPricesAsync(new List<Artwork> { artwork }))[0];

        /// <summary>
        /// Fiches publiques avec leur « À partir de » (FromPrice) : même calcul que GET …/offer (OfferContext.Build).
        /// Coûts et réglages lus une seule fois pour toute la liste (pas de requête par œuvre).
        /// </summary>
        private async Task<List<ArtworkViewModel>> WithFromPricesAsync(List<Artwork> artworks)
        {
            var views = artworks.Select(a => WithThumbnails(_mapper.Map<ArtworkViewModel>(a))).ToList();
            if (artworks.Count == 0) return views;
            var offers = await _offers.LoadAsync();
            for (var i = 0; i < artworks.Count; i++) views[i].FromPrice = offers.FromPrice(artworks[i]);
            return views;
        }

        /// <summary>Vignettes déjà générées de l'image (aucune : liste vide, le site garde imagePath).</summary>
        private ArtworkViewModel WithThumbnails(ArtworkViewModel view)
        {
            view.ImageThumbnails = _thumbnails?.List(view.ImagePath)?.ToList() ?? new List<ThumbnailViewModel>();
            return view;
        }

        public async Task<OperationResult<ArtworkViewModel>> AddArtworkAsync(ArtworkRequest request)
        {
            var check = await ValidateAsync(request, null);
            if (check != null) return check;
            if (request.IsPublished) return OperationResult<ArtworkViewModel>.Invalid(NoImageToPublish);

            var artwork = _mapper.Map<Artwork>(request);
            artwork.Technique = string.IsNullOrWhiteSpace(request.Technique) ? null : request.Technique.Trim();
            artwork.Slug = await UniqueSlugAsync(request.Title!, null);
            var saved = await _artworkService.AddArtworkAsync(artwork);

            _logger.LogInformation("Œuvre {Id} créée ({Slug}).", saved.Id, saved.Slug);
            return OperationResult<ArtworkViewModel>.Ok(_mapper.Map<ArtworkViewModel>(saved));
        }

        public async Task<OperationResult<ArtworkViewModel>> UpdateArtworkAsync(ArtworkRequest request)
        {
            var current = await _artworkService.GetArtworkByIdAsync(request.Id);
            if (current == null) return OperationResult<ArtworkViewModel>.NotFound("Œuvre introuvable.");
            var check = await ValidateAsync(request, request.Id);
            if (check != null) return check;
            if (request.IsPublished && current.ImagePath == null) return OperationResult<ArtworkViewModel>.Invalid(NoImageToPublish);

            var artwork = _mapper.Map<Artwork>(request);
            artwork.Technique = string.IsNullOrWhiteSpace(request.Technique) ? null : request.Technique.Trim();
            // Le lien de l'œuvre ne change que si son titre change (les liens partagés restent valides sinon).
            artwork.Slug = string.Equals(current.Title, request.Title, StringComparison.Ordinal)
                ? current.Slug
                : await UniqueSlugAsync(request.Title!, request.Id);
            var updated = await _artworkService.UpdateArtworkAsync(artwork);

            return updated == null
                ? OperationResult<ArtworkViewModel>.NotFound("Œuvre introuvable.")
                : OperationResult<ArtworkViewModel>.Ok(_mapper.Map<ArtworkViewModel>(updated));
        }

        public async Task<OperationResult<bool>> DeleteArtworkAsync(int id)
        {
            var artwork = await _artworkService.GetArtworkByIdAsync(id);
            if (artwork == null) return OperationResult<bool>.NotFound("Œuvre introuvable.");

            var deleted = await _artworkService.DeleteArtworkAsync(id);
            if (deleted)
            {
                _storage.DeleteImage(artwork.ImagePath);
                _thumbnails?.Delete(artwork.ImagePath);
                _printFiles.Delete(artwork.PrintFilePath);
                _signedFiles?.DeleteAll(id);
                _logger.LogWarning("Œuvre {Id} supprimée.", id);
            }
            return OperationResult<bool>.Ok(deleted);
        }

        public async Task<OperationResult<ArtworkViewModel>> UpdateImageAsync(int id, ArtworkImageUploadRequest request)
        {
            var artwork = await _artworkService.GetArtworkByIdAsync(id);
            if (artwork == null) return OperationResult<ArtworkViewModel>.NotFound("Œuvre introuvable.");

            string newPath;
            try
            {
                newPath = await _storage.SaveImageAsync(request.File!, "artworks");
            }
            catch (ImageValidationException ex)
            {
                return OperationResult<ArtworkViewModel>.Invalid(ex.Message);
            }

            Artwork? updated;
            try
            {
                updated = await _artworkService.SetArtworkImageAsync(id, newPath, request.Alt?.Trim(),
                    FramingHelper.TryParseRequest(request.Framing) is { } f ? FramingHelper.Serialize(f) : null,
                    request.Width, request.Height);
            }
            catch
            {
                _storage.DeleteImage(newPath);   // échec en base : pas de fichier orphelin
                throw;
            }
            if (artwork.ImagePath != newPath)
            {
                _storage.DeleteImage(artwork.ImagePath);
                _thumbnails?.Delete(artwork.ImagePath);
            }

            // Vignettes de la nouvelle image (une image à la fois). Un échec n'annule pas l'envoi : le site garde imagePath.
            if (_thumbnails != null)
            {
                try { await _thumbnails.EnsureAsync(newPath); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Vignettes de l'œuvre {Id} non créées : l'image pleine taille reste utilisée.", id);
                }
            }

            _logger.LogInformation("Image de l'œuvre {Id} remplacée.", id);
            return OperationResult<ArtworkViewModel>.Ok(WithThumbnails(_mapper.Map<ArtworkViewModel>(updated)));
        }

        public async Task<OperationResult<ArtworkViewModel>> UpdatePrintFileAsync(int id, IFormFile file, CancellationToken ct = default)
        {
            var artwork = await _artworkService.GetArtworkByIdAsync(id);
            if (artwork == null) return OperationResult<ArtworkViewModel>.NotFound("Œuvre introuvable.");

            StoredPrintFile stored;
            try
            {
                stored = await _printFiles.SaveAsync(file, ct);
            }
            catch (ImageValidationException ex)
            {
                return OperationResult<ArtworkViewModel>.Invalid(ex.Message);
            }

            // Le fichier HD doit être la même œuvre que l'image du site : mêmes proportions (à 2 % près).
            if (artwork.ImageWidth is > 0 && artwork.ImageHeight is > 0)
            {
                var web = (double)artwork.ImageWidth.Value / artwork.ImageHeight.Value;
                var hd = (double)stored.Width / stored.Height;
                if (Math.Abs(hd / web - 1) > 0.02)
                {
                    _printFiles.Delete(stored.RelativePath);
                    return OperationResult<ArtworkViewModel>.Invalid(
                        $"Les proportions du fichier HD ({stored.Width} × {stored.Height}) ne correspondent pas à l'image de l'œuvre ({artwork.ImageWidth} × {artwork.ImageHeight}).");
                }
            }

            Artwork? updated;
            try
            {
                updated = await _artworkService.SetPrintFileAsync(id, stored.RelativePath, stored.Width, stored.Height, stored.Bytes);
            }
            catch
            {
                _printFiles.Delete(stored.RelativePath);
                throw;
            }
            if (artwork.PrintFilePath != stored.RelativePath) _printFiles.Delete(artwork.PrintFilePath);
            // Tout remplacement réussi du HD, même sous le même nom : les fichiers signés tirés de l'ancien HD ne lui
            // correspondent plus (un remplacement se juge par l'empreinte, jamais par le nom ; Verify contrôle aussi la source).
            _signedFiles?.DeleteAll(id);

            _logger.LogInformation("Fichier d'impression de l'œuvre {Id} : {Width}×{Height}.", id, stored.Width, stored.Height);
            return OperationResult<ArtworkViewModel>.Ok(_mapper.Map<ArtworkViewModel>(updated));
        }

        public async Task<OperationResult<ArtworkViewModel>> DeletePrintFileAsync(int id)
        {
            var artwork = await _artworkService.GetArtworkByIdAsync(id);
            if (artwork == null) return OperationResult<ArtworkViewModel>.NotFound("Œuvre introuvable.");
            var updated = await _artworkService.SetPrintFileAsync(id, null, null, null, null);
            _printFiles.Delete(artwork.PrintFilePath);
            _signedFiles?.DeleteAll(id);
            return OperationResult<ArtworkViewModel>.Ok(_mapper.Map<ArtworkViewModel>(updated));
        }

        public async Task<OperationResult<object>> GetPrintFileLinkAsync(int id)
        {
            var artwork = await _artworkService.GetArtworkByIdAsync(id);
            if (artwork == null) return OperationResult<object>.NotFound("Œuvre introuvable.");
            if (artwork.PrintFilePath == null) return OperationResult<object>.Invalid("Cette œuvre n'a pas de fichier d'impression.");
            var lifetime = TimeSpan.FromMinutes(15);
            return OperationResult<object>.Ok(new { url = _printLinks.CreateUrl(id, lifetime), expiresAt = DateTime.UtcNow.Add(lifetime) });
        }

        public async Task<OperationResult<ArtworkViewModel>> UpdateImageSettingsAsync(int id, ImageSettingsRequest request)
        {
            var artwork = await _artworkService.GetArtworkByIdAsync(id);
            if (artwork == null) return OperationResult<ArtworkViewModel>.NotFound("Œuvre introuvable.");
            if (artwork.ImagePath == null) return OperationResult<ArtworkViewModel>.Invalid("Cette œuvre n'a pas encore d'image.");

            var updated = await _artworkService.SetArtworkImageAsync(id, artwork.ImagePath, request.Alt?.Trim(),
                FramingHelper.Serialize(request.Framing), null, null);
            return OperationResult<ArtworkViewModel>.Ok(_mapper.Map<ArtworkViewModel>(updated));
        }

        public async Task<OperationResult<bool>> ReorderAsync(ReorderRequest request)
        {
            if (request.CollectionId is not int collectionId || await _collectionService.GetCollectionByIdAsync(collectionId) == null)
                return OperationResult<bool>.Invalid("La collection choisie n'existe pas.");
            await _artworkService.ReorderAsync(collectionId, request.Ids.Distinct().ToList());
            return OperationResult<bool>.Ok(true);
        }

        private async Task<OperationResult<ArtworkViewModel>?> ValidateAsync(ArtworkRequest request, int? id)
        {
            if (string.IsNullOrEmpty(SlugHelper.ToSlug(request.Title)))
                return OperationResult<ArtworkViewModel>.Invalid("Le titre de l'œuvre est invalide.");
            if (await _collectionService.GetCollectionByIdAsync(request.CollectionId) == null)
                return OperationResult<ArtworkViewModel>.Invalid("La collection choisie n'existe pas.");
            return null;
        }

        // « Dunes d'or » → « dunes-d-or », puis « dunes-d-or-2 » si déjà pris.
        private async Task<string> UniqueSlugAsync(string title, int? exceptId)
        {
            var baseSlug = SlugHelper.ToSlug(title);
            var slug = baseSlug;
            for (var i = 2; await _artworkService.SlugExistsAsync(slug, exceptId); i++) slug = $"{baseSlug}-{i}";
            return slug;
        }
    }
}
