using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Exhibitions;
using Mimiarte.Domain.Repositories;
using Npgsql;

namespace Mimiarte.Dal.Repositories
{
    public class ExhibitionRepository : IExhibitionRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public ExhibitionRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task<IReadOnlyList<ExhibitionRecord>> GetAllAsync(CancellationToken ct = default)
            => (await _context.Exhibitions.AsNoTracking().OrderBy(e => e.Id).ToListAsync(ct)).Select(ToModel).ToList();

        public async Task<ExhibitionRecord?> GetByIdAsync(int id, CancellationToken ct = default)
            => await _context.Exhibitions.AsNoTracking().Where(e => e.Id == id).Select(e => ToModel(e)).FirstOrDefaultAsync(ct);

        public async Task<ExhibitionRecord?> GetByCodeAsync(string code, CancellationToken ct = default)
            => await _context.Exhibitions.AsNoTracking().Where(e => e.Code == code).Select(e => ToModel(e)).FirstOrDefaultAsync(ct);

        public async Task<ExhibitionRecord> AddAsync(ExhibitionRecord record, CancellationToken ct = default)
        {
            var row = new Exhibition();
            Copy(record, row);
            row.CreatedAt = Utc(record.CreatedAt);
            _context.Exhibitions.Add(row);
            await SaveAsync(ct);
            return ToModel(row);
        }

        public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
        {
            var row = await _context.Exhibitions.FirstOrDefaultAsync(e => e.Id == id, ct);
            if (row == null) return false;
            _context.Exhibitions.Remove(row);
            await SaveAsync(ct);
            return true;
        }

        public async Task<ExhibitionRecord?> UpdateAsync(ExhibitionRecord record, CancellationToken ct = default)
        {
            var row = await _context.Exhibitions.FirstOrDefaultAsync(e => e.Id == record.Id, ct);
            if (row == null) return null;
            Copy(record, row);
            await SaveAsync(ct);
            return ToModel(row);
        }

        public async Task<CollectionExhibitionSettingsRecord?> GetCollectionSettingsAsync(int collectionId, CancellationToken ct = default)
            => await _context.CollectionExhibitionSettings.AsNoTracking().Where(s => s.CollectionId == collectionId)
                .Select(s => new CollectionExhibitionSettingsRecord { CollectionId = s.CollectionId, ExhibitionId = s.ExhibitionId, SettingsJson = s.SettingsJson, UpdatedAt = s.UpdatedAt })
                .FirstOrDefaultAsync(ct);

        public async Task<IReadOnlyList<CollectionExhibitionSettingsRecord>> GetAllCollectionSettingsAsync(CancellationToken ct = default)
            => await _context.CollectionExhibitionSettings.AsNoTracking()
                .Select(s => new CollectionExhibitionSettingsRecord { CollectionId = s.CollectionId, ExhibitionId = s.ExhibitionId, SettingsJson = s.SettingsJson, UpdatedAt = s.UpdatedAt })
                .ToListAsync(ct);

        public async Task<CollectionExhibitionSettingsRecord> SaveCollectionExhibitionAsync(int collectionId, int? exhibitionId, CancellationToken ct = default)
        {
            var row = await _context.CollectionExhibitionSettings.FirstOrDefaultAsync(s => s.CollectionId == collectionId, ct);
            if (row == null)
            {
                row = new CollectionExhibitionSettings { CollectionId = collectionId, SettingsJson = "{}" };
                _context.CollectionExhibitionSettings.Add(row);
            }
            row.ExhibitionId = exhibitionId;
            row.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return new CollectionExhibitionSettingsRecord { CollectionId = row.CollectionId, ExhibitionId = row.ExhibitionId, SettingsJson = row.SettingsJson, UpdatedAt = row.UpdatedAt };
        }

        public async Task<CollectionExhibitionSettingsRecord> SaveCollectionSettingsAsync(int collectionId, string settingsJson, CancellationToken ct = default)
        {
            var row = await _context.CollectionExhibitionSettings.FirstOrDefaultAsync(s => s.CollectionId == collectionId, ct);
            if (row == null)
            {
                row = new CollectionExhibitionSettings { CollectionId = collectionId };
                _context.CollectionExhibitionSettings.Add(row);
            }
            row.SettingsJson = settingsJson;
            row.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return new CollectionExhibitionSettingsRecord { CollectionId = row.CollectionId, ExhibitionId = row.ExhibitionId, SettingsJson = row.SettingsJson, UpdatedAt = row.UpdatedAt };
        }

        // Les index uniques filtrés de la base sont le dernier rempart (deux publications simultanées, par exemple).
        private async Task SaveAsync(CancellationToken ct)
        {
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
            {
                _context.ChangeTracker.Clear();
                throw pg.ConstraintName switch
                {
                    "ix_exhibitions_une_dediee_publiee_par_collection" => new ExhibitionConflictException(
                        ExhibitionErrors.AlreadyPublished, "La collection a déjà une exposition dédiée publiée.", ex),
                    "ix_exhibitions_un_seul_defaut" => new ExhibitionConflictException(
                        ExhibitionErrors.DefaultExists, "Une exposition par défaut existe déjà.", ex),
                    _ => new ExhibitionConflictException(
                        ExhibitionErrors.InvalidImport, "Une exposition porte déjà ce code ou ce slug.", ex),
                };
            }
        }

        private static void Copy(ExhibitionRecord r, Exhibition row)
        {
            row.Code = r.Code;
            row.Slug = r.Slug;
            row.TitleJson = r.TitleJson;
            row.CollectionId = r.CollectionId;
            row.IsDefault = r.IsDefault;
            row.Status = r.Status;
            row.SceneKind = r.SceneKind;
            row.SceneUrl = r.SceneUrl;
            row.ThumbnailPath = r.ThumbnailPath;
            row.ConfigJson = r.ConfigJson;
            row.ConfigVersion = r.ConfigVersion;
            row.SettingsJson = r.SettingsJson;
            row.UpdatedAt = Utc(r.UpdatedAt);
            row.PublishedAt = r.PublishedAt.HasValue ? Utc(r.PublishedAt.Value) : null;
        }

        private static DateTime Utc(DateTime d) => d == default ? DateTime.UtcNow : DateTime.SpecifyKind(d, DateTimeKind.Utc);

        private static ExhibitionRecord ToModel(Exhibition e) => new()
        {
            Id = e.Id,
            Code = e.Code,
            Slug = e.Slug,
            TitleJson = e.TitleJson,
            CollectionId = e.CollectionId,
            IsDefault = e.IsDefault,
            Status = e.Status,
            SceneKind = e.SceneKind,
            SceneUrl = e.SceneUrl,
            ThumbnailPath = e.ThumbnailPath,
            ConfigJson = e.ConfigJson,
            ConfigVersion = e.ConfigVersion,
            SettingsJson = e.SettingsJson,
            CreatedAt = DateTime.SpecifyKind(e.CreatedAt, DateTimeKind.Utc),
            UpdatedAt = DateTime.SpecifyKind(e.UpdatedAt, DateTimeKind.Utc),
            PublishedAt = e.PublishedAt.HasValue ? DateTime.SpecifyKind(e.PublishedAt.Value, DateTimeKind.Utc) : null,
        };
    }
}
