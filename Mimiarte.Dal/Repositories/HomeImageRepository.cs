using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using HomeImageModel = Mimiarte.Domain.Models.HomeImage;

namespace Mimiarte.Dal.Repositories
{
    public class HomeImageRepository : IHomeImageRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public HomeImageRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<IEnumerable<HomeImageModel>> GetHomeImagesAsync()
        {
            var entities = await _context.HomeImages.AsNoTracking().ToListAsync();
            return entities.Select(ToModel);
        }

        public async Task<HomeImageModel?> GetHomeImageByKeyAsync(string key)
        {
            var entity = await _context.HomeImages.AsNoTracking().FirstOrDefaultAsync(h => h.Key == key);
            return entity == null ? null : ToModel(entity);
        }

        public async Task<HomeImageModel> SaveHomeImageAsync(HomeImageModel model)
        {
            var entity = await _context.HomeImages.FirstOrDefaultAsync(h => h.Key == model.Key);
            if (entity == null)
            {
                entity = new HomeImage { Key = model.Key };
                _context.HomeImages.Add(entity);
            }

            entity.ImagePath = model.ImagePath;
            entity.AltText = model.ImagePath == null ? null : model.AltText;
            entity.Framing = model.Framing;
            entity.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return ToModel(entity);
        }

        private static HomeImageModel ToModel(HomeImage h) => new()
        {
            Id = h.Id,
            Key = h.Key,
            ImagePath = h.ImagePath,
            AltText = h.AltText,
            Framing = h.Framing,
            UpdatedAt = h.UpdatedAt,
        };
    }
}
