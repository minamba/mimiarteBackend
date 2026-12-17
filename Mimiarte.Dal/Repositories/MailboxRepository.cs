using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Npgsql;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Messagerie : boîtes personnelles (mot de passe chiffré) et brouillons (tables mailbox_*).</summary>
    public class MailboxRepository : IMailboxRepository
    {
        private const int MaxBody = 100_000;
        private readonly MimiarteDatabaseContext _context;

        public MailboxRepository(MimiarteDatabaseContext context) => _context = context;

        // ---------- Boîtes ----------

        public async Task<MailboxAccountRecord?> GetAccountAsync(string userId, CancellationToken ct = default) =>
            await _context.MailboxAccounts.AsNoTracking()
                .Where(a => a.UserId == userId)
                .Select(a => new MailboxAccountRecord(a.UserId, a.Address, a.EncryptedPassword, a.UpdatedAt))
                .FirstOrDefaultAsync(ct);

        public async Task SaveAccountAsync(string userId, string address, string encryptedPassword, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var current = await _context.MailboxAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
            if (current == null)
            {
                _context.MailboxAccounts.Add(new MailboxAccount
                {
                    UserId = userId, Address = address.Trim(), EncryptedPassword = encryptedPassword, CreatedAt = now, UpdatedAt = now,
                });
            }
            else
            {
                current.Address = address.Trim();
                current.EncryptedPassword = encryptedPassword;
                current.UpdatedAt = now;
            }
            try { await _context.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Deux connexions au même instant : la seconde remplace la première.
                _context.ChangeTracker.Clear();
                await SaveAccountAsync(userId, address, encryptedPassword, ct);
            }
        }

        public async Task<bool> DeleteAccountAsync(string userId, CancellationToken ct = default) =>
            await _context.MailboxAccounts.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct) > 0;

        public async Task<IReadOnlyDictionary<string, string>> GetAddressesAsync(CancellationToken ct = default) =>
            await _context.MailboxAccounts.AsNoTracking().ToDictionaryAsync(a => a.UserId, a => a.Address, ct);

        // ---------- Brouillons ----------

        public async Task<(IReadOnlyList<MailDraft> Items, int Total)> GetDraftsAsync(string userId, string mailbox, int page, int size, CancellationToken ct = default)
        {
            var q = _context.MailboxDrafts.AsNoTracking().Where(d => d.UserId == userId && d.Mailbox == mailbox);
            var total = await q.CountAsync(ct);
            size = Math.Clamp(size, 1, 100);
            var rows = await q.OrderByDescending(d => d.UpdatedAt).ThenByDescending(d => d.Id)
                .Skip((Math.Max(1, page) - 1) * size).Take(size).ToListAsync(ct);
            return (rows.Select(ToModel).ToList(), total);
        }

        public async Task<MailDraft?> GetDraftAsync(string userId, string mailbox, int id, CancellationToken ct = default)
        {
            var d = await _context.MailboxDrafts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.Mailbox == mailbox, ct);
            return d == null ? null : ToModel(d);
        }

        public async Task<MailDraft?> GetReplyDraftAsync(string userId, string mailbox, long originId, CancellationToken ct = default)
        {
            var d = await _context.MailboxDrafts.AsNoTracking()
                .Where(x => x.UserId == userId && x.Mailbox == mailbox && x.OriginId == originId)
                .OrderByDescending(x => x.UpdatedAt).FirstOrDefaultAsync(ct);
            return d == null ? null : ToModel(d);
        }

        public async Task<IReadOnlySet<long>> GetOriginsWithDraftAsync(string userId, string mailbox, IEnumerable<long> originIds, CancellationToken ct = default)
        {
            var ids = originIds.Distinct().ToList();
            if (ids.Count == 0) return new HashSet<long>();
            var found = await _context.MailboxDrafts.AsNoTracking()
                .Where(x => x.UserId == userId && x.Mailbox == mailbox && x.OriginId != null && ids.Contains(x.OriginId.Value))
                .Select(x => x.OriginId!.Value).Distinct().ToListAsync(ct);
            return found.ToHashSet();
        }

        public async Task<MailDraft> SaveDraftAsync(string userId, string mailbox, MailDraftInput input, CancellationToken ct = default)
        {
            MailboxDraft? d = null;
            if (input.OriginId is long origin && origin > 0)
                d = await _context.MailboxDrafts.FirstOrDefaultAsync(x => x.UserId == userId && x.Mailbox == mailbox && x.OriginId == origin, ct);
            else if (input.Id is int id)
                d = await _context.MailboxDrafts.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.Mailbox == mailbox && x.OriginId == null, ct);

            if (d == null)
            {
                d = new MailboxDraft { UserId = userId, Mailbox = mailbox, OriginId = input.OriginId is > 0 ? input.OriginId : null };
                _context.MailboxDrafts.Add(d);
            }

            d.To = Cut(input.To, 256);
            d.Cc = Cut(input.Cc, 2000);
            d.Bcc = Cut(input.Bcc, 2000);
            d.Subject = Cut(input.Subject, 300);
            d.Body = (input.Body ?? string.Empty).Length > MaxBody ? input.Body![..MaxBody] : input.Body ?? string.Empty;
            // HTML complet : gardé à côté du texte (la taille est vérifiée par le contrôleur).
            d.Html = string.IsNullOrEmpty(input.Html) ? null : input.Html;
            d.FullHtml = input.FullHtml;
            d.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return ToModel(d);
        }

        public async Task<int> DeleteDraftsAsync(string userId, string mailbox, IEnumerable<int> ids, CancellationToken ct = default)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return 0;
            return await _context.MailboxDrafts.Where(x => x.UserId == userId && x.Mailbox == mailbox && list.Contains(x.Id)).ExecuteDeleteAsync(ct);
        }

        public async Task DeleteReplyDraftAsync(string userId, string mailbox, long originId, CancellationToken ct = default) =>
            await _context.MailboxDrafts.Where(x => x.UserId == userId && x.Mailbox == mailbox && x.OriginId == originId).ExecuteDeleteAsync(ct);

        private static MailDraft ToModel(MailboxDraft d) =>
            new(d.Id, d.OriginId, d.To, d.Subject, d.Body, d.Cc, d.Bcc, d.UpdatedAt, d.Html, d.FullHtml);

        private static string? Cut(string? s, int max)
        {
            var t = s?.Trim();
            if (string.IsNullOrEmpty(t)) return null;
            return t.Length <= max ? t : t[..max];
        }
    }
}
