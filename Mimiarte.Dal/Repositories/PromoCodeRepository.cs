using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Promotions;
using Npgsql;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Codes promo sur PostgreSQL (tables promo_codes et promo_code_redemptions ; migration AddPromoCodes).</summary>
    public class PromoCodeRepository : IPromoCodeStore
    {
        private readonly MimiarteDatabaseContext _db;

        public PromoCodeRepository(MimiarteDatabaseContext db) => _db = db;

        // ------------------------------------------------------------------ codes

        public async Task<IReadOnlyList<PromoCode>> ListAsync(CancellationToken ct = default)
            => (await _db.PromoCodes.AsNoTracking().OrderByDescending(c => c.UpdatedAtUtc).ThenByDescending(c => c.Id).ToListAsync(ct)).Select(ToModel).ToList();

        public async Task<PromoCode?> GetAsync(int id, CancellationToken ct = default)
        {
            var row = await _db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
            return row is null ? null : ToModel(row);
        }

        public async Task<PromoCode?> GetByCodeAsync(string code, CancellationToken ct = default)
        {
            var row = await _db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, ct);
            return row is null ? null : ToModel(row);
        }

        public async Task<PromoCode?> SaveAsync(PromoCode code, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            if (await _db.PromoCodes.AnyAsync(c => c.Code == code.Code && c.Id != code.Id, ct)) return null;
            var row = code.Id == 0 ? null : await _db.PromoCodes.FirstOrDefaultAsync(c => c.Id == code.Id, ct);
            if (row is null) { row = new PromoCodeRow { CreatedAtUtc = now }; _db.PromoCodes.Add(row); }
            row.Code = code.Code;
            row.Description = string.IsNullOrWhiteSpace(code.Description) ? null : code.Description.Trim();
            row.Kind = code.Kind;
            row.Value = code.Value;
            row.Scope = code.Scope;
            row.TargetKeysJson = JsonSerializer.Serialize(code.TargetKeys);
            row.Stackable = code.Stackable;
            row.FirstOrderOnly = code.FirstOrderOnly;
            row.ShowInBanner = code.ShowInBanner && code.Scope != PromoCodeScopes.Customers;
            row.BannerLangs = string.Join(",", code.BannerLangs ?? Array.Empty<string>());
            row.UnlimitedPerPerson = code.UnlimitedPerPerson;
            row.MaxUses = code.MaxUses;
            row.StartsAtUtc = Utc(code.StartsAtUtc);
            row.EndsAtUtc = Utc(code.EndsAtUtc);
            row.Enabled = code.Enabled;
            row.UpdatedAtUtc = now;
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                _db.ChangeTracker.Clear();   // même code créé au même instant par un autre admin
                return null;
            }
            return ToModel(row);
        }

        public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
            => await _db.PromoCodes.Where(c => c.Id == id).ExecuteDeleteAsync(ct) > 0;

        // ------------------------------------------------------------------ utilisations

        /// <summary>Utilisations « vivantes » : payées, ou réservées et pas encore expirées.</summary>
        private IQueryable<PromoCodeRedemptionRow> Live(DateTime nowUtc)
            => _db.PromoCodeRedemptions.Where(r => r.Status == RedemptionStatuses.Used || (r.Status == RedemptionStatuses.Reserved && r.ExpiresAtUtc > nowUtc));

        public async Task<IReadOnlyDictionary<int, PromoCodeUsage>> UsageAsync(IReadOnlyCollection<int> codeIds, DateTime nowUtc, CancellationToken ct = default)
        {
            var now = Utc(nowUtc);
            var rows = await Live(now).AsNoTracking().Where(r => codeIds.Contains(r.CodeId))
                .GroupBy(r => r.CodeId)
                .Select(g => new { CodeId = g.Key, Used = g.Count(r => r.Status == RedemptionStatuses.Used), Reserved = g.Count(r => r.Status == RedemptionStatuses.Reserved) })
                .ToListAsync(ct);
            return rows.ToDictionary(r => r.CodeId, r => new PromoCodeUsage(r.Used, r.Reserved));
        }

        public Task<bool> UsedByPersonAsync(int codeId, int? customerId, string? emailKey, string? addressKey, DateTime nowUtc, CancellationToken ct = default)
            => SamePerson(Live(Utc(nowUtc)).Where(r => r.CodeId == codeId), customerId, emailKey, addressKey).AnyAsync(ct);

        private static IQueryable<PromoCodeRedemptionRow> SamePerson(IQueryable<PromoCodeRedemptionRow> q, int? customerId, string? emailKey, string? addressKey)
            => q.Where(r => (customerId != null && r.CustomerId == customerId)
                            || (emailKey != null && emailKey != "" && r.EmailKey == emailKey)
                            || (addressKey != null && addressKey != "" && r.AddressKey == addressKey));

        public async Task<bool> HasPaidOrderAsync(int? customerId, string? emailKey, string? country, string? postalCode, string? addressKey,
            int? excludeOrderId, CancellationToken ct = default)
        {
            var paid = _db.Orders.AsNoTracking().Where(o => o.PaidAt != null && (excludeOrderId == null || o.Id != excludeOrderId));
            if (customerId != null && await paid.AnyAsync(o => o.CustomerId == customerId, ct)) return true;
            if (!string.IsNullOrEmpty(emailKey) && await paid.AnyAsync(o => o.EmailKey == emailKey, ct)) return true;
            if (string.IsNullOrEmpty(addressKey) || string.IsNullOrWhiteSpace(country)) return false;

            // Adresse : pré-filtre SQL sur le pays et le code postal (sans espaces, tirets ni points), puis clé complète ici.
            var cc = country.Trim().ToUpperInvariant();
            var postal = PromoIdentity.PostalCode(postalCode);
            var candidates = await paid.Where(o => o.Country == cc)
                .Where(o => o.PostalCode.ToLower().Replace(" ", "").Replace("-", "").Replace(".", "") == postal)
                .Select(o => new { o.Country, o.PostalCode, o.AddressLine1 })
                .Take(2000).ToListAsync(ct);
            return candidates.Any(o => PromoIdentity.AddressKey(o.Country, o.PostalCode, o.AddressLine1) == addressKey);
        }

        public async Task<string?> TryReserveAsync(PromoRedemption r, int? maxUses, DateTime nowUtc, CancellationToken ct = default)
        {
            var now = Utc(nowUtc);
            // Transaction + verrou de la ligne du code (SELECT … FOR UPDATE) : deux paiements simultanés du même code passent
            // l'un après l'autre ; le second voit la réservation du premier (lecture validée) et peut être refusé.
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM promo_codes WHERE id = {r.CodeId} FOR UPDATE", ct);
            var codeRow = await _db.PromoCodes.Where(c => c.Id == r.CodeId && c.Enabled)
                .Select(c => new { c.UnlimitedPerPerson }).FirstOrDefaultAsync(ct);
            if (codeRow is null) return PromoCodeErrors.Unknown;

            if (maxUses is int max && await Live(now).CountAsync(x => x.CodeId == r.CodeId, ct) >= max)
                return PromoCodeErrors.Exhausted;
            if (!codeRow.UnlimitedPerPerson && await SamePerson(Live(now).Where(x => x.CodeId == r.CodeId && x.OrderId != r.OrderId), r.CustomerId, r.EmailKey, r.AddressKey).AnyAsync(ct))
                return PromoCodeErrors.AlreadyUsed;

            _db.PromoCodeRedemptions.Add(new PromoCodeRedemptionRow
            {
                CodeId = r.CodeId, OrderId = r.OrderId, OrderNumber = r.OrderNumber, CustomerId = r.CustomerId,
                EmailKey = r.EmailKey, AddressKey = r.AddressKey, CardFingerprint = r.CardFingerprint,
                Status = RedemptionStatuses.Reserved, DiscountCents = r.DiscountCents,
                CreatedAtUtc = now, ExpiresAtUtc = Utc(r.ExpiresAtUtc),
            });
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                _db.ChangeTracker.Clear();   // la commande a déjà une utilisation vivante
                return PromoCodeErrors.AlreadyUsed;
            }
            await tx.CommitAsync(ct);
            return null;
        }

        public Task SetExpiryAsync(int orderId, DateTime expiresAtUtc, CancellationToken ct = default)
        {
            var expires = Utc(expiresAtUtc);
            return _db.PromoCodeRedemptions.Where(r => r.OrderId == orderId && r.Status == RedemptionStatuses.Reserved)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAtUtc, expires), ct);
        }

        public async Task<PromoRedemption?> MarkUsedAsync(int orderId, string? cardFingerprint, DateTime nowUtc, CancellationToken ct = default)
        {
            var now = Utc(nowUtc);
            // La plus récente utilisation de la commande (réservée, ou libérée si le paiement arrive après l'expiration).
            var row = await _db.PromoCodeRedemptions.Where(r => r.OrderId == orderId && r.Status != RedemptionStatuses.Used)
                .OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct)
                ?? await _db.PromoCodeRedemptions.Where(r => r.OrderId == orderId).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
            if (row is null) return null;
            var fingerprint = string.IsNullOrWhiteSpace(cardFingerprint) ? row.CardFingerprint : cardFingerprint.Trim();
            var flagged = fingerprint != null && await _db.PromoCodeRedemptions.AnyAsync(r =>
                r.CodeId == row.CodeId && r.Id != row.Id && r.OrderId != orderId && r.Status == RedemptionStatuses.Used && r.CardFingerprint == fingerprint, ct);
            row.Status = RedemptionStatuses.Used;
            row.UsedAtUtc ??= now;
            row.CardFingerprint = fingerprint;
            row.Flagged = row.Flagged || flagged;
            await _db.SaveChangesAsync(ct);
            return ToModel(row);
        }

        public async Task<bool> ReleaseAsync(int orderId, CancellationToken ct = default)
            => await _db.PromoCodeRedemptions.Where(r => r.OrderId == orderId && r.Status != RedemptionStatuses.Released)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RedemptionStatuses.Released), ct) > 0;

        public Task<bool> HasBeenUsedAsync(int codeId, DateTime nowUtc, CancellationToken ct = default)
            => Live(Utc(nowUtc)).AnyAsync(r => r.CodeId == codeId, ct);

        public async Task<IReadOnlyList<PromoRedemptionView>> ListRedemptionsAsync(int codeId, CancellationToken ct = default)
        {
            var rows = await (from r in _db.PromoCodeRedemptions.AsNoTracking()
                              join o in _db.Orders.AsNoTracking() on r.OrderId equals o.Id
                              where r.CodeId == codeId
                              orderby r.CreatedAtUtc descending, r.Id descending
                              select new { r.OrderNumber, o.Email, o.FirstName, o.LastName, r.DiscountCents, r.Status, r.CreatedAtUtc, r.UsedAtUtc, r.Flagged })
                .Take(1000).ToListAsync(ct);
            return rows.Select(x => new PromoRedemptionView(x.OrderNumber, x.Email, $"{x.FirstName} {x.LastName}".Trim(), x.DiscountCents,
                x.Status, x.UsedAtUtc ?? x.CreatedAtUtc, x.Flagged)).ToList();
        }

        // ------------------------------------------------------------------ conversions

        private static PromoCode ToModel(PromoCodeRow r) => new(
            r.Id, r.Code, r.Description, r.Kind, r.Value, r.Scope,
            JsonSerializer.Deserialize<List<string>>(string.IsNullOrWhiteSpace(r.TargetKeysJson) ? "[]" : r.TargetKeysJson) ?? new List<string>(),
            r.Stackable, r.FirstOrderOnly, r.MaxUses, r.StartsAtUtc, r.EndsAtUtc, r.Enabled, r.CreatedAtUtc, r.UpdatedAtUtc, r.ShowInBanner,
            (r.BannerLangs ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), r.UnlimitedPerPerson);

        private static PromoRedemption ToModel(PromoCodeRedemptionRow r) => new(
            r.Id, r.CodeId, r.OrderId, r.OrderNumber, r.CustomerId, r.EmailKey, r.AddressKey, r.CardFingerprint, r.Status,
            r.DiscountCents, r.CreatedAtUtc, r.UsedAtUtc, r.ExpiresAtUtc, r.Flagged);

        private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
        private static DateTime? Utc(DateTime? d) => d is null ? null : Utc(d.Value);
    }
}
