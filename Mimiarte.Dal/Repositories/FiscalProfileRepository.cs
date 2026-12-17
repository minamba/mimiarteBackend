using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using FiscalProfileModel = Mimiarte.Domain.Pricing.FiscalProfile;
using MarketProfileModel = Mimiarte.Domain.Pricing.MarketProfile;

namespace Mimiarte.Dal.Repositories
{
    public class FiscalProfileRepository : IFiscalProfileRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public FiscalProfileRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task<FiscalProfileModel?> GetCurrentAsync()
        {
            var row = await _context.FiscalProfiles.AsNoTracking().OrderByDescending(f => f.Id).FirstOrDefaultAsync();
            return row == null ? null : ToModel(row);
        }

        public async Task<FiscalProfileModel> AddAsync(FiscalProfileModel profile)
        {
            var row = new FiscalProfile
            {
                Status = profile.Status,
                VatFranchise = profile.VatFranchise,
                SocialContributionRate = profile.SocialContributionRate,
                ChangedAt = DateTime.UtcNow,
                ChangedBy = profile.ChangedBy,
            };
            _context.FiscalProfiles.Add(row);
            await _context.SaveChangesAsync();
            return ToModel(row);
        }

        public async Task<IReadOnlyList<FiscalProfileModel>> GetHistoryAsync(int count)
        {
            var rows = await _context.FiscalProfiles.AsNoTracking().OrderByDescending(f => f.Id).Take(count).ToListAsync();
            return rows.Select(ToModel).ToList();
        }

        public async Task<MarketProfileModel?> GetMarketAsync()
        {
            var row = await _context.MarketProfiles.AsNoTracking().OrderByDescending(m => m.Id).FirstOrDefaultAsync();
            return row == null ? null : new MarketProfileModel
            {
                Id = row.Id, PaperAnchor = row.PaperAnchor, CanvasAnchor = row.CanvasAnchor,
                ChangedAt = DateTime.SpecifyKind(row.ChangedAt, DateTimeKind.Utc), ChangedBy = row.ChangedBy,
            };
        }

        public async Task<MarketProfileModel> AddMarketAsync(MarketProfileModel profile)
        {
            var row = new MarketProfile { PaperAnchor = profile.PaperAnchor, CanvasAnchor = profile.CanvasAnchor, ChangedAt = DateTime.UtcNow, ChangedBy = profile.ChangedBy };
            _context.MarketProfiles.Add(row);
            await _context.SaveChangesAsync();
            profile.Id = row.Id;
            profile.ChangedAt = row.ChangedAt;
            return profile;
        }

        private static FiscalProfileModel ToModel(FiscalProfile f) => new()
        {
            Id = f.Id,
            Status = f.Status,
            VatFranchise = f.VatFranchise,
            SocialContributionRate = f.SocialContributionRate,
            ChangedAt = DateTime.SpecifyKind(f.ChangedAt, DateTimeKind.Utc),
            ChangedBy = f.ChangedBy,
        };
    }
}
