using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Npgsql;
using ConsentTypes = Mimiarte.Domain.Models.ConsentTypes;
using TemplateModel = Mimiarte.Domain.Emails.EmailTemplate;

namespace Mimiarte.Dal.Repositories
{
    public class EmailRepository : IEmailRepository
    {
        /// <summary>Le modèle de signature créé quand il n'y en a encore aucun.</summary>
        public const string DefaultSignatureName = "Signature Mimiarte";

        private static readonly Regex Color = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

        private readonly MimiarteDatabaseContext _context;

        public EmailRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        // ---------- Modèles ----------

        public async Task<IReadOnlyList<TemplateModel>> GetTemplatesAsync(CancellationToken ct = default)
        {
            var rows = await _context.EmailTemplates.AsNoTracking()
                .OrderByDescending(t => t.UpdatedAt ?? t.CreatedAt)
                .ToListAsync(ct);
            return rows.Select(t => ToModel(t, Array.Empty<EmailPieceInfo>())).ToList();
        }

        public async Task<TemplateModel?> GetTemplateAsync(int id, CancellationToken ct = default)
        {
            var t = await _context.EmailTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t == null) return null;
            return ToModel(t, await PieceInfosAsync(id, ct));
        }

        public async Task<TemplateModel> CreateTemplateAsync(EmailTemplateInput input, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var entity = new Entities.EmailTemplate { CreatedAt = now, UpdatedAt = now };
            Apply(entity, input);
            // La nature se choisit à la création, et ne change plus : un courriel automatique et une diffusion ne se confondent pas.
            entity.Nature = EmailTemplateNatures.Normalize(input.Nature);
            if (entity.Nature == EmailTemplateNatures.Automatic)
            {
                // NÉ ÉTEINT, sans règle d'envoi définitive : il se programme une fois créé (School IA).
                entity.Purpose = EmailPurposes.Service;
                entity.Trigger = EmailTriggers.OrderDelivered;
                entity.DelayValue = 7;
                entity.DelayUnit = EmailDelayUnits.Days;
                entity.SendHour = new TimeOnly(10, 0);
                entity.Active = false;
            }
            _context.EmailTemplates.Add(entity);
            await _context.SaveChangesAsync(ct);
            return ToModel(entity, Array.Empty<EmailPieceInfo>());
        }

        public async Task<TemplateModel?> UpdateTemplateAsync(int id, EmailTemplateInput input, CancellationToken ct = default)
        {
            var entity = await _context.EmailTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (entity == null) return null;
            Apply(entity, input);
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return ToModel(entity, await PieceInfosAsync(id, ct));
        }

        public async Task<bool> DeleteTemplateAsync(int id, CancellationToken ct = default)
        {
            var entity = await _context.EmailTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (entity == null) return false;
            _context.EmailTemplates.Remove(entity);   // pièces supprimées en cascade
            await _context.SaveChangesAsync(ct);
            return true;
        }

