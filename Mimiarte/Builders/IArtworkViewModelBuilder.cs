using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;

namespace Mimiarte.Api.Builders
{
    public interface IArtworkViewModelBuilder
    {
        Task<IEnumerable<ArtworkViewModel>> GetArtworksAsync(string? collection, bool includeDrafts);
        Task<ArtworkViewModel?> GetArtworkByIdAsync(int id, bool includeDrafts);
        Task<ArtworkViewModel?> GetArtworkBySlugAsync(string slug, bool includeDrafts);
        Task<OperationResult<ArtworkViewModel>> AddArtworkAsync(ArtworkRequest request);
        Task<OperationResult<ArtworkViewModel>> UpdateArtworkAsync(ArtworkRequest request);
        Task<OperationResult<bool>> DeleteArtworkAsync(int id);
        Task<OperationResult<ArtworkViewModel>> UpdateImageAsync(int id, ArtworkImageUploadRequest request);
        Task<OperationResult<ArtworkViewModel>> UpdateImageSettingsAsync(int id, ImageSettingsRequest request);

        /// <summary>Fichier d'impression HD (stockage privé) : envoi, suppression, lien de téléchargement temporaire (admin).</summary>
        Task<OperationResult<ArtworkViewModel>> UpdatePrintFileAsync(int id, IFormFile file, CancellationToken ct = default);
        Task<OperationResult<ArtworkViewModel>> DeletePrintFileAsync(int id);
        Task<OperationResult<object>> GetPrintFileLinkAsync(int id);
        Task<OperationResult<bool>> ReorderAsync(ReorderRequest request);
    }
}
