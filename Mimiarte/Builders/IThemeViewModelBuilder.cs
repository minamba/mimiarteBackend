using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;

namespace Mimiarte.Api.Builders
{
    public interface IThemeViewModelBuilder
    {
        Task<IEnumerable<ThemeViewModel>> GetThemesAsync();
        Task<ThemeViewModel?> GetThemeByIdAsync(int id);
        Task<OperationResult<ThemeViewModel>> AddThemeAsync(ThemeRequest model);
        Task<OperationResult<ThemeViewModel>> UpdateThemeAsync(ThemeRequest model);
        Task<bool> DeleteThemeAsync(int id);
    }
}
