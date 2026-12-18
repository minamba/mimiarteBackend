using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Domain.Services.impl
{
    public class CollectionService : ICollectionService
    {
        private readonly ICollectionRepository _collectionRepository;

        public CollectionService(ICollectionRepository collectionRepository)
        {
            _collectionRepository = collectionRepository ?? throw new ArgumentNullException(nameof(collectionRepository));
        }

        public Task<IEnumerable<Collection>> GetCollectionsAsync() => _collectionRepository.GetCollectionsAsync();

        public Task<Collection?> GetCollectionByIdAsync(int id) => _collectionRepository.GetCollectionByIdAsync(id);

        public Task<Collection> AddCollectionAsync(Collection model) => _collectionRepository.AddCollectionAsync(model);

        public Task<Collection?> UpdateCollectionAsync(Collection model) => _collectionRepository.UpdateCollectionAsync(model);

        public Task<bool> DeleteCollectionAsync(int id) => _collectionRepository.DeleteCollectionAsync(id);

        public Task<Collection?> SetCollectionCoverAsync(int id, string? path, string? alt, string? framing) => _collectionRepository.SetCollectionCoverAsync(id, path, alt, framing);

        public Task ReorderAsync(IReadOnlyList<int> ids) => _collectionRepository.ReorderAsync(ids);
        public Task<bool> SetShowcaseAsync(int id, bool on) => _collectionRepository.SetShowcaseAsync(id, on);
        public Task<bool> SetPublishedAsync(int id, bool on) => _collectionRepository.SetPublishedAsync(id, on);
    }
}
