using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Emails;
using OrderStatuses = Mimiarte.Domain.Orders.OrderStatuses;
using Mimiarte.Domain.Repositories;
using TemplateModel = Mimiarte.Domain.Emails.EmailTemplate;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Les courriels automatiques : programmation, destinataires de chaque déclencheur, journal anti-doublon.</summary>
    public class EmailAutomationRepository : IEmailAutomationRepository
    {
        private static readonly string[] Paid = OrderStatuses.Paid;

        private readonly MimiarteDatabaseContext _context;

        public EmailAutomationRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<IReadOnlyList<TemplateModel>> GetActiveAsync(CancellationToken ct = default)
        {
            var rows = await _context.EmailTemplates.AsNoTracking()
                .Where(t => t.Nature == EmailTemplateNatures.Automatic && t.Active)
                .OrderBy(t => t.Id)
                .ToListAsync(ct);
            return rows
                .Where(t => !OrderEmailCodes.IsOrderEmail(t.Code))
                .Select(t => EmailRepository.ToModel(t, Array.Empty<EmailPieceInfo>()))
                .ToList();
        }

        public async Task<TemplateModel?> GetByCodeAsync(string code, CancellationToken ct = default)
        {
            var t = await _context.EmailTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);
            return t == null ? null : EmailRepository.ToModel(t, Array.Empty<EmailPieceInfo>());
        }

        public async Task<int> EnsureDefaultsAsync(IEnumerable<DefaultAutomation> defaults, CancellationToken ct = default)
        {
            var existing = (await _context.EmailTemplates.AsNoTracking().Where(t => t.Code != null).Select(t => t.Code!).ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);
            var now = DateTime.UtcNow;

            // NOUVEAU TEXTE PAR DÉFAUT (ex. la demande d'avis qui renvoie désormais vers la page d'avis) : seul un message
            // RESTÉ IDENTIQUE à l'ancien texte par défaut est remplacé ; un texte modifié par le propriétaire est gardé.
            foreach (var d in defaults.Where(d => d.PreviousBody != null && existing.Contains(d.Code)))
            {
                var upgraded = await _context.EmailTemplates
                    .Where(t => t.Code == d.Code && t.Body == d.PreviousBody)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.Body, d.Body).SetProperty(t => t.UpdatedAt, now), ct);
                if (upgraded > 0) _context.ChangeTracker.Clear();
            }

            var created = 0;
            foreach (var d in defaults.Where(d => !existing.Contains(d.Code)))
            {
                var s = d.Settings;
                _context.EmailTemplates.Add(new Entities.EmailTemplate
                {
                    Nature = EmailTemplateNatures.Automatic,
                    Code = d.Code,
                    Name = d.Name,
                    Description = d.Description,
                    Theme = d.Theme,
                    Subject = d.Subject,
                    Title = d.Title,
                    Body = d.Body,
                    Purpose = s.Purpose,
                    Trigger = s.Trigger,
                    DelayValue = s.DelayValue,
                    DelayUnit = s.DelayUnit,
                    SendHour = s.SendHour,
                    Frequency = s.Frequency,
                    WeekDay = s.WeekDay,
                    MonthDay = s.MonthDay,
                    Segments = s.Segments,
                    Active = false,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
                created++;
            }
            if (created == 0) return 0;
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Deux instances au démarrage : l'autre a créé les mêmes codes (index unique). Rien à refaire.
                _context.ChangeTracker.Clear();
                return 0;
            }
            return created;
        }

        public async Task<TemplateModel?> SaveAutomationAsync(int templateId, EmailAutomationSettings s, DateTime nowUtc, DateTime? lastOccurrence, CancellationToken ct = default)
        {
            var t = await _context.EmailTemplates.FirstOrDefaultAsync(x => x.Id == templateId && x.Nature == EmailTemplateNatures.Automatic, ct);
            if (t == null) return null;

            // ALLUMER pose la date d'activation : ce qui était dû avant n'est pas rattrapé (pas d'envoi rétroactif à toute la base).
            var turningOn = s.Active && !t.Active;
            if (turningOn) t.ActivatedAt = nowUtc;
            var scheduleChanged = t.Trigger != s.Trigger || t.Frequency != s.Frequency || t.SendHour != s.SendHour
                                  || t.WeekDay != s.WeekDay || t.MonthDay != s.MonthDay;
            t.Active = s.Active;
            t.Purpose = s.Purpose;
            t.Trigger = s.Trigger;
            t.DelayValue = s.DelayValue;
            t.DelayUnit = s.DelayUnit;
            t.SendHour = s.SendHour;
            t.Frequency = s.Frequency;
            t.WeekDay = s.WeekDay;
            t.MonthDay = s.MonthDay;
            t.Segments = s.Segments;
            // Envoi programmé : l'occurrence passée n'est pas rejouée à l'activation ni après un changement d'horaire.
            if (s.Active && (scheduleChanged || turningOn)) t.LastOccurrence = lastOccurrence;
            t.UpdatedAt = nowUtc;
            await _context.SaveChangesAsync(ct);
            return EmailRepository.ToModel(t, Array.Empty<EmailPieceInfo>());
        }

        public async Task<bool> TryTakeOccurrenceAsync(int templateId, DateTime occurrenceUtc, CancellationToken ct = default)
        {
            // UNE ÉCRITURE CONDITIONNELLE : deux passages simultanés ne prennent pas la même occurrence.
            var n = await _context.EmailTemplates
                .Where(t => t.Id == templateId && (t.LastOccurrence == null || t.LastOccurrence < occurrenceUtc))
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.LastOccurrence, occurrenceUtc), ct);
            return n == 1;
        }

        public async Task NoteRunAsync(int templateId, DateTime atUtc, string result, bool sent, CancellationToken ct = default)
        {
            var text = result.Length > 400 ? result[..400] : result;
            var summary = text.Length > 200 ? text[..200] : text;
            if (sent)
                await _context.EmailTemplates.Where(t => t.Id == templateId)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.LastRunAt, atUtc).SetProperty(t => t.LastResult, text)
                        .SetProperty(t => t.LastSentAt, atUtc).SetProperty(t => t.LastSentSummary, summary), ct);
            else
                await _context.EmailTemplates.Where(t => t.Id == templateId)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.LastRunAt, atUtc).SetProperty(t => t.LastResult, text), ct);
        }

        // ---------- Destinataires par déclencheur ----------

        public async Task<IReadOnlyList<EmailAutomationCandidate>> GetCandidatesAsync(string trigger, DateTime fromUtc, DateTime toUtc, int limit,
            string? onlyKey = null, CancellationToken ct = default)
        {
            var (kind, id) = ParseKey(onlyKey);
            return trigger switch
            {
                EmailTriggers.Signup => await CustomersAsync(_context.Customers.AsNoTracking()
                    .Where(c => c.CreatedAt >= fromUtc && c.CreatedAt <= toUtc)
                    .Where(c => kind != "client" || c.Id == id), c => c.CreatedAt, c => $"client:{c.Id}", limit, ct),

                EmailTriggers.Inactive => await CustomersAsync(_context.Customers.AsNoTracking()
                    .Where(c => (c.LastSeenAt ?? c.CreatedAt) >= fromUtc && (c.LastSeenAt ?? c.CreatedAt) <= toUtc)
                    .Where(c => kind != "client" || c.Id == id),
                    c => c.LastSeenAt ?? c.CreatedAt,
                    // Revenu puis reparti : une nouvelle période d'inactivité, une nouvelle clé.
                    c => $"client:{c.Id}:{(c.LastSeenAt ?? c.CreatedAt):yyyyMMdd}", limit, ct, onlyKey),

                EmailTriggers.FirstOrder => await FirstOrdersAsync(fromUtc, toUtc, limit, kind == "client" ? id : null, ct),

                EmailTriggers.OrderPaid => await OrdersAsync(o => o.PaidAt >= fromUtc && o.PaidAt <= toUtc && Paid.Contains(o.Status), o => o.PaidAt!.Value, limit, OrderId(kind, id), ct),
                EmailTriggers.OrderShipped => await OrdersAsync(o => o.ShippedAt >= fromUtc && o.ShippedAt <= toUtc
                    && (o.Status == OrderStatuses.Shipped || o.Status == OrderStatuses.Delivered), o => o.ShippedAt!.Value, limit, OrderId(kind, id), ct),
                EmailTriggers.OrderDelivered => await OrdersAsync(o => o.DeliveredAt >= fromUtc && o.DeliveredAt <= toUtc
                    && o.Status == OrderStatuses.Delivered, o => o.DeliveredAt!.Value, limit, OrderId(kind, id), ct),
                EmailTriggers.OrderCancelled => await OrdersAsync(o => o.CancelledAt >= fromUtc && o.CancelledAt <= toUtc
                    && o.Status == OrderStatuses.Cancelled, o => o.CancelledAt!.Value, limit, OrderId(kind, id), ct),
                EmailTriggers.OrderRefunded => await OrdersAsync(o => o.RefundedAt >= fromUtc && o.RefundedAt <= toUtc
                    && o.Status == OrderStatuses.Refunded, o => o.RefundedAt!.Value, limit, OrderId(kind, id), ct),

                // TOUJOURS EN ATTENTE DE PAIEMENT, et aucune commande payée depuis avec la même adresse : celui qui a
                // recommencé et payé ne reçoit pas de relance pour la tentative abandonnée.
                EmailTriggers.PaymentAbandoned => await OrdersAsync(o => o.CreatedAt >= fromUtc && o.CreatedAt <= toUtc
                    && o.Status == OrderStatuses.PendingPayment
                    && !_context.Orders.Any(p => p.Id != o.Id && p.Email.ToLower() == o.Email.ToLower() && p.PaidAt != null && p.CreatedAt >= o.CreatedAt),
                    o => o.CreatedAt, limit, OrderId(kind, id), ct),

                _ => Array.Empty<EmailAutomationCandidate>(),
            };
        }

        private static (string? Kind, int Id) ParseKey(string? key)
        {
            if (string.IsNullOrEmpty(key)) return (null, 0);
            var parts = key.Split(':');
            return parts.Length >= 2 && int.TryParse(parts[1], out var id) ? (parts[0], id) : (null, 0);
        }

        private static int? OrderId(string? kind, int id) => kind == "commande" ? id : null;

        private async Task<IReadOnlyList<EmailAutomationCandidate>> CustomersAsync(IQueryable<Customer> query,
            Func<Customer, DateTime> eventAt, Func<Customer, string> key, int limit, CancellationToken ct, string? onlyKey = null)
        {
            var rows = await query.OrderBy(c => c.Id).Take(limit).ToListAsync(ct);
            return rows
                .Select(c => new EmailAutomationCandidate(key(c), c.Id, c.Email, c.FirstName, c.LastName, true, c.EmailConfirmed, c.OffersEmail,
                    DateTime.SpecifyKind(eventAt(c), DateTimeKind.Utc)))
                .Where(c => onlyKey == null || c.Key == onlyKey)
                .ToList();
        }

        private async Task<IReadOnlyList<EmailAutomationCandidate>> FirstOrdersAsync(DateTime fromUtc, DateTime toUtc, int limit, int? customerId, CancellationToken ct)
        {
            // La première commande payée de chaque client (fiche liée) : son paiement tombe dans la fenêtre.
            var firsts = await _context.Orders.AsNoTracking()
                .Where(o => o.CustomerId != null && o.PaidAt != null && Paid.Contains(o.Status))
                .Where(o => customerId == null || o.CustomerId == customerId)
                .GroupBy(o => o.CustomerId!.Value)
                .Select(g => new { CustomerId = g.Key, First = g.Min(o => o.PaidAt!.Value) })
                .Where(x => x.First >= fromUtc && x.First <= toUtc)
                .OrderBy(x => x.CustomerId)
                .Take(limit)
                .ToListAsync(ct);
            if (firsts.Count == 0) return Array.Empty<EmailAutomationCandidate>();
            var ids = firsts.Select(f => f.CustomerId).ToList();
            var customers = await _context.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
            return firsts.Where(f => customers.ContainsKey(f.CustomerId)).Select(f =>
            {
                var c = customers[f.CustomerId];
                return new EmailAutomationCandidate($"client:{c.Id}", c.Id, c.Email, c.FirstName, c.LastName, true, c.EmailConfirmed, c.OffersEmail,
                    DateTime.SpecifyKind(f.First, DateTimeKind.Utc));
            }).ToList();
        }

        private async Task<IReadOnlyList<EmailAutomationCandidate>> OrdersAsync(System.Linq.Expressions.Expression<Func<Order, bool>> filter,
            Func<Order, DateTime> eventAt, int limit, int? orderId, CancellationToken ct)
        {
            var orders = await _context.Orders.AsNoTracking()
                .Include(o => o.Items)
                .Include(o => o.Customer)
                .Where(filter)
                .Where(o => orderId == null || o.Id == orderId)
                .OrderBy(o => o.Id)
                .Take(limit)
                .ToListAsync(ct);
            if (orders.Count == 0) return Array.Empty<EmailAutomationCandidate>();

            // Le compte du client : fiche liée, sinon une fiche à la même adresse (commande passée sans être connecté).
            var emails = orders.Where(o => o.Customer == null).Select(o => o.Email.ToLower()).Distinct().ToList();
            var byEmail = emails.Count == 0 ? new Dictionary<string, Customer>()
                : (await _context.Customers.AsNoTracking().Where(c => emails.Contains(c.Email.ToLower())).ToListAsync(ct))
                    .GroupBy(c => c.Email.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());

            return orders.Select(o =>
            {
                var c = o.Customer ?? (byEmail.TryGetValue(o.Email.ToLowerInvariant(), out var found) ? found : null);
                var item = o.Items.OrderBy(i => i.Id).FirstOrDefault();
                return new EmailAutomationCandidate(
                    $"commande:{o.Id}", c?.Id, o.Email, o.FirstName, o.LastName, c != null, c?.EmailConfirmed ?? false, c?.OffersEmail ?? false,
                    DateTime.SpecifyKind(eventAt(o), DateTimeKind.Utc),
                    o.Id, o.Number, o.TrackingToken, item?.ArtworkTitle, item?.ArtworkSlug, o.TotalCents, o.Currency,
                    o.Carrier, o.TrackingNumber, o.TrackingUrl);
            }).ToList();
        }

        // ---------- Journal ----------

        public async Task<long?> ReserveAsync(int templateId, string key, int? customerId, string recipient, DateTime occurrenceUtc, CancellationToken ct = default)
        {
            var row = new EmailAutomationSend
            {
                TemplateId = templateId,
                Key = key.Length > 200 ? key[..200] : key,
                CustomerId = customerId,
                Recipient = recipient.Length > 256 ? recipient[..256] : recipient,
                Occurrence = occurrenceUtc,
                Status = EmailAutomationSendStatuses.Reserved,
                CreatedAt = DateTime.UtcNow,
            };
            _context.EmailAutomationSends.Add(row);
            try
            {
                await _context.SaveChangesAsync(ct);
                return row.Id;
            }
            catch (DbUpdateException)
            {
                // L'index unique a refusé : déjà servi. La ligne est détachée, sinon le prochain SaveChanges la retenterait.
                _context.Entry(row).State = EntityState.Detached;
                return null;
            }
        }

        public async Task MarkAsync(long sendId, string status, string? error, CancellationToken ct = default)
        {
            var err = error == null ? null : error.Length > 500 ? error[..500] : error;
            var sentAt = status == EmailAutomationSendStatuses.Sent ? DateTime.UtcNow : (DateTime?)null;
            await _context.EmailAutomationSends.Where(s => s.Id == sendId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, status).SetProperty(s => s.Error, err).SetProperty(s => s.SentAt, sentAt), ct);
        }

        public async Task<bool> ReceivedCommercialSinceAsync(string email, DateTime sinceUtc, CancellationToken ct = default)
        {
            var lower = email.Trim().ToLowerInvariant();
            return await _context.EmailLogs.AsNoTracking().AnyAsync(l =>
                l.Status == EmailStatuses.Sent && l.Kind == EmailKinds.Promotion && l.SentAt >= sinceUtc && l.Recipient.ToLower() == lower, ct);
        }

        public async Task<EmailAutomationStats> GetStatsAsync(int templateId, DateTime nowUtc, CancellationToken ct = default)
        {
            var since = nowUtc.AddDays(-30);
            var rows = await _context.EmailAutomationSends.AsNoTracking()
                .Where(s => s.TemplateId == templateId)
                .GroupBy(s => 1)
                .Select(g => new
                {
                    Sent = g.Count(s => s.Status == EmailAutomationSendStatuses.Sent),
                    Sent30 = g.Count(s => s.Status == EmailAutomationSendStatuses.Sent && s.SentAt >= since),
                    Failed = g.Count(s => s.Status == EmailAutomationSendStatuses.Failed),
                    Last = g.Max(s => s.SentAt),
                })
                .FirstOrDefaultAsync(ct);
            return rows == null
                ? new EmailAutomationStats(0, 0, 0, null)
                : new EmailAutomationStats(rows.Sent, rows.Sent30, rows.Failed, rows.Last is { } l ? DateTime.SpecifyKind(l, DateTimeKind.Utc) : null);
        }
    }
}
