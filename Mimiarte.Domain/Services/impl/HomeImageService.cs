using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Domain.Services.impl
{
    public class HomeImageService : IHomeImageService
    {
        private readonly IHomeImageRepository _homeImageRepository;

        public HomeImageService(IHomeImageRepository homeImageRepository)
        {
            _homeImageRepository = homeImageRepository ?? throw new ArgumentNullException(nameof(homeImageRepository));
        }

        public Task<IEnumerable<HomeImage>> GetHomeImagesAsync() => _homeImageRepository.GetHomeImagesAsync();

        public Task<HomeImage?> GetHomeImageByKeyAsync(string key) => _homeImageRepository.GetHomeImageByKeyAsync(key);

        public Task<HomeImage> SaveHomeImageAsync(HomeImage model)
        {
            if (!HomeImageKeys.IsValid(model.Key))
                throw new ArgumentException($"Emplacement d'image inconnu : {model.Key}");
            return _homeImageRepository.SaveHomeImageAsync(model);
        }
    }
}
