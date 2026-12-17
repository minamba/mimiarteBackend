using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using ThemeModel = Mimiarte.Domain.Models.Theme;

namespace Mimiarte.Dal.Repositories
{
    public class ThemeRepository : IThemeRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public ThemeRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<IEnumerable<ThemeModel>> GetThemesAsync()
        {
            var entities = await _context.Themes
                .AsNoTracking()
                .Include(t => t.Collection)
                .OrderByDescending(t => t.UpdatedAt ?? t.CreatedAt)
                .ToListAsync();

            return entities.Select(ToModel);
        }

        public async Task<ThemeModel?> GetThemeByIdAsync(int id)
        {
            var entity = await _context.Themes
                .AsNoTracking()
                .Include(t => t.Collection)
                .FirstOrDefaultAsync(t => t.Id == id);

            return entity == null ? null : ToModel(entity);
        }

        public async Task<ThemeModel> AddThemeAsync(ThemeModel model)
        {
            var now = DateTime.UtcNow;
            var entity = new Theme
            {
                CollectionId = model.CollectionId,
                Name = model.Name,
                Slug = model.Slug,
                Description = model.Description,
                StylePrompt = model.StylePrompt,
                Palette = model.Palette,
                Technique = model.Technique,
                AvoidPrompt = model.AvoidPrompt,
                Directives = model.Directives,
                ArtworkCount = model.ArtworkCount ?? 12,
                CreatedAt = now,
                UpdatedAt = now,
            };

            _context.Themes.Add(entity);
            await _context.SaveChangesAsync();

            model.Id = entity.Id;
            return (await GetThemeByIdAsync(entity.Id))!;
        }

        public async Task<ThemeModel?> UpdateThemeAsync(ThemeModel model)
        {
            var entity = await _context.Themes.FirstOrDefaultAsync(t => t.Id == model.Id);
            if (entity == null) return null;

            if (model.CollectionId != null) entity.CollectionId = model.CollectionId;
            if (model.Name != null) entity.Name = model.Name;
            if (model.Slug != null) entity.Slug = model.Slug;
            if (model.Description != null) entity.Description = model.Description;
            if (model.StylePrompt != null) entity.StylePrompt = model.StylePrompt;
            if (model.Palette != null) entity.Palette = model.Palette;
            if (model.Technique != null) entity.Technique = model.Technique;
            if (model.AvoidPrompt != null) entity.AvoidPrompt = model.AvoidPrompt;
            if (model.Directives != null) entity.Directives = model.Directives;
            if (model.ArtworkCount != null) entity.ArtworkCount = model.ArtworkCount;
            entity.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return await GetThemeByIdAsync(entity.Id);
        }

        public async Task<bool> DeleteThemeAsync(int id)
        {
            var entity = await _context.Themes.FirstOrDefaultAsync(t => t.Id == id);
            if (entity == null) return false;

            _context.Themes.Remove(entity);
            await _context.SaveChangesAsync();
            return true;
        }

        private static ThemeModel ToModel(Theme t) => new()
        {
            Id = t.Id,
            CollectionId = t.CollectionId,
            CollectionName = t.Collection?.Name,
            Name = t.Name,
            Slug = t.Slug,
            Description = t.Description,
            StylePrompt = t.StylePrompt,
            Palette = t.Palette,
            Technique = t.Technique,
            AvoidPrompt = t.AvoidPrompt,
            Directives = t.Directives,
            ArtworkCount = t.ArtworkCount,
            CreatedAt = t.CreatedAt,
            UpdatedAt = t.UpdatedAt,
        };
    }
}
