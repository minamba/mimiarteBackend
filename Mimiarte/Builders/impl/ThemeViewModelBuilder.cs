using AutoMapper;
using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Builders.impl
{
    public class ThemeViewModelBuilder : IThemeViewModelBuilder
    {
        private readonly IMapper _mapper;
        private readonly IThemeService _themeService;
        private readonly ICollectionService _collectionService;
        private readonly ILogger<ThemeViewModelBuilder> _logger;

        public ThemeViewModelBuilder(
            IMapper mapper,
            IThemeService themeService,
            ICollectionService collectionService,
            ILogger<ThemeViewModelBuilder> logger)
        {
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
            _collectionService = collectionService ?? throw new ArgumentNullException(nameof(collectionService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<IEnumerable<ThemeViewModel>> GetThemesAsync()
        {
            var themes = await _themeService.GetThemesAsync();
            return _mapper.Map<IEnumerable<ThemeViewModel>>(themes);
        }

        public async Task<ThemeViewModel?> GetThemeByIdAsync(int id)
        {
            var theme = await _themeService.GetThemeByIdAsync(id);
            return theme == null ? null : _mapper.Map<ThemeViewModel>(theme);
        }

        public async Task<OperationResult<ThemeViewModel>> AddThemeAsync(ThemeRequest model)
        {
            var check = await ValidateAsync(model, isUpdate: false);
            if (check != null) return check;

            var theme = _mapper.Map<Theme>(model);
            theme.Name = model.Name!.Trim();
            theme.Slug = SlugHelper.ToSlug(model.Name);
            var saved = await _themeService.AddThemeAsync(theme);

            _logger.LogInformation("Thème {Id} créé ({Slug}).", saved.Id, saved.Slug);
            return OperationResult<ThemeViewModel>.Ok(_mapper.Map<ThemeViewModel>(saved));
        }

        public async Task<OperationResult<ThemeViewModel>> UpdateThemeAsync(ThemeRequest model)
        {
            var check = await ValidateAsync(model, isUpdate: true);
            if (check != null) return check;

            var theme = _mapper.Map<Theme>(model);
            theme.Name = model.Name!.Trim();
            theme.Slug = SlugHelper.ToSlug(model.Name);
            var updated = await _themeService.UpdateThemeAsync(theme);

            return updated == null
                ? OperationResult<ThemeViewModel>.NotFound("Thème introuvable.")
                : OperationResult<ThemeViewModel>.Ok(_mapper.Map<ThemeViewModel>(updated));
        }

        public async Task<bool> DeleteThemeAsync(int id)
        {
            var deleted = await _themeService.DeleteThemeAsync(id);
            if (deleted) _logger.LogWarning("Thème {Id} supprimé.", id);
            return deleted;
        }

        /// <summary>Retourne une erreur si le thème est invalide, sinon null.</summary>
        private async Task<OperationResult<ThemeViewModel>?> ValidateAsync(ThemeRequest model, bool isUpdate)
        {
            var slug = SlugHelper.ToSlug(model.Name);
            if (string.IsNullOrEmpty(slug))
                return OperationResult<ThemeViewModel>.Invalid("Le nom du thème est invalide.");

            var collection = await _collectionService.GetCollectionByIdAsync(model.CollectionId ?? 0);
            if (collection == null)
                return OperationResult<ThemeViewModel>.Invalid("La collection choisie n'existe pas.");

            var themes = await _themeService.GetThemesAsync();
            if (isUpdate && themes.All(t => t.Id != model.Id))
                return OperationResult<ThemeViewModel>.NotFound("Thème introuvable.");
            if (themes.Any(t => t.Id != model.Id && string.Equals(t.Slug, slug, StringComparison.OrdinalIgnoreCase)))
                return OperationResult<ThemeViewModel>.Conflict("Un thème porte déjà ce nom.");

            return null;
        }
    }
}
