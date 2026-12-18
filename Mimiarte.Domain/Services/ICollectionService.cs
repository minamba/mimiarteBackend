using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Services
{
    public interface ICollectionService
    {
        Task<IEnumerable<Collection>> GetCollectionsAsync();
        Task<Collection?> GetCollectionByIdAsync(int id);
        Task<Collection> AddCollectionAsync(Collection model);
        Task<Collection?> UpdateCollectionAsync(Collection model);
        Task<bool> DeleteCollectionAsync(int id);
        Task<Collection?> SetCollectionCoverAsync(int id, string? path, string? alt, string? framing);
        Task ReorderAsync(IReadOnlyList<int> ids);
        Task<bool> SetShowcaseAsync(int id, bool on);
        Task<bool> SetPublishedAsync(int id, bool on);
    }
}
