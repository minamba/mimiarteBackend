using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using CollectionModel = Mimiarte.Domain.Models.Collection;

namespace Mimiarte.Dal.Repositories
{
    public class CollectionRepository : ICollectionRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public CollectionRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<IEnumerable<CollectionModel>> GetCollectionsAsync()
        {
            return await _context.Collections
                .AsNoTracking()
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new CollectionModel
                {
                    Id = c.Id,
                    Slug = c.Slug,
                    Name = c.Name,
                    Description = c.Description,
                    SortOrder = c.SortOrder,
                    CoverImagePath = c.CoverImagePath,
                    CoverAlt = c.CoverAlt,
                    CoverFraming = c.CoverFraming,
                    CreatedAt = c.CreatedAt,
                    IsShowcase = c.IsShowcase,
                    IsPublished = c.IsPublished,
                    ThemeCount = c.Themes.Count,
                    ArtworkCount = c.Artworks.Count(a => a.IsPublished),
                })
                .ToListAsync();
        }

        public async Task<CollectionModel?> GetCollectionByIdAsync(int id)
        {
            return await _context.Collections
                .AsNoTracking()
                .Where(c => c.Id == id)
                .Select(c => new CollectionModel
                {
                    Id = c.Id,
                    Slug = c.Slug,
                    Name = c.Name,
                    Description = c.Description,
                    SortOrder = c.SortOrder,
                    CoverImagePath = c.CoverImagePath,
                    CoverAlt = c.CoverAlt,
                    CoverFraming = c.CoverFraming,
                    CreatedAt = c.CreatedAt,
                    IsShowcase = c.IsShowcase,
                    IsPublished = c.IsPublished,
                    ThemeCount = c.Themes.Count,
                    ArtworkCount = c.Artworks.Count(a => a.IsPublished),
                })
                .FirstOrDefaultAsync();
        }

        public async Task<CollectionModel> AddCollectionAsync(CollectionModel model)
        {
            // Une nouvelle collection passe EN TÊTE (choix de l'utilisateur, 2026-12-16) : les autres reculent d'une place,
            // dans une même transaction ; l'ordre est renuméroté 1, 2, 3… sans trou.
            await using var tx = await _context.Database.BeginTransactionAsync();
            var others = await _context.Collections.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
            for (var i = 0; i < others.Count; i++) others[i].SortOrder = i + 2;

            var entity = new Collection
            {
                Slug = model.Slug,
                Name = model.Name,
                Description = model.Description,
                SortOrder = 1,
                CreatedAt = DateTime.UtcNow,
            };

            _context.Collections.Add(entity);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();
            model.SortOrder = entity.SortOrder;

            model.Id = entity.Id;
            model.CreatedAt = entity.CreatedAt;
            return model;
        }

        public async Task<CollectionModel?> UpdateCollectionAsync(CollectionModel model)
        {
            var entity = await _context.Collections.FirstOrDefaultAsync(c => c.Id == model.Id);
            if (entity == null) return null;

            if (model.Slug != null) entity.Slug = model.Slug;
            if (model.Name != null) entity.Name = model.Name;
            if (model.Description != null) entity.Description = model.Description;
            if (model.SortOrder != null) entity.SortOrder = model.SortOrder;

            await _context.SaveChangesAsync();
            return await GetCollectionByIdAsync(entity.Id);
        }

        public async Task<CollectionModel?> SetCollectionCoverAsync(int id, string? path, string? alt, string? framing)
        {
            var entity = await _context.Collections.FirstOrDefaultAsync(c => c.Id == id);
            if (entity == null) return null;

            entity.CoverImagePath = path;
            entity.CoverAlt = path == null ? null : alt;
            entity.CoverFraming = path == null ? null : framing;
            await _context.SaveChangesAsync();
            return await GetCollectionByIdAsync(id);
        }

        public async Task<bool> DeleteCollectionAsync(int id)
        {
            var entity = await _context.Collections.FirstOrDefaultAsync(c => c.Id == id);
            if (entity == null) return false;

            _context.Collections.Remove(entity);
            await _context.SaveChangesAsync();
            return true;
        }

        /// <summary>Met cette collection en vitrine de l'accueil (les autres en sortent) ; on = false : plus aucune vitrine.</summary>
        public async Task<bool> SetShowcaseAsync(int id, bool on)
        {
            var entities = await _context.Collections.ToListAsync();
            if (entities.All(e => e.Id != id)) return false;
            foreach (var e in entities) e.IsShowcase = on && e.Id == id;
            await _context.SaveChangesAsync();
            return true;
        }

        /// <summary>Publie ou dépublie la collection (ses œuvres suivent sur le site public).</summary>
        public async Task<bool> SetPublishedAsync(int id, bool on)
        {
            var entity = await _context.Collections.FirstOrDefaultAsync(c => c.Id == id);
            if (entity == null) return false;
            entity.IsPublished = on;
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task ReorderAsync(IReadOnlyList<int> ids)
        {
            var entities = await _context.Collections.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
            var ordered = ids.Select(id => entities.FirstOrDefault(e => e.Id == id)).OfType<Collection>()
                .Concat(entities.Where(e => !ids.Contains(e.Id))).ToList();
            for (var i = 0; i < ordered.Count; i++) ordered[i].SortOrder = i + 1;
            await _context.SaveChangesAsync();
        }
    }
}