        public async Task MarkTemplateSentAsync(int id, DateTime sentAt, string summary, CancellationToken ct = default)
        {
            var entity = await _context.EmailTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (entity == null) return;
            entity.LastSentAt = sentAt;
            entity.LastSentSummary = Cut(summary, 200);
            await _context.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyList<EmailPiece>> GetPiecesAsync(int templateId, CancellationToken ct = default) =>
            (await _context.EmailTemplatePieces.AsNoTracking()
                .Where(p => p.TemplateId == templateId)
                .OrderBy(p => p.Kind).ThenBy(p => p.Position)
                .ToListAsync(ct))
            .Select(p => new EmailPiece(p.Id, p.Kind, p.FileName, p.ContentType, p.Data, p.Position))
            .ToList();

        public async Task<EmailPiece?> GetPieceAsync(int templateId, int pieceId, CancellationToken ct = default)
        {
            var p = await _context.EmailTemplatePieces.AsNoTracking()
                .FirstOrDefaultAsync(x => x.TemplateId == templateId && x.Id == pieceId, ct);
            return p == null ? null : new EmailPiece(p.Id, p.Kind, p.FileName, p.ContentType, p.Data, p.Position);
        }

        public async Task<EmailPieceInfo?> AddPieceAsync(int templateId, string kind, string fileName, string contentType, byte[] data, CancellationToken ct = default)
        {
            if (!await _context.EmailTemplates.AnyAsync(t => t.Id == templateId, ct)) return null;
            var position = await _context.EmailTemplatePieces
                .Where(p => p.TemplateId == templateId && p.Kind == kind)
                .Select(p => (int?)p.Position).MaxAsync(ct) ?? 0;
            var piece = new EmailTemplatePiece
            {
                TemplateId = templateId,
                Kind = kind,
                FileName = Cut(fileName, 200)!,
                ContentType = Cut(contentType, 100)!,
                Size = data.LongLength,
                Position = position + 1,
                Data = data,
                CreatedAt = DateTime.UtcNow,
            };
            _context.EmailTemplatePieces.Add(piece);
            await _context.SaveChangesAsync(ct);
            return new EmailPieceInfo(piece.Id, piece.Kind, piece.FileName, piece.ContentType, piece.Size, piece.Position);
        }

        public async Task<bool> DeletePieceAsync(int templateId, int pieceId, CancellationToken ct = default)
        {
            var piece = await _context.EmailTemplatePieces.FirstOrDefaultAsync(p => p.TemplateId == templateId && p.Id == pieceId, ct);
            if (piece == null) return false;
            _context.EmailTemplatePieces.Remove(piece);
            // Les suivantes remontent d'un rang : [image:2] devient la nouvelle image 1… comme dans la liste affichée.
            var after = await _context.EmailTemplatePieces
                .Where(p => p.TemplateId == templateId && p.Kind == piece.Kind && p.Position > piece.Position)
                .ToListAsync(ct);
            foreach (var p in after) p.Position--;
            await _context.SaveChangesAsync(ct);
            return true;
        }

        private async Task<IReadOnlyList<EmailPieceInfo>> PieceInfosAsync(int templateId, CancellationToken ct) =>
            await _context.EmailTemplatePieces.AsNoTracking()
                .Where(p => p.TemplateId == templateId)
                .OrderBy(p => p.Kind).ThenBy(p => p.Position)
                .Select(p => new EmailPieceInfo(p.Id, p.Kind, p.FileName, p.ContentType, p.Size, p.Position))
                .ToListAsync(ct);

        private static void Apply(Entities.EmailTemplate entity, EmailTemplateInput input)
        {
            var subject = Cut(input.Subject, 150) ?? string.Empty;
            entity.Subject = subject;
            // Sans nom, c'est l'objet qui le nomme (School IA).
            entity.Name = Cut(input.Name, 120) ?? (subject.Length > 0 ? Cut(subject, 120)! : "Message sans titre");
            entity.Description = Cut(input.Description, 500);
            entity.Title = Cut(input.Title, 150);
            entity.Body = input.Body ?? string.Empty;
            // HTML complet : null = inchangé (un ancien écran ne l'efface pas). Le HTML est gardé même case décochée.
            if (input.FullHtml != null) entity.FullHtml = input.FullHtml.Length == 0 ? null : input.FullHtml;
            if (input.IsFullHtml is bool full) entity.IsFullHtml = full;
            // Catégorie : null = inchangée ; vide = « Autres ».
            if (input.Theme != null) entity.Theme = Cut(input.Theme, 60);
        }

        /// <summary>La programmation d'un courriel automatique, lue de sa ligne (null pour une diffusion).</summary>
        public static EmailAutomationSettings? AutomationOf(Entities.EmailTemplate t) =>
            t.Nature != EmailTemplateNatures.Automatic ? null : new EmailAutomationSettings
            {
                Purpose = EmailPurposes.IsKnown(t.Purpose) ? t.Purpose! : EmailPurposes.Service,
                Trigger = t.Trigger,
                DelayValue = t.DelayValue,
                DelayUnit = EmailDelayUnits.IsKnown(t.DelayUnit) ? t.DelayUnit! : EmailDelayUnits.Days,
                SendHour = t.SendHour,
                Frequency = t.Frequency,
                WeekDay = t.WeekDay,
                MonthDay = t.MonthDay,
                Segments = t.Segments,
                Active = t.Active,
                ActivatedAt = t.ActivatedAt is { } a ? DateTime.SpecifyKind(a, DateTimeKind.Utc) : null,
                LastOccurrence = t.LastOccurrence is { } o ? DateTime.SpecifyKind(o, DateTimeKind.Utc) : null,
                LastRunAt = t.LastRunAt is { } r ? DateTime.SpecifyKind(r, DateTimeKind.Utc) : null,
                LastResult = t.LastResult,
            };

        public static TemplateModel ToModel(Entities.EmailTemplate t, IReadOnlyList<EmailPieceInfo> pieces) => new()
        {
            Nature = EmailTemplateNatures.Normalize(t.Nature),
            Code = t.Code,
            Theme = t.Theme,
            Automation = AutomationOf(t),
            Id = t.Id,
            Name = t.Name,
            Description = t.Description,
            Subject = t.Subject,
            Title = t.Title,
            Body = t.Body,
            FullHtml = t.FullHtml,
            IsFullHtml = t.IsFullHtml,
            CreatedAt = t.CreatedAt,
            UpdatedAt = t.UpdatedAt,
            LastSentAt = t.LastSentAt,
            LastSentSummary = t.LastSentSummary,
            Pieces = pieces,
        };

        // ---------- Signatures ----------

        public async Task<IReadOnlyList<EmailSignatureModel>> GetSignaturesAsync(CancellationToken ct = default)
        {
            await EnsureDefaultSignatureAsync(ct);
            // Les lignes sans modèle (fonction saisie, modèle par défaut) ne comptent pour aucun modèle.
            var counts = await _context.EmailSignatureAssignments.AsNoTracking()
                .Where(a => a.SignatureId != null)
                .GroupBy(a => a.SignatureId!.Value)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            var rows = await _context.EmailSignatures.AsNoTracking()
                .OrderByDescending(s => s.IsDefault).ThenBy(s => s.Name)
                .ToListAsync(ct);
            return rows.Select(s => ToModel(s, counts.GetValueOrDefault(s.Id))).ToList();
        }

        public async Task<(EmailSignatureModel? Model, string? Error)> SaveSignatureAsync(int? id, EmailSignatureInput input, CancellationToken ct = default)
        {
            var name = Cut(input.Name, 60);
            if (name == null) return (null, "Donnez un nom au modèle.");
            if (await _context.EmailSignatures.AnyAsync(s => s.Name.ToLower() == name.ToLower() && s.Id != (id ?? 0), ct))
                return (null, "Un modèle porte déjà ce nom.");

            EmailSignature? entity;
            var now = DateTime.UtcNow;
            if (id is int existing)
            {
                entity = await _context.EmailSignatures.FirstOrDefaultAsync(s => s.Id == existing, ct);
                if (entity == null) return (null, null);
                entity.UpdatedAt = now;
            }
            else
            {
                entity = new EmailSignature { CreatedAt = now };
                _context.EmailSignatures.Add(entity);
            }

            entity.Name = name;
            entity.Closing = Cut(input.Closing, 80);
            entity.FreeLine = Cut(input.FreeLine, 160);
            entity.Phone = Cut(input.Phone, 30);
            entity.ShowRole = input.ShowRole;
            entity.ShowEmail = input.ShowEmail;
            entity.ShowSite = input.ShowSite;
            entity.Color = SafeColor(input.Color);

            // UN SEUL MODÈLE PAR DÉFAUT : en cocher un décoche l'autre. Le dernier par défaut ne se décoche pas.
            var others = await _context.EmailSignatures.Where(s => s.Id != entity.Id && s.IsDefault).ToListAsync(ct);
            if (input.IsDefault)
            {
                foreach (var o in others) o.IsDefault = false;
                entity.IsDefault = true;
            }
            else
            {
                // Il en faut toujours un : sans autre modèle par défaut, celui-ci le reste (ou le devient).
                entity.IsDefault = others.Count == 0;
            }

            await _context.SaveChangesAsync(ct);
            var count = await _context.EmailSignatureAssignments.CountAsync(a => a.SignatureId == entity.Id, ct);
            return (ToModel(entity, count), null);
        }

        public async Task<(bool Done, string? Error)> DeleteSignatureAsync(int id, CancellationToken ct = default)
        {
            var entity = await _context.EmailSignatures.FirstOrDefaultAsync(s => s.Id == id, ct);
            if (entity == null) return (false, null);
            if (await _context.EmailSignatures.CountAsync(ct) <= 1) return (false, "Le dernier modèle ne se supprime pas.");
            _context.EmailSignatures.Remove(entity);   // ses comptes reviennent au modèle par défaut (SET NULL : leur fonction reste)
            if (entity.IsDefault)
            {
                var next = await _context.EmailSignatures.Where(s => s.Id != id).OrderBy(s => s.Id).FirstAsync(ct);
                next.IsDefault = true;
            }
            await _context.SaveChangesAsync(ct);
            return (true, null);
        }

        public async Task<bool> AssignSignatureAsync(string userId, int? signatureId, CancellationToken ct = default)
        {
            if (signatureId != null && !await _context.EmailSignatures.AnyAsync(s => s.Id == signatureId, ct)) return false;
            var current = await _context.EmailSignatureAssignments.FirstOrDefaultAsync(a => a.UserId == userId, ct);
            if (current == null)
            {
                if (signatureId == null) return true;   // déjà au modèle par défaut
                _context.EmailSignatureAssignments.Add(new EmailSignatureAssignment { UserId = userId, SignatureId = signatureId, UpdatedAt = DateTime.UtcNow });
            }
            else if (signatureId == null && current.Title == null && current.DisplayEmail == null)
                _context.EmailSignatureAssignments.Remove(current);   // rien à garder : retour au modèle par défaut
            else
            {
                current.SignatureId = signatureId;
                current.UpdatedAt = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(ct);
            return true;
        }

        public async Task SetSignatureDisplayAsync(string key, string? title, string? email, CancellationToken ct = default)
        {
            var cleanTitle = MailboxRules.CleanTitle(title);
            var cleanEmail = MailboxRules.CleanDisplayEmail(email);
            var current = await _context.EmailSignatureAssignments.FirstOrDefaultAsync(a => a.UserId == key, ct);
            if (current == null)
            {
                if (cleanTitle == null && cleanEmail == null) return;
                _context.EmailSignatureAssignments.Add(new EmailSignatureAssignment { UserId = key, Title = cleanTitle, DisplayEmail = cleanEmail, UpdatedAt = DateTime.UtcNow });
            }
            else if (cleanTitle == null && cleanEmail == null && current.SignatureId == null)
                _context.EmailSignatureAssignments.Remove(current);
            else
            {
                current.Title = cleanTitle;
                current.DisplayEmail = cleanEmail;
                current.UpdatedAt = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyDictionary<string, int>> GetAssignmentsAsync(CancellationToken ct = default) =>
            await _context.EmailSignatureAssignments.AsNoTracking()
                .Where(a => a.SignatureId != null)
                .ToDictionaryAsync(a => a.UserId, a => a.SignatureId!.Value, ct);

        public async Task<IReadOnlyList<EmailSignatureAssignmentInfo>> GetAssignmentDetailsAsync(CancellationToken ct = default) =>
            await _context.EmailSignatureAssignments.AsNoTracking()
                .Select(a => new EmailSignatureAssignmentInfo(a.UserId, a.SignatureId, a.Title, a.DisplayEmail))
                .ToListAsync(ct);

        public async Task<EmailSignatureAssignmentInfo?> GetSignatureDisplayAsync(string key, CancellationToken ct = default) =>
            await _context.EmailSignatureAssignments.AsNoTracking()
                .Where(a => a.UserId == key)
                .Select(a => new EmailSignatureAssignmentInfo(a.UserId, a.SignatureId, a.Title, a.DisplayEmail))
                .FirstOrDefaultAsync(ct);

        public async Task<EmailSignatureModel?> GetSignatureForUserAsync(string userId, CancellationToken ct = default)
        {
            await EnsureDefaultSignatureAsync(ct);
            var assigned = await _context.EmailSignatureAssignments.AsNoTracking()
                .Where(a => a.UserId == userId && a.SignatureId != null).Select(a => a.Signature).FirstOrDefaultAsync(ct);
            var s = assigned ?? await _context.EmailSignatures.AsNoTracking().OrderByDescending(x => x.IsDefault).ThenBy(x => x.Id).FirstOrDefaultAsync(ct);
            return s == null ? null : ToModel(s, 0);
        }

        /// <summary>Le modèle de base, créé à la première visite (School IA le sème au démarrage).</summary>
        private async Task EnsureDefaultSignatureAsync(CancellationToken ct)
        {
            if (await _context.EmailSignatures.AnyAsync(ct)) return;
            _context.EmailSignatures.Add(new EmailSignature
            {
                Name = DefaultSignatureName,
                Closing = "Belle journée,",
                FreeLine = "L’art de vivre, imprimé et encadré à la commande.",
                ShowRole = true,
                ShowEmail = true,
                ShowSite = true,
                Color = "#151515",
                IsDefault = true,
                CreatedAt = DateTime.UtcNow,
            });
            try { await _context.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                _context.ChangeTracker.Clear();   // créé au même instant par une autre requête
            }
        }

        public static string SafeColor(string? color) => color != null && Color.IsMatch(color) ? color : "#151515";

        private static EmailSignatureModel ToModel(EmailSignature s, int count) =>
            new(s.Id, s.Name, s.Closing, s.FreeLine, s.Phone, s.ShowRole, s.ShowEmail, s.ShowSite, SafeColor(s.Color), s.IsDefault, count);

        // ---------- Historique ----------

        public async Task AddLogAsync(EmailLogWrite e, CancellationToken ct = default)
        {
            _context.EmailLogs.Add(new EmailLog
            {
                SentAt = DateTime.UtcNow,
                Recipient = Cut(e.Recipient, 256) ?? "?",
                CustomerId = e.CustomerId,
                Subject = Cut(e.Subject, 300) ?? string.Empty,
                Kind = Cut(e.Kind, 20) ?? EmailKinds.Information,
                Status = Cut(e.Status, 20) ?? EmailStatuses.Sent,
                Error = Cut(e.Error, 500),
                SentBy = Cut(e.SentBy, 256),
                TemplateId = e.TemplateId,
                // L'aperçu garde le message tel qu'il est parti, borné (une page HTML, pas un fichier).
                Html = e.Html != null && e.Html.Length <= 400_000 ? e.Html : null,
            });
            await _context.SaveChangesAsync(ct);
        }

        public async Task<(IReadOnlyList<EmailLogEntry> Items, int Total)> GetLogsAsync(EmailLogQuery q, CancellationToken ct = default)
        {
            var query = from l in _context.EmailLogs.AsNoTracking()
                        join c in _context.Customers.AsNoTracking() on l.CustomerId equals c.Id into cs
                        from c in cs.DefaultIfEmpty()
                        select new { l, c };

            if (q.FromUtc is DateTime from) query = query.Where(x => x.l.SentAt >= from);
            if (q.ToUtc is DateTime to) query = query.Where(x => x.l.SentAt < to);
            if (!string.IsNullOrWhiteSpace(q.Kind)) query = query.Where(x => x.l.Kind == q.Kind);
            if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(x => x.l.Status == q.Status);
            var search = q.Search?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                foreach (var word in search.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
                {
                    var like = "%" + word.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
                    query = query.Where(x =>
                        EF.Functions.ILike(x.l.Recipient, like) ||
                        EF.Functions.ILike(x.l.Subject, like) ||
                        (x.c != null && (EF.Functions.ILike(x.c.FirstName ?? "", like) || EF.Functions.ILike(x.c.LastName ?? "", like))));
                }
            }

            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(x => x.l.SentAt).ThenByDescending(x => x.l.Id)
                .Take(Math.Clamp(q.Limit, 1, 5000))
                .Select(x => new
                {
                    x.l.Id, x.l.SentAt, x.l.Recipient, x.l.CustomerId, x.l.Subject, x.l.Kind, x.l.Status, x.l.Error, x.l.SentBy,
                    HasHtml = x.l.Html != null,
                    FirstName = x.c != null ? x.c.FirstName : null,
                    LastName = x.c != null ? x.c.LastName : null,
                })
                .ToListAsync(ct);

            var items = rows.Select(r => new EmailLogEntry(
                r.Id, DateTime.SpecifyKind(r.SentAt, DateTimeKind.Utc), r.Recipient, r.CustomerId,
                EmailAudienceRules.DisplayName(r.FirstName, r.LastName),
                r.Subject, r.Kind, r.Status, r.Error, r.SentBy, r.HasHtml)).ToList();
            return (items, total);
        }

        public async Task<string?> GetLogHtmlAsync(long id, CancellationToken ct = default) =>
            await _context.EmailLogs.AsNoTracking().Where(l => l.Id == id).Select(l => l.Html).FirstOrDefaultAsync(ct);

        public async Task<bool> DeleteLogAsync(long id, CancellationToken ct = default) =>
            await _context.EmailLogs.Where(l => l.Id == id).ExecuteDeleteAsync(ct) > 0;

        public async Task<int> DeleteAllLogsAsync(CancellationToken ct = default) =>
            await _context.EmailLogs.ExecuteDeleteAsync(ct);

        public async Task<IReadOnlyList<EmailAlreadyServed>> GetAlreadyServedAsync(IReadOnlyCollection<string> emails, string subject, DateTime sinceUtc, CancellationToken ct = default)
        {
            if (emails.Count == 0) return Array.Empty<EmailAlreadyServed>();
            var lowered = emails.Select(e => e.Trim().ToLowerInvariant()).Distinct().ToList();
            var subjectLower = (subject ?? string.Empty).Trim().ToLowerInvariant();
            // Les e-mails qui comptent : ceux écrits depuis l'admin (pas les tests, ni le compte, ni les commandes).
            var counted = new[] { EmailKinds.Information, EmailKinds.Promotion, EmailKinds.Client };

            var rows = await _context.EmailLogs.AsNoTracking()
                .Where(l => l.Status == EmailStatuses.Sent && counted.Contains(l.Kind)
                            && lowered.Contains(l.Recipient.ToLower())
                            && ((subjectLower != "" && l.Subject.ToLower() == subjectLower) || l.SentAt >= sinceUtc))
                .Select(l => new { l.Recipient, l.CustomerId, l.Subject, l.SentAt })
                .ToListAsync(ct);

            return rows
                .GroupBy(r => r.Recipient.ToLowerInvariant())
                .Select(g =>
                {
                    var same = g.Where(r => subjectLower != "" && r.Subject.ToLowerInvariant() == subjectLower).OrderByDescending(r => r.SentAt).FirstOrDefault();
                    var pick = same ?? g.OrderByDescending(r => r.SentAt).First();
                    return new EmailAlreadyServed(pick.Recipient, pick.CustomerId, null,
                        same != null ? EmailAlreadyServedReasons.SameSubject : EmailAlreadyServedReasons.Last24Hours,
                        DateTime.SpecifyKind(pick.SentAt, DateTimeKind.Utc));
                })
                .ToList();
        }

        // ---------- Désinscription ----------

        public async Task<EmailCandidate?> GetCustomerAsync(int customerId, CancellationToken ct = default) =>
            await _context.Customers.AsNoTracking().Where(c => c.Id == customerId)
                .Select(c => new EmailCandidate(c.Id, c.UserId, c.Email, c.FirstName, c.LastName, c.EmailConfirmed, c.OffersEmail, false))
                .FirstOrDefaultAsync(ct);

        public async Task<bool> SetOffersEmailAsync(int customerId, bool offersEmail, string source, CancellationToken ct = default)
        {
            var entity = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
            if (entity == null) return false;
            if (entity.OffersEmail == offersEmail) return true;
            var now = DateTime.UtcNow;
            entity.OffersEmail = offersEmail;
            entity.OffersEmailUpdatedAt = now;
            entity.UpdatedAt = now;
            // LE JOURNAL DES CONSENTEMENTS (preuve RGPD) : chaque retrait ou accord, sa date et son origine.
            _context.CustomerConsents.Add(new CustomerConsent
            {
                CustomerId = entity.Id,
                Type = ConsentTypes.OffersEmail,
                Granted = offersEmail,
                Source = source,
                CreatedAt = now,
            });
            await _context.SaveChangesAsync(ct);
            return true;
        }

        private static string? Cut(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var t = value.Trim();
            return t.Length > max ? t[..max] : t;
        }
    }

    public class EmailAudienceRepository : IEmailAudienceRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public EmailAudienceRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        /// <summary>Statuts des commandes payées (les mêmes que le chiffre d'affaires).</summary>
        private static readonly string[] Paid = Mimiarte.Domain.Orders.OrderStatuses.Paid;

        public async Task<IReadOnlyList<EmailCandidate>> GetCustomersAsync(string? segment, DateTime nowUtc, CancellationToken ct = default)
        {
            var customers = _context.Customers.AsNoTracking();
            // « A commandé » : une commande payée liée à la fiche, ou passée avec la même adresse.
            var buyers = _context.Orders.AsNoTracking().Where(o => Paid.Contains(o.Status));

            customers = segment switch
            {
                EmailSegments.Ordered => customers.Where(c => buyers.Any(o => o.CustomerId == c.Id || o.Email.ToLower() == c.Email.ToLower())),
                EmailSegments.NeverOrdered => customers.Where(c => !buyers.Any(o => o.CustomerId == c.Id || o.Email.ToLower() == c.Email.ToLower())),
                EmailSegments.NewCustomers => customers.Where(c => c.CreatedAt >= nowUtc.AddDays(-30)),
                _ => customers,
            };

            return await customers
                .OrderBy(c => c.Id)
                .Select(c => new EmailCandidate(c.Id, c.UserId, c.Email, c.FirstName, c.LastName, c.EmailConfirmed, c.OffersEmail, false))
                .ToListAsync(ct);
        }

        public async Task<IReadOnlyList<EmailCandidate>> FindByEmailsAsync(IReadOnlyCollection<string> emails, CancellationToken ct = default)
        {
            if (emails.Count == 0) return Array.Empty<EmailCandidate>();
            var lowered = emails.Select(e => e.Trim().ToLowerInvariant()).Distinct().ToList();
            return await _context.Customers.AsNoTracking()
                .Where(c => lowered.Contains(c.Email.ToLower()))
                .Select(c => new EmailCandidate(c.Id, c.UserId, c.Email, c.FirstName, c.LastName, c.EmailConfirmed, c.OffersEmail, false))
                .ToListAsync(ct);
        }
    }
}
