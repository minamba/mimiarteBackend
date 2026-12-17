using AutoMapper;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Builders.impl
{
    public class HomeViewModelBuilder : IHomeViewModelBuilder
    {
        private readonly IMapper _mapper;
        private readonly IHomeImageService _homeImageService;
        private readonly IFileStorageService _storage;
        private readonly ILogger<HomeViewModelBuilder> _logger;

        public HomeViewModelBuilder(IMapper mapper, IHomeImageService homeImageService, IFileStorageService storage, ILogger<HomeViewModelBuilder> logger)
        {
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _homeImageService = homeImageService ?? throw new ArgumentNullException(nameof(homeImageService));
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<IEnumerable<HomeImageViewModel>> GetHomeImagesAsync()
        {
            var saved = (await _homeImageService.GetHomeImagesAsync()).ToDictionary(h => h.Key!);
            // Renvoie toujours tous les emplacements, dans un ordre fixe.
            return HomeImageKeys.All.Select(key => saved.TryGetValue(key, out var image)
                ? _mapper.Map<HomeImageViewModel>(image)
                : new HomeImageViewModel { Key = key });
        }

        public async Task<OperationResult<HomeImageViewModel>> UpdateHomeImageAsync(string key, ImageUploadRequest request)
        {
            if (!HomeImageKeys.IsValid(key))
                return OperationResult<HomeImageViewModel>.NotFound("Emplacement d'image inconnu.");

            string newPath;
            try
            {
                newPath = await _storage.SaveImageAsync(request.File!, "home");
            }
            catch (ImageValidationException ex)
            {
                return OperationResult<HomeImageViewModel>.Invalid(ex.Message);
            }

            var previous = await _homeImageService.GetHomeImageByKeyAsync(key);
            HomeImage saved;
            try
            {
                saved = await _homeImageService.SaveHomeImageAsync(new HomeImage
                {
                    Key = key,
                    ImagePath = newPath,
                    AltText = request.Alt?.Trim(),
                    Framing = FramingHelper.TryParseRequest(request.Framing) is { } f ? FramingHelper.Serialize(f) : null,
                });
            }
            catch
            {
                _storage.DeleteImage(newPath);   // échec en base : on ne laisse pas de fichier orphelin
                throw;
            }

            // L'ancienne image n'est plus utilisée : supprimée pour ne pas encombrer le serveur.
            if (previous?.ImagePath != newPath) _storage.DeleteImage(previous?.ImagePath);
            _logger.LogInformation("Image d'accueil « {Key} » remplacée.", key);
            return OperationResult<HomeImageViewModel>.Ok(_mapper.Map<HomeImageViewModel>(saved));
        }

        public async Task<OperationResult<HomeImageViewModel>> UpdateHomeImageSettingsAsync(string key, ImageSettingsRequest request)
        {
            if (!HomeImageKeys.IsValid(key))
                return OperationResult<HomeImageViewModel>.NotFound("Emplacement d'image inconnu.");

            // Le cadrage s'applique aussi à l'image par défaut (ImagePath null) : l'image reste la même.
            var current = await _homeImageService.GetHomeImageByKeyAsync(key);
            var saved = await _homeImageService.SaveHomeImageAsync(new HomeImage
            {
                Key = key,
                ImagePath = current?.ImagePath,
                AltText = request.Alt?.Trim(),
                Framing = FramingHelper.Serialize(request.Framing),
            });

            _logger.LogInformation("Cadrage de l'image d'accueil « {Key} » mis à jour.", key);
            return OperationResult<HomeImageViewModel>.Ok(_mapper.Map<HomeImageViewModel>(saved));
        }

        public async Task<OperationResult<HomeImageViewModel>> ResetHomeImageAsync(string key)
        {
            if (!HomeImageKeys.IsValid(key))
                return OperationResult<HomeImageViewModel>.NotFound("Emplacement d'image inconnu.");

            var previous = await _homeImageService.GetHomeImageByKeyAsync(key);
            var saved = await _homeImageService.SaveHomeImageAsync(new HomeImage { Key = key, ImagePath = null, Framing = null });
            _storage.DeleteImage(previous?.ImagePath);

            _logger.LogInformation("Image d'accueil « {Key} » remise par défaut.", key);
            return OperationResult<HomeImageViewModel>.Ok(_mapper.Map<HomeImageViewModel>(saved));
        }
    }
}
