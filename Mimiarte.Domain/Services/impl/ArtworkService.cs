using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Domain.Services.impl
{
    public class ArtworkService : IArtworkService
    {
        private readonly IArtworkRepository _artworkRepository;

        public ArtworkService(IArtworkRepository artworkRepository)
        {
            _artworkRepository = artworkRepository ?? throw new ArgumentNullException(nameof(artworkRepository));
        }

        public Task<IEnumerable<Artwork>> GetArtworksAsync(int? collectionId, bool includeDrafts) => _artworkRepository.GetArtworksAsync(collectionId, includeDrafts);

        public Task<Artwork?> GetArtworkByIdAsync(int id) => _artworkRepository.GetArtworkByIdAsync(id);

        public Task<Artwork?> GetArtworkBySlugAsync(string slug) => _artworkRepository.GetArtworkBySlugAsync(slug);

        public Task<bool> SlugExistsAsync(string slug, int? exceptId) => _artworkRepository.SlugExistsAsync(slug, exceptId);

        public Task<Artwork> AddArtworkAsync(Artwork model) => _artworkRepository.AddArtworkAsync(model);

        public Task<Artwork?> UpdateArtworkAsync(Artwork model) => _artworkRepository.UpdateArtworkAsync(model);

        public Task<bool> DeleteArtworkAsync(int id) => _artworkRepository.DeleteArtworkAsync(id);

        public Task<Artwork?> SetArtworkImageAsync(int id, string? path, string? alt, string? framing, int? width, int? height)
            => _artworkRepository.SetArtworkImageAsync(id, path, alt, framing, width, height);

        public Task<Artwork?> SetPrintFileAsync(int id, string? path, int? width, int? height, long? bytes)
            => _artworkRepository.SetPrintFileAsync(id, path, width, height, bytes);

        public Task ReorderAsync(int collectionId, IReadOnlyList<int> ids) => _artworkRepository.ReorderAsync(collectionId, ids);
        public Task<bool> SetHonoredAsync(int id, bool on) => _artworkRepository.SetHonoredAsync(id, on);
    }
}
