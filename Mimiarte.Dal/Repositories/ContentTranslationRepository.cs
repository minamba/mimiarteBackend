using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Translations;
using Model = Mimiarte.Domain.Translations.ContentTranslation;

namespace Mimiarte.Dal.Repositories
{
    public class ContentTranslationRepository : IContentTranslationRepository
    {
        private readonly MimiarteDatabaseContext _context;
        public ContentTranslationRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task<IReadOnlyDictionary<(int EntityId, string Field), string>> GetAsync(string kind, IEnumerable<int> ids, string lang, CancellationToken ct = default)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new Dictionary<(int, string), string>();
            var rows = await _context.ContentTranslations.AsNoTracking()
                .Where(t => t.Kind == kind && t.Lang == lang && list.Contains(t.EntityId))
                .Select(t => new { t.EntityId, t.Field, t.Value })
                .ToListAsync(ct);
            return rows.ToDictionary(r => (r.EntityId, r.Field), r => r.Value);
        }

        public async Task<IReadOnlyList<Model>> GetAllAsync(string kind, int entityId, CancellationToken ct = default)
            => await _context.ContentTranslations.AsNoTracking()
                .Where(t => t.Kind == kind && t.EntityId == entityId)
                .OrderBy(t => t.Lang).ThenBy(t => t.Field)
                .Select(t => new Model
                {
                    Id = t.Id, Kind = t.Kind, EntityId = t.EntityId, Lang = t.Lang, Field = t.Field, Value = t.Value,
                    IsManual = t.IsManual, SourceHash = t.SourceHash, UpdatedAt = t.UpdatedAt,
                })
                .ToListAsync(ct);

        public async Task SaveAsync(IEnumerable<Model> items, CancellationToken ct = default)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            var kind = list[0].Kind;
            var ids = list.Select(i => i.EntityId).Distinct().ToList();
            var existing = await _context.ContentTranslations
                .Where(t => t.Kind == kind && ids.Contains(t.EntityId))
                .ToListAsync(ct);
            foreach (var i in list)
            {
                var row = existing.FirstOrDefault(t => t.EntityId == i.EntityId && t.Lang == i.Lang && t.Field == i.Field);
                if (row == null)
                {
                    row = new Entities.ContentTranslation { Kind = i.Kind, EntityId = i.EntityId, Lang = i.Lang, Field = i.Field };
                    _context.ContentTranslations.Add(row);
                    existing.Add(row);
                }
                row.Value = i.Value.Length > 4000 ? i.Value[..4000] : i.Value;
                row.IsManual = i.IsManual;
                row.SourceHash = i.SourceHash;
                row.UpdatedAt = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(ct);
        }

        public async Task DeleteAsync(string kind, int entityId, CancellationToken ct = default)
            => await _context.ContentTranslations.Where(t => t.Kind == kind && t.EntityId == entityId).ExecuteDeleteAsync(ct);
    }
}
