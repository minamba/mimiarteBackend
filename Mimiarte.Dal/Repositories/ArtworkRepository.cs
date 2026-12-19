using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using ArtworkModel = Mimiarte.Domain.Models.Artwork;

namespace Mimiarte.Dal.Repositories
{
    public class ArtworkRepository : IArtworkRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public ArtworkRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        private static IQueryable<ArtworkModel> Project(IQueryable<Artwork> query) => query.Select(a => new ArtworkModel
        {
            Id = a.Id,
            CollectionId = a.CollectionId,
            CollectionSlug = a.Collection.Slug,
            CollectionName = a.Collection.Name,
            Slug = a.Slug,
            Title = a.Title,
            Description = a.Description,
            Technique = a.Technique,
            Price = a.Price,
            IsPublished = a.IsPublished,
            CollectionPublished = a.Collection.IsPublished,
            SortOrder = a.SortOrder,
            ImagePath = a.ImagePath,
            ImageAlt = a.ImageAlt,
            ImageFraming = a.ImageFraming,
            ImageWidth = a.ImageWidth,
            ImageHeight = a.ImageHeight,
            PrintFilePath = a.PrintFilePath,
            PrintWidth = a.PrintWidth,
            PrintHeight = a.PrintHeight,
            PrintBytes = a.PrintBytes,
            CreatedAt = a.CreatedAt,
            UpdatedAt = a.UpdatedAt,
            PublishedAt = a.PublishedAt,
            IsFeatured = a.IsFeatured,
            IsHonored = a.IsHonored,
        });

        public async Task<IEnumerable<ArtworkModel>> GetArtworksAsync(int? collectionId, bool includeDrafts)
        {
            var query = _context.Artworks.AsNoTracking();
            if (collectionId != null) query = query.Where(a => a.CollectionId == collectionId);
            // Site public : œuvre en ligne ET collection en ligne (une collection dépubliée cache toutes ses œuvres).
            if (!includeDrafts) query = query.Where(a => a.IsPublished && a.Collection.IsPublished);
            return await Project(query.OrderBy(a => a.CollectionId).ThenBy(a => a.SortOrder).ThenBy(a => a.Title)).ToListAsync();
        }

        public async Task<ArtworkModel?> GetArtworkByIdAsync(int id)
            => await Project(_context.Artworks.AsNoTracking().Where(a => a.Id == id)).FirstOrDefaultAsync();

        public async Task<ArtworkModel?> GetArtworkBySlugAsync(string slug)
            => await Project(_context.Artworks.AsNoTracking().Where(a => a.Slug == slug)).FirstOrDefaultAsync();

        public async Task<bool> SlugExistsAsync(string slug, int? exceptId)
            => await _context.Artworks.AnyAsync(a => a.Slug == slug && (exceptId == null || a.Id != exceptId));

        public async Task<ArtworkModel> AddArtworkAsync(ArtworkModel model)
        {
            var entity = new Artwork
            {
                CollectionId = model.CollectionId,
                Slug = model.Slug,
                Title = model.Title,
                Description = model.Description,
                Technique = model.Technique,
                Price = model.Price,
                IsPublished = model.IsPublished,
                PublishedAt = model.IsPublished ? DateTime.UtcNow : null,
                IsFeatured = model.IsFeatured,
                SortOrder = model.SortOrder ?? 0,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };
            _context.Artworks.Add(entity);
            await _context.SaveChangesAsync();
            return (await GetArtworkByIdAsync(entity.Id))!;
        }

        public async Task<ArtworkModel?> UpdateArtworkAsync(ArtworkModel model)
        {
            var entity = await _context.Artworks.FirstOrDefaultAsync(a => a.Id == model.Id);
            if (entity == null) return null;

            entity.CollectionId = model.CollectionId;
            entity.Slug = model.Slug;
            entity.Title = model.Title;
            entity.Description = model.Description;
            entity.Technique = model.Technique;
            entity.Price = model.Price;
            entity.IsPublished = model.IsPublished;
            // Première mise en ligne : date gardée ensuite (une œuvre dépubliée puis republiée ne redevient pas « nouvelle »).
            if (model.IsPublished && entity.PublishedAt == null) entity.PublishedAt = DateTime.UtcNow;
            entity.IsFeatured = model.IsFeatured;
            entity.SortOrder = model.SortOrder ?? entity.SortOrder;
            entity.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return await GetArtworkByIdAsync(entity.Id);
        }

        public async Task<bool> DeleteArtworkAsync(int id)
        {
            var entity = await _context.Artworks.FirstOrDefaultAsync(a => a.Id == id);
            if (entity == null) return false;
            _context.Artworks.Remove(entity);
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<ArtworkModel?> SetArtworkImageAsync(int id, string? path, string? alt, string? framing, int? width, int? height)
        {
            var entity = await _context.Artworks.FirstOrDefaultAsync(a => a.Id == id);
            if (entity == null) return null;

            entity.ImagePath = path;
            entity.ImageAlt = path == null ? null : alt;
            entity.ImageFraming = path == null ? null : framing;
            if (path == null) { entity.ImageWidth = null; entity.ImageHeight = null; }
            else if (width > 0 && height > 0) { entity.ImageWidth = width; entity.ImageHeight = height; }
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return await GetArtworkByIdAsync(id);
        }

        public async Task<ArtworkModel?> SetPrintFileAsync(int id, string? path, int? width, int? height, long? bytes)
        {
            var entity = await _context.Artworks.FirstOrDefaultAsync(a => a.Id == id);
            if (entity == null) return null;
            entity.PrintFilePath = path;
            entity.PrintWidth = path == null ? null : width;
            entity.PrintHeight = path == null ? null : height;
            entity.PrintBytes = path == null ? null : bytes;
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return await GetArtworkByIdAsync(id);
        }

        /// <summary>Met cette œuvre à l'honneur (les autres n'y sont plus) ; on = false : plus aucune œuvre à l'honneur.
        /// Jamais modifié par la mise à jour normale d'une œuvre (le formulaire ne le connaît pas).</summary>
        public async Task<bool> SetHonoredAsync(int id, bool on)
        {
            if (!await _context.Artworks.AnyAsync(a => a.Id == id)) return false;
            var entities = await _context.Artworks.Where(a => a.Id == id || a.IsHonored).ToListAsync();
            foreach (var e in entities) e.IsHonored = on && e.Id == id;
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task ReorderAsync(int collectionId, IReadOnlyList<int> ids)
        {
            var entities = await _context.Artworks.Where(a => a.CollectionId == collectionId)
                .OrderBy(a => a.SortOrder).ThenBy(a => a.Title).ToListAsync();
            // Les œuvres listées d'abord, dans l'ordre reçu ; les autres gardent leur ordre relatif à la suite.
            var ordered = ids.Select(id => entities.FirstOrDefault(e => e.Id == id)).OfType<Artwork>()
                .Concat(entities.Where(e => !ids.Contains(e.Id))).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].SortOrder == i + 1) continue;
                ordered[i].SortOrder = i + 1;
                ordered[i].UpdatedAt = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync();
        }
    }
}
