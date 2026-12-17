using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;

namespace Mimiarte.Api.Builders
{
    public interface ICollectionViewModelBuilder
    {
        Task<IEnumerable<CollectionViewModel>> GetCollectionsAsync();
        Task<CollectionViewModel?> GetCollectionByIdAsync(int id);
        Task<OperationResult<CollectionViewModel>> AddCollectionAsync(CollectionRequest model);
        Task<OperationResult<CollectionViewModel>> UpdateCollectionAsync(CollectionRequest model);
        Task<OperationResult<bool>> DeleteCollectionAsync(int id);
        Task<OperationResult<CollectionViewModel>> UpdateCoverAsync(int id, ImageUploadRequest request);
        Task<OperationResult<CollectionViewModel>> UpdateCoverSettingsAsync(int id, ImageSettingsRequest request);
        Task<OperationResult<CollectionViewModel>> RemoveCoverAsync(int id);
        Task<OperationResult<bool>> ReorderAsync(ReorderRequest request);
    }
}
