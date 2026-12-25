using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Site;

namespace Mimiarte.Dal.Repositories
{
    public class SiteModeRepository : ISiteModeRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public SiteModeRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task<SiteModeSetting?> GetCurrentAsync()
        {
            var row = await _context.SiteModes.AsNoTracking().OrderByDescending(m => m.Id).FirstOrDefaultAsync();
            return row == null ? null : ToModel(row);
        }

        public async Task<SiteModeSetting> AddAsync(SiteModeSetting setting)
        {
            var row = new SiteMode
            {
                Mode = setting.Mode,
                Message = string.IsNullOrWhiteSpace(setting.Message) ? null : setting.Message.Trim(),
                ReopenAt = setting.ReopenAt.HasValue ? DateTime.SpecifyKind(setting.ReopenAt.Value, DateTimeKind.Utc) : null,
                ChangedAt = DateTime.UtcNow,
                ChangedBy = setting.ChangedBy,
                WaitingRoomEnabled = setting.WaitingRoomEnabled,
                WaitingRoomCapacity = setting.WaitingRoomCapacity,
            };
            _context.SiteModes.Add(row);
            await _context.SaveChangesAsync();
            return ToModel(row);
        }

        public async Task<IReadOnlyList<SiteModeSetting>> GetHistoryAsync(int count)
        {
            var rows = await _context.SiteModes.AsNoTracking().OrderByDescending(m => m.Id).Take(count).ToListAsync();
            return rows.Select(ToModel).ToList();
        }

        private static SiteModeSetting ToModel(SiteMode r) => new()
        {
            Id = r.Id,
            Mode = r.Mode,
            Message = r.Message,
            ReopenAt = r.ReopenAt.HasValue ? DateTime.SpecifyKind(r.ReopenAt.Value, DateTimeKind.Utc) : null,
            ChangedAt = DateTime.SpecifyKind(r.ChangedAt, DateTimeKind.Utc),
            ChangedBy = r.ChangedBy,
            WaitingRoomEnabled = r.WaitingRoomEnabled,
            WaitingRoomCapacity = r.WaitingRoomCapacity,
        };
    }
}
