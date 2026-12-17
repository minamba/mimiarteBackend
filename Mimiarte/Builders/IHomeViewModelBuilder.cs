using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;

namespace Mimiarte.Api.Builders
{
    public interface IHomeViewModelBuilder
    {
        /// <summary>Tous les emplacements d'images de l'accueil (y compris ceux encore par défaut).</summary>
        Task<IEnumerable<HomeImageViewModel>> GetHomeImagesAsync();
        Task<OperationResult<HomeImageViewModel>> UpdateHomeImageAsync(string key, ImageUploadRequest request);
        Task<OperationResult<HomeImageViewModel>> UpdateHomeImageSettingsAsync(string key, ImageSettingsRequest request);
        Task<OperationResult<HomeImageViewModel>> ResetHomeImageAsync(string key);
    }
}
