using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Ambience;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Dal.Repositories
{
    public class AmbientSoundRepository : IAmbientSoundRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public AmbientSoundRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task<IReadOnlyList<AmbientSoundRecord>> GetAllAsync(CancellationToken ct = default)
            => (await _context.AmbientSounds.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(ct)).Select(ToModel).ToList();

        public async Task<AmbientSoundRecord?> GetByIdAsync(int id, CancellationToken ct = default)
            => (await _context.AmbientSounds.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)) is { } s ? ToModel(s) : null;

        public async Task<AmbientSoundRecord?> GetBySha256Async(string sha256, CancellationToken ct = default)
            => (await _context.AmbientSounds.AsNoTracking().FirstOrDefaultAsync(s => s.Sha256 == sha256, ct)) is { } s ? ToModel(s) : null;

        public async Task<AmbientSoundRecord> AddAsync(AmbientSoundRecord record, CancellationToken ct = default)
        {
            var row = new AmbientSound
            {
                Name = record.Name, FilePath = record.FilePath, ContentType = record.ContentType, Bytes = record.Bytes,
                Sha256 = record.Sha256, CreatedAt = DateTime.UtcNow,
            };
            _context.AmbientSounds.Add(row);
            await _context.SaveChangesAsync(ct);
            return ToModel(row);
        }

        public async Task<AmbientSoundRecord?> RenameAsync(int id, string name, CancellationToken ct = default)
        {
            var row = await _context.AmbientSounds.FirstOrDefaultAsync(s => s.Id == id, ct);
            if (row == null) return null;
            row.Name = name;
            await _context.SaveChangesAsync(ct);
            return ToModel(row);
        }

        public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
        {
            var row = await _context.AmbientSounds.FirstOrDefaultAsync(s => s.Id == id, ct);
            if (row == null) return false;
            _context.AmbientSounds.Remove(row);
            await _context.SaveChangesAsync(ct);
            return true;
        }

        public async Task<IReadOnlyDictionary<int, int>> GetAssignmentsAsync(CancellationToken ct = default)
            => await _context.CollectionAmbientSounds.AsNoTracking().ToDictionaryAsync(a => a.CollectionId, a => a.SoundId, ct);

        public async Task SetAssignmentAsync(int collectionId, int? soundId, CancellationToken ct = default)
        {
            var row = await _context.CollectionAmbientSounds.FirstOrDefaultAsync(a => a.CollectionId == collectionId, ct);
            if (soundId == null)
            {
                if (row != null) _context.CollectionAmbientSounds.Remove(row);
            }
            else if (row == null)
            {
                _context.CollectionAmbientSounds.Add(new CollectionAmbientSound { CollectionId = collectionId, SoundId = soundId.Value, UpdatedAt = DateTime.UtcNow });
            }
            else
            {
                row.SoundId = soundId.Value;
                row.UpdatedAt = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(ct);
        }

        public async Task<AmbientSoundRecord?> GetForCollectionAsync(int collectionId, CancellationToken ct = default)
            => await _context.CollectionAmbientSounds.AsNoTracking().Where(a => a.CollectionId == collectionId)
                .Select(a => a.Sound!).Select(s => new AmbientSoundRecord
                {
                    Id = s.Id, Name = s.Name, FilePath = s.FilePath, ContentType = s.ContentType, Bytes = s.Bytes, Sha256 = s.Sha256, CreatedAt = s.CreatedAt,
                }).FirstOrDefaultAsync(ct);

        private static AmbientSoundRecord ToModel(AmbientSound s) => new()
        {
            Id = s.Id, Name = s.Name, FilePath = s.FilePath, ContentType = s.ContentType, Bytes = s.Bytes, Sha256 = s.Sha256, CreatedAt = s.CreatedAt,
        };
    }
}
