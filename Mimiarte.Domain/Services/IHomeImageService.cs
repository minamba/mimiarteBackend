using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Services
{
    public interface IHomeImageService
    {
        Task<IEnumerable<HomeImage>> GetHomeImagesAsync();
        Task<HomeImage?> GetHomeImageByKeyAsync(string key);
        Task<HomeImage> SaveHomeImageAsync(HomeImage model);
    }
}
