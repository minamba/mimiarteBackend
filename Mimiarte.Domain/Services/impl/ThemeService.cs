using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Domain.Services.impl
{
    public class ThemeService : IThemeService
    {
        private readonly IThemeRepository _themeRepository;

        public ThemeService(IThemeRepository themeRepository)
        {
            _themeRepository = themeRepository ?? throw new ArgumentNullException(nameof(themeRepository));
        }

        public Task<IEnumerable<Theme>> GetThemesAsync() => _themeRepository.GetThemesAsync();

        public Task<Theme?> GetThemeByIdAsync(int id) => _themeRepository.GetThemeByIdAsync(id);

        public Task<Theme> AddThemeAsync(Theme model) => _themeRepository.AddThemeAsync(model);

        public Task<Theme?> UpdateThemeAsync(Theme model) => _themeRepository.UpdateThemeAsync(model);

        public Task<bool> DeleteThemeAsync(int id) => _themeRepository.DeleteThemeAsync(id);
    }
}
