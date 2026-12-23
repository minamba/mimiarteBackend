using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Dal.Repositories
{
    public class ShippingRateRepository : IShippingRateRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public ShippingRateRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task<IReadOnlyList<ShippingRate>> GetAllAsync(CancellationToken ct = default)
            => await _context.ShippingRates.AsNoTracking().OrderBy(r => r.Country).ThenBy(r => r.Tier).ToListAsync(ct);

        public async Task SaveAsync(IReadOnlyList<ShippingRate> rates, IReadOnlyList<ShippingRateChange> changes, CancellationToken ct = default)
        {
            await using var tx = _context.Database.IsRelational() ? await _context.Database.BeginTransactionAsync(ct) : null;
            foreach (var rate in rates)
            {
                var row = await _context.ShippingRates.FirstOrDefaultAsync(r => r.Country == rate.Country && r.Tier == rate.Tier, ct);
                if (row == null) _context.ShippingRates.Add(rate.Clone());
                else _context.Entry(row).CurrentValues.SetValues(rate);
            }
            foreach (var c in changes) { c.Id = 0; _context.ShippingRateChanges.Add(c); }
            await _context.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
        }

        public async Task<IReadOnlyList<ShippingRateChange>> ListChangesAsync(int max, CancellationToken ct = default)
            => await _context.ShippingRateChanges.AsNoTracking().OrderByDescending(c => c.At).ThenByDescending(c => c.Id).Take(max).ToListAsync(ct);

        public async Task<ShippingImportRun> AddImportAsync(ShippingImportRun run, CancellationToken ct = default)
        {
            _context.ShippingImportRuns.Add(run);
            await _context.SaveChangesAsync(ct);
            _context.Entry(run).State = EntityState.Detached;
            return run;
        }

        public async Task<ShippingImportRun?> GetImportAsync(int id, CancellationToken ct = default)
            => await _context.ShippingImportRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);

        public async Task UpdateImportAsync(ShippingImportRun run, CancellationToken ct = default)
        {
            var row = await _context.ShippingImportRuns.FirstOrDefaultAsync(r => r.Id == run.Id, ct);
            if (row == null) return;
            _context.Entry(row).CurrentValues.SetValues(run);
            await _context.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyList<ShippingImportRun>> ListImportsAsync(int max, CancellationToken ct = default)
            => await _context.ShippingImportRuns.AsNoTracking().OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(max).ToListAsync(ct);
    }
}
