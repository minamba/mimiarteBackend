using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Services
{
    public interface IThemeService
    {
        Task<IEnumerable<Theme>> GetThemesAsync();
        Task<Theme?> GetThemeByIdAsync(int id);
        Task<Theme> AddThemeAsync(Theme model);
        Task<Theme?> UpdateThemeAsync(Theme model);
        Task<bool> DeleteThemeAsync(int id);
    }
}
