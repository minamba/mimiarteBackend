using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Repositories
{
    public interface IHomeImageRepository
    {
        Task<IEnumerable<HomeImage>> GetHomeImagesAsync();
        Task<HomeImage?> GetHomeImageByKeyAsync(string key);
        /// <summary>Crée l'emplacement s'il n'existe pas, sinon le met à jour (path null = image par défaut).</summary>
        Task<HomeImage> SaveHomeImageAsync(HomeImage model);
    }
}
