using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Services
{
    public interface IArtworkService
    {
        Task<IEnumerable<Artwork>> GetArtworksAsync(int? collectionId, bool includeDrafts);
        Task<Artwork?> GetArtworkByIdAsync(int id);
        Task<Artwork?> GetArtworkBySlugAsync(string slug);
        Task<bool> SlugExistsAsync(string slug, int? exceptId);
        Task<Artwork> AddArtworkAsync(Artwork model);
        Task<Artwork?> UpdateArtworkAsync(Artwork model);
        Task<bool> DeleteArtworkAsync(int id);
        Task<Artwork?> SetArtworkImageAsync(int id, string? path, string? alt, string? framing, int? width, int? height);
        Task<Artwork?> SetPrintFileAsync(int id, string? path, int? width, int? height, long? bytes);
        Task ReorderAsync(int collectionId, IReadOnlyList<int> ids);
        /// <summary>« À l'honneur » : une seule œuvre à la fois ; on = false la retire.</summary>
        Task<bool> SetHonoredAsync(int id, bool on);
    }
}
