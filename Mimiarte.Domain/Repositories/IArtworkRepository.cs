using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Repositories
{
    public interface IArtworkRepository
    {
        /// <summary>Œuvres, éventuellement d'une seule collection ; brouillons inclus seulement si demandé (admin).</summary>
        Task<IEnumerable<Artwork>> GetArtworksAsync(int? collectionId, bool includeDrafts);
        Task<Artwork?> GetArtworkByIdAsync(int id);
        Task<Artwork?> GetArtworkBySlugAsync(string slug);
        Task<bool> SlugExistsAsync(string slug, int? exceptId);
        Task<Artwork> AddArtworkAsync(Artwork model);
        Task<Artwork?> UpdateArtworkAsync(Artwork model);
        Task<bool> DeleteArtworkAsync(int id);
        /// <summary>Définit (ou retire si path = null) l'image de l'œuvre.</summary>
        Task<Artwork?> SetArtworkImageAsync(int id, string? path, string? alt, string? framing, int? width, int? height);

        /// <summary>Fichier d'impression HD (path null = retiré). Null si l'œuvre n'existe pas.</summary>
        Task<Artwork?> SetPrintFileAsync(int id, string? path, int? width, int? height, long? bytes);
        /// <summary>Ordre d'accrochage d'une collection : ids dans l'ordre voulu (les autres œuvres suivent).</summary>
        Task ReorderAsync(int collectionId, IReadOnlyList<int> ids);
        Task<bool> SetHonoredAsync(int id, bool on);
    }
}
