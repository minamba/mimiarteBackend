using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Ventes par œuvre, lues dans les commandes payées (page « Best-sellers »).</summary>
    public class BestSellerRepository : IBestSellerRepository
    {
        private static readonly string[] Excluded = { OrderStatuses.PendingPayment, OrderStatuses.Cancelled, OrderStatuses.Refunded };
        private readonly MimiarteDatabaseContext _context;

        public BestSellerRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task<IReadOnlyList<ArtworkSales>> GetSalesSinceAsync(DateTime since, CancellationToken ct = default)
        {
            var published = _context.Artworks.Where(a => a.IsPublished).Select(a => a.Id);
            return await _context.OrderItems
                .Where(i => i.Order != null && i.Order.PaidAt != null && i.Order.PaidAt >= since && !Excluded.Contains(i.Order.Status))
                .Where(i => published.Contains(i.ArtworkId))
                .GroupBy(i => i.ArtworkId)
                .Select(g => new ArtworkSales(g.Key, g.Sum(i => i.Quantity), g.Max(i => i.Order!.PaidAt!.Value)))
                .ToListAsync(ct);
        }
    }
}
