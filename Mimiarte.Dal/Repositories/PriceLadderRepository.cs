using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Pricing;

namespace Mimiarte.Dal.Repositories
{
    public class PriceLadderRepository : IPriceLadderRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public PriceLadderRepository(MimiarteDatabaseContext context) => _context = context;

        public Task<List<PriceLadderEntry>> AllAsync(CancellationToken ct = default)
            => _context.PriceLadder.AsNoTracking().OrderBy(e => e.Ratio).ThenBy(e => e.Finish).ThenBy(e => e.Id).ToListAsync(ct);

        public async Task SaveAsync(IReadOnlyList<PriceLadderEntry> changed, IReadOnlyList<PriceLadderEntry> added,
                                    IReadOnlyList<PriceLadderChange> history, CancellationToken ct = default)
        {
            await using var tx = _context.Database.IsRelational() ? await _context.Database.BeginTransactionAsync(ct) : null;
            foreach (var e in changed)
            {
                var row = await _context.PriceLadder.FirstOrDefaultAsync(r => r.Id == e.Id, ct)
                          ?? throw new InvalidOperationException($"ligne de grille {e.Id} introuvable");
                row.Price = e.Price; row.UpdatedAt = e.UpdatedAt; row.UpdatedBy = e.UpdatedBy;   // seul le prix change
            }
            var newIds = new List<(PriceLadderEntry Added, PriceLadderEntry Row)>();
            foreach (var e in added)
            {
                var row = new PriceLadderEntry { Ratio = e.Ratio, Support = e.Support, Finish = e.Finish, Size = e.Size, WidthCm = e.WidthCm,
                                                 HeightCm = e.HeightCm, Price = e.Price, UpdatedAt = e.UpdatedAt, UpdatedBy = e.UpdatedBy };
                _context.PriceLadder.Add(row); newIds.Add((e, row));
            }
            await _context.SaveChangesAsync(ct);   // ids des lignes nouvelles
            foreach (var c in history)
            {
                var n = newIds.FirstOrDefault(x => x.Added.Ratio == c.Ratio && x.Added.Finish == c.Finish && x.Added.Size == c.Size);
                if (n.Row != null) c.EntryId = n.Row.Id;
                c.Id = 0; _context.PriceLadderChanges.Add(c);
            }
            await _context.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
        }

        public Task<List<PriceLadderChange>> HistoryAsync(int take, CancellationToken ct = default)
            => _context.PriceLadderChanges.AsNoTracking().OrderByDescending(c => c.At).ThenByDescending(c => c.Id).Take(take).ToListAsync(ct);
    }
}
