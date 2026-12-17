using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using PrintCostModel = Mimiarte.Domain.Pricing.PrintCost;
using PriceImportModel = Mimiarte.Domain.Pricing.PriceImport;

namespace Mimiarte.Dal.Repositories
{
    public class PrintCostRepository : IPrintCostRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public PrintCostRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<IReadOnlyList<PrintCostModel>> GetAsync(string provider)
        {
            var rows = await _context.PrintCosts.AsNoTracking()
                .Where(c => c.Provider == provider)
                .OrderBy(c => c.Support).ThenBy(c => c.Framed).ThenBy(c => c.CostCents)
                .ToListAsync();
            return rows.Select(ToModel).ToList();
        }

        public async Task<(int Added, int Updated)> UpsertImportedAsync(string provider, IReadOnlyList<PrintCostModel> costs)
        {
            var now = DateTime.UtcNow;
            var existing = await _context.PrintCosts.Where(c => c.Provider == provider).ToListAsync();
            var byKey = existing.ToDictionary(c => PrintCostModel.PrintCostKey(c.Support, c.Size, c.Framed));
            int added = 0, updated = 0;

            foreach (var cost in costs.GroupBy(c => c.Key).Select(g => g.First()))
            {
                if (byKey.TryGetValue(cost.Key, out var row))
                {
                    if (row.CostCents == cost.CostCents && row.ShippingCents == cost.ShippingCents) continue;
                    row.CostCents = cost.CostCents;
                    row.ShippingCents = cost.ShippingCents;
                    row.Source = "import";
                    row.UpdatedAt = now;   // MatCents (saisi à la main) n'est jamais écrasé
                    updated++;
                }
                else
                {
                    _context.PrintCosts.Add(new PrintCost
                    {
                        Provider = provider,
                        Support = cost.Support.ToLowerInvariant(),
                        Size = cost.Size.ToLowerInvariant(),
                        Framed = cost.Framed,
                        CostCents = cost.CostCents,
                        ShippingCents = cost.ShippingCents,
                        MatCents = cost.MatCents,
                        Source = "import",
                        UpdatedAt = now,
                    });
                    added++;
                }
            }

            await _context.SaveChangesAsync();
            return (added, updated);
        }

        public async Task<PrintCostModel?> UpdateAsync(int id, int costCents, int shippingCents, int matCents)
        {
            var row = await _context.PrintCosts.FirstOrDefaultAsync(c => c.Id == id);
            if (row == null) return null;
            row.CostCents = costCents;
            row.ShippingCents = shippingCents;
            row.MatCents = matCents;
            row.Source = "manuel";
            row.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return ToModel(row);
        }

        public async Task<PriceImportModel> AddImportAsync(PriceImportModel import)
        {
            var row = new PriceImport
            {
                Provider = import.Provider,
                Trigger = import.Trigger,
                StartedAt = import.StartedAt,
                FinishedAt = import.FinishedAt,
                Success = import.Success,
                Added = import.Added,
                Updated = import.Updated,
                Message = import.Message,
            };
            _context.PriceImports.Add(row);
            await _context.SaveChangesAsync();
            import.Id = row.Id;
            return import;
        }

        public async Task<IReadOnlyList<PriceImportModel>> GetImportsAsync(string provider, int count)
        {
            var rows = await _context.PriceImports.AsNoTracking()
                .Where(i => i.Provider == provider)
                .OrderByDescending(i => i.StartedAt)
                .Take(count)
                .ToListAsync();
            return rows.Select(i => new PriceImportModel
            {
                Id = i.Id, Provider = i.Provider, Trigger = i.Trigger, StartedAt = i.StartedAt, FinishedAt = i.FinishedAt,
                Success = i.Success, Added = i.Added, Updated = i.Updated, Message = i.Message,
            }).ToList();
        }

        private static PrintCostModel ToModel(PrintCost c) => new()
        {
            Id = c.Id,
            Provider = c.Provider,
            Support = c.Support,
            Size = c.Size,
            Framed = c.Framed,
            CostCents = c.CostCents,
            ShippingCents = c.ShippingCents,
            MatCents = c.MatCents,
            Source = c.Source,
            UpdatedAt = c.UpdatedAt,
        };
    }
}
