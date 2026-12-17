using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Api.Services.Mailboxes;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Mimiarte.Emails;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// LA MESSAGERIE (repris de School IA, « Mails › Messagerie ») : deux boîtes — « Ma boîte » (la boîte @mimiarte.com de
    /// la personne connectée, connectée une fois avec son mot de passe, gardé chiffré) et « Support » (la boîte commune,
    /// toujours branchée, pour qui a le droit « Boîte Support »). Trois dossiers : réception, envoyés (IMAP) et brouillons
    /// (en base, à leur auteur). Réponses dans le fil, mises en page aux couleurs du site, signées selon la boîte.
    /// En développement, tout envoi part vers la boîte de test.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Messagerie)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Droit « messagerie » (ou « Boîte Support ») requis")]
    [Route("api/admin/mailbox")]
    public class AdminMailboxController : Controller
    {
        public record AccountRequest(string? Address, string? Password);
        public record DeleteRequest(long[]? Ids);
        /// <param name="Html">Le HTML complet d'un nouveau message (gardé à côté du texte) ; <paramref name="FullHtml"/> : la case.</param>
        public record DraftRequest(int? Id, long? OriginId, string? To, string? Subject, string? Body, List<string>? Cc, List<string>? Bcc,
            string? Html = null, bool FullHtml = false);
        public record ReplyRequest(string? Body, List<string>? Cc, List<string>? Bcc);

        private readonly MailboxResolver _resolver;
        private readonly IMailboxRepository _repo;
        private readonly IAdminAccessReader _access;
        private readonly IEmailComposer _composer;
        private readonly IEmailRecipientFilter _filter;
        private readonly IEmailRepository _emails;
        private readonly IEmailAudienceRepository _customers;
        private readonly EmailTeamReader _team;
        private readonly EmailOptions _emailOptions;
        private readonly ILogger<AdminMailboxController> _logger;

        public AdminMailboxController(MailboxResolver resolver, IMailboxRepository repo, IAdminAccessReader access, IEmailComposer composer,
            IEmailRecipientFilter filter, IEmailRepository emails, IEmailAudienceRepository customers, EmailTeamReader team,
            IOptions<EmailOptions> emailOptions, ILogger<AdminMailboxController> logger)
        {
            _resolver = resolver;
            _repo = repo;
            _access = access;
            _composer = composer;
            _filter = filter;
            _emails = emails;
            _customers = customers;
            _team = team;
            _emailOptions = emailOptions.Value;
            _logger = logger;
        }

        private string UserId => User.FindFirst("sub")?.Value ?? string.Empty;
        private string? UserEmail => User.FindFirst("email")?.Value;
        private MailboxOptions Options => _resolver.Options;

        // ---------- Boîte de la personne connectée ----------

        /// <summary>L'état des deux boîtes pour la personne connectée : sa boîte (connectée ou non), le Support (permis, configuré).</summary>
        [HttpGet("account")]
        public async Task<IActionResult> Account(CancellationToken ct)
        {
            var profile = await _access.GetProfileAsync(User, ct);
            var personal = await _resolver.ResolveAsync(UserId, MailboxKinds.Personal, ct);
            var source = await _resolver.SupportSourceAsync(ct);
            // Jamais de mot de passe ici : seulement l'état des boîtes.
            return Ok(new
            {
                connected = personal.Client != null,
                code = personal.Problem,
                address = personal.Address ?? Suggested(UserEmail),
                domain = Options.Domain,
                encryption = _resolver.EncryptionAvailable,
                canSupport = profile?.Has(AdminPermissions.MessagerieSupport) == true,
                isSuperAdmin = profile?.IsSuperAdmin == true,
                support = new { address = Options.Support.Address, configured = source != null, source },
            });
        }

        /// <summary>
        /// CONNECTER SA BOÎTE : UNE ADRESSE @mimiarte.com SEULEMENT (refus côté serveur), le mot de passe ESSAYÉ en IMAP
        /// avant d'être gardé (un mot de passe faux n'est jamais enregistré), puis gardé CHIFFRÉ.
        /// </summary>
        [HttpPut("account")]
        [SwaggerResponse(204, "Boîte connectée")]
        [SwaggerResponse(400, "Adresse hors domaine, invalide, ou refusée par la boîte")]
        public async Task<IActionResult> Connect([FromBody] AccountRequest r, CancellationToken ct)
        {
            if (!_resolver.EncryptionAvailable)
                return Conflict(new { code = MailboxResolver.KeyMissing, message = KeyMissingMessage });
            var address = r?.Address?.Trim() ?? string.Empty;
            var problem = AccountProblem(address, r?.Password, Options.Domain);
            if (problem != null) return BadRequest(new { message = problem });

            var member = await _team.GetAsync(UserId, ct);
            var refused = await _resolver.Personal(address, r!.Password!, MailboxResolver.DisplayName(member?.FirstName, member?.LastName)).VerifyAsync(ct);
            if (refused != null) return BadRequest(new { message = refused });

            await _repo.SaveAccountAsync(UserId, address, _resolver.Protect(r.Password!), ct);
            _logger.LogInformation("Messagerie : boîte {Address} connectée par le compte {UserId}.", address, UserId);
            return NoContent();
        }

        /// <summary>« Déconnecter » : la boîte et son mot de passe chiffré sont effacés.</summary>
        [HttpDelete("account")]
        public async Task<IActionResult> Disconnect(CancellationToken ct)
        {
            await _repo.DeleteAccountAsync(UserId, ct);
            _logger.LogInformation("Messagerie : boîte déconnectée par le compte {UserId}.", UserId);
            return NoContent();
        }

        public record SupportAccountRequest(string? Password);

        /// <summary>
        /// CONNECTER LA BOÎTE SUPPORT DEPUIS L'ÉCRAN (super-admin seul) : le mot de passe de support@mimiarte.com est ESSAYÉ
        /// en IMAP, puis gardé CHIFFRÉ en base ; effectif tout de suite, sans redémarrer l'API. Il n'est jamais renvoyé.
        /// </summary>
        [HttpPut("account/support")]
        [SwaggerResponse(204, "Boîte Support connectée")]
        [SwaggerResponse(400, "Mot de passe refusé par la boîte")]
        [SwaggerResponse(403, "Réservé au super-admin")]
        public async Task<IActionResult> ConnectSupport([FromBody] SupportAccountRequest r, CancellationToken ct)
        {
            if (await SuperAdminOnlyAsync(ct) is { } refusal) return refusal;
            if (!_resolver.EncryptionAvailable) return Conflict(new { code = MailboxResolver.KeyMissing, message = KeyMissingMessage });
            if (AccountProblem(Options.Support.Address, r?.Password, Options.Domain) is { } problem) return BadRequest(new { message = problem });
            var refused = await _resolver.SupportCandidate(r!.Password!).VerifyAsync(ct);
            if (refused != null) return BadRequest(new { message = refused });
            await _repo.SaveAccountAsync(MailboxKinds.SupportAccountKey, Options.Support.Address, _resolver.Protect(r.Password!), ct);
            _logger.LogInformation("Messagerie : boîte Support connectée depuis l'écran par {UserId}.", UserId);
            return NoContent();
        }

        /// <summary>Oublie le mot de passe du Support saisi à l'écran (le repli de la configuration reprend, s'il existe).</summary>
        [HttpDelete("account/support")]
        public async Task<IActionResult> DisconnectSupport(CancellationToken ct)
        {
            if (await SuperAdminOnlyAsync(ct) is { } refusal) return refusal;
            await _repo.DeleteAccountAsync(MailboxKinds.SupportAccountKey, ct);
            _logger.LogInformation("Messagerie : boîte Support déconnectée par {UserId}.", UserId);
            return NoContent();
        }

        private async Task<IActionResult?> SuperAdminOnlyAsync(CancellationToken ct)
        {
            var profile = await _access.GetProfileAsync(User, ct);
            return profile?.IsSuperAdmin == true ? null
                : StatusCode(403, new { code = RequirePermissionAttribute.MissingCode, message = "Seul le super-admin connecte la boîte Support." });
        }

        /// <summary>Les règles de « Connecter ma boîte », sans serveur : domaine imposé, adresse valide, mot de passe présent.</summary>
        public static string? AccountProblem(string? address, string? password, string domain)
        {
            if (!MailboxRules.IsValidAddress(address)) return "L’adresse de la boîte n’est pas valide.";
            if (!MailboxRules.IsAllowedAddress(address, domain))
                return $"Seule une adresse @{domain} peut être connectée (la boîte doit être hébergée chez Mimiarte).";
            if (string.IsNullOrEmpty(password)) return "Le mot de passe de la boîte est obligatoire.";
            if (password.Length > 512) return "Mot de passe trop long.";
            return null;
        }

        /// <summary>L'équipe, pour les copies : chaque compte avec l'adresse de sa boîte connectée et son adresse de connexion.</summary>
        [HttpGet("contacts")]
        public async Task<IActionResult> Contacts(CancellationToken ct)
        {
            var team = await _team.GetTeamAsync(ct);
            var boxes = await _repo.GetAddressesAsync(ct);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<object>();
            foreach (var m in team)
            {
                var name = EmailAudienceRules.DisplayName(m.FirstName, m.LastName);
                foreach (var (mail, box) in new[] { (boxes.GetValueOrDefault(m.UserId), true), (m.Email, false) })
                {
                    if (string.IsNullOrWhiteSpace(mail) || !seen.Add(mail)) continue;
                    list.Add(new { name, email = mail, team = true, mailbox = box });
                }
            }
            if (Options.Support.Configured && seen.Add(Options.Support.Address))
                list.Add(new { name = Options.Support.Name, email = Options.Support.Address, team = true, mailbox = true });
            return Ok(list);
        }

        // ---------- Dossiers ----------

        /// <summary>Une page d'un dossier (dix messages, les plus récents d'abord) ; les brouillons sont lus en base.</summary>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] string? mailbox, [FromQuery] string? folder, [FromQuery] int page = 1, CancellationToken ct = default)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            var f = MailFolders.Normalize(folder);
            page = Math.Max(1, page);
            var size = Math.Clamp(Options.PageSize, 1, 50);

            if (f == MailFolders.Drafts)
            {
                var (drafts, total) = await _repo.GetDraftsAsync(UserId, box!.Mailbox, page, size, ct);
                return Ok(new
                {
                    configured = true, address = box.Address, folder = f, page, size, total, unread = 0,
                    messages = drafts.Select(d => new
                    {
                        id = (long)d.Id, originId = d.OriginId, toAddress = d.To, subject = d.Subject,
                        excerpt = MailboxRules.Cut(System.Text.RegularExpressions.Regex.Replace(
                            d.FullHtml ? EmailFullHtml.ToPlainText(d.Html) : d.Body, @"\s+", " ").Trim(), 160),
                        date = d.UpdatedAt, read = true,
                    }),
                });
            }

            var result = await box!.Client!.ListAsync(f, page, size, ct);
            var withDraft = f == MailFolders.Inbox
                ? await _repo.GetOriginsWithDraftAsync(UserId, box.Mailbox, result.Messages.Select(m => (long)m.Id), ct)
                : new HashSet<long>();
            return Ok(new
            {
                configured = true, address = box.Address, folder = f, page, size, total = result.Total, unread = result.Unread,
                messages = result.Messages.Select(m => new
                {
                    id = (long)m.Id, m.FromName, m.FromAddress, m.ReplyTo, m.ToName, m.ToAddress, m.Subject, m.Date,
                    m.Read, m.Answered, m.Excerpt, m.HasAttachments, hasDraft = withDraft.Contains(m.Id),
                }),
                error = result.Error,
            });
        }

        /// <summary>Les pastilles des dossiers : reçus et non lus, envoyés, brouillons — en une requête.</summary>
        [HttpGet("counters")]
        public async Task<IActionResult> Counters([FromQuery] string? mailbox, CancellationToken ct)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            var imap = await box!.Client!.CountAsync(ct);
            var drafts = (await _repo.GetDraftsAsync(UserId, box.Mailbox, 1, 1, ct)).Total;
            return Ok(new { inbox = imap.Inbox, unread = imap.Unread, sent = imap.Sent, drafts, error = imap.Error });
        }

        /// <summary>Supprimer : vers la corbeille de la boîte (réception, envoyés), définitivement pour ses brouillons.</summary>
        [HttpPost("delete")]
        public async Task<IActionResult> Delete([FromBody] DeleteRequest r, [FromQuery] string? mailbox, [FromQuery] string? folder, CancellationToken ct)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            var ids = (r?.Ids ?? Array.Empty<long>()).Where(i => i > 0 && i <= uint.MaxValue).Distinct().Take(200).ToList();
            if (ids.Count == 0) return BadRequest(new { message = "Aucun message choisi." });
            var f = MailFolders.Normalize(folder);
            if (f == MailFolders.Drafts)
                return Ok(new { deleted = await _repo.DeleteDraftsAsync(UserId, box!.Mailbox, ids.Where(i => i <= int.MaxValue).Select(i => (int)i), ct) });
            try
            {
                return Ok(new { deleted = await box!.Client!.DeleteAsync(ids.Select(i => (uint)i).ToList(), f, ct) });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return StatusCode(502, new { message = "La boîte mail a refusé la suppression.", detail = ex.Message });
            }
        }

        // ---------- Brouillons ----------

        [HttpGet("drafts/reply/{originId:long}")]
        public async Task<IActionResult> ReplyDraft(long originId, [FromQuery] string? mailbox, CancellationToken ct)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct, needClient: false);
            if (refusal != null) return refusal;
            var d = await _repo.GetReplyDraftAsync(UserId, box!.Mailbox, originId, ct);
            return d == null ? NotFound() : Ok(d);
        }

        [HttpGet("drafts/{id:int}")]
        public async Task<IActionResult> Draft(int id, [FromQuery] string? mailbox, CancellationToken ct)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct, needClient: false);
            if (refusal != null) return refusal;
            var d = await _repo.GetDraftAsync(UserId, box!.Mailbox, id, ct);
            return d == null ? NotFound() : Ok(d);
        }

        /// <summary>LE BROUILLON, ENREGISTRÉ AU FIL DE LA FRAPPE : un texte vide efface le brouillon d'une réponse.</summary>
        [HttpPut("drafts")]
        public async Task<IActionResult> SaveDraft([FromBody] DraftRequest r, [FromQuery] string? mailbox, CancellationToken ct)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct, needClient: false);
            if (refusal != null) return refusal;
            if (r == null) return BadRequest(new { message = "Le brouillon est vide." });
            var body = r.Body ?? string.Empty;
            if (body.Length > 100_000) return BadRequest(new { message = "Le brouillon est trop long." });
            // HTML COMPLET : seulement pour un nouveau message (une réponse garde la mise en page du fil).
            var html = r.OriginId is > 0 ? null : r.Html;
            var fullHtml = r.OriginId is not > 0 && r.FullHtml;
            if (EmailFullHtmlRules.LengthProblem(html) is { } tooLong) return BadRequest(new { message = tooLong });
            var cc = MailboxRules.Join(r.Cc);
            var bcc = MailboxRules.Join(r.Bcc);

            if (r.OriginId is long origin && origin > 0)
            {
                if (string.IsNullOrWhiteSpace(body) && cc == null && bcc == null)
                {
                    await _repo.DeleteReplyDraftAsync(UserId, box!.Mailbox, origin, ct);
                    return NoContent();
                }
            }
            else if (string.IsNullOrWhiteSpace(body) && string.IsNullOrWhiteSpace(html) && string.IsNullOrWhiteSpace(r.Subject) && string.IsNullOrWhiteSpace(r.To) && cc == null && bcc == null)
            {
                if (r.Id is int id) await _repo.DeleteDraftsAsync(UserId, box!.Mailbox, new[] { id }, ct);
                return NoContent();
            }

            var saved = await _repo.SaveDraftAsync(UserId, box!.Mailbox, new MailDraftInput(r.Id, r.OriginId, r.To, r.Subject, body, cc, bcc, html, fullHtml), ct);
            return Ok(saved);
        }

        // ---------- Messages ----------

        /// <summary>Un message avec son corps NETTOYÉ ; les images distantes restent bloquées sauf <c>images=true</c>.</summary>
        [HttpGet("{id:long}")]
        public async Task<IActionResult> Read(long id, [FromQuery] string? mailbox, [FromQuery] string? folder, [FromQuery] bool images = false, CancellationToken ct = default)
        {
            if (id <= 0 || id > uint.MaxValue) return NotFound();
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            var m = await box!.Client!.ReadAsync((uint)id, MailFolders.Normalize(folder), images, ct);
            return m == null ? NotFound(new { message = "Ce message n’existe plus." }) : Ok(m);
        }

        [HttpGet("{id:long}/attachment")]
        public async Task<IActionResult> Attachment(long id, [FromQuery] string name, [FromQuery] string? mailbox, [FromQuery] string? folder, CancellationToken ct)
        {
            if (id <= 0 || id > uint.MaxValue || string.IsNullOrWhiteSpace(name)) return NotFound();
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            var piece = await box!.Client!.AttachmentAsync((uint)id, MailFolders.Normalize(folder), name, ct);
            if (piece == null) return NotFound();
            // Téléchargée, jamais affichée dans la page de l'administration (pas de HTML servi depuis notre origine).
            var type = piece.Value.ContentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) ? "application/octet-stream" : piece.Value.ContentType;
            return File(piece.Value.Data, type, piece.Value.FileName);
        }

        [HttpPost("{id:long}/read")]
        public async Task<IActionResult> MarkRead(long id, [FromQuery] bool read, [FromQuery] string? mailbox, [FromQuery] string? folder, CancellationToken ct)
        {
            if (id <= 0 || id > uint.MaxValue) return NotFound();
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            try
            {
                await box!.Client!.MarkReadAsync((uint)id, MailFolders.Normalize(folder), read, ct);
                return NoContent();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return StatusCode(502, new { detail = ex.Message });
            }
        }

        [HttpPost("read-all")]
        public async Task<IActionResult> MarkAllRead([FromQuery] string? mailbox, [FromQuery] string? folder, CancellationToken ct)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            try
            {
                return Ok(new { marked = await box!.Client!.MarkAllReadAsync(MailFolders.Normalize(folder), ct) });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return StatusCode(502, new { detail = ex.Message });
            }
        }

        /// <summary>
        /// RÉPONDRE, DANS LE FIL : la salutation est ajoutée toute seule, la signature est celle de la boîte (Support :
        /// le modèle attribué à la boîte Support ; Ma boîte : celui de la personne), la copie va dans « Envoyés ».
        /// </summary>
        [HttpPost("{id:long}/reply")]
        public async Task<IActionResult> Reply(long id, [FromBody] ReplyRequest r, [FromQuery] string? mailbox, CancellationToken ct)
        {
            if (id <= 0 || id > uint.MaxValue) return NotFound();
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            if (string.IsNullOrWhiteSpace(r?.Body)) return BadRequest(new { message = "La réponse est vide." });
            if (r.Body.Length > 100_000) return BadRequest(new { message = "La réponse est trop longue." });

            var (cc, ccError) = MailboxRules.ParseAddresses(r.Cc);
            var (bcc, bccError) = MailboxRules.ParseAddresses(r.Bcc, cc);
            if ((ccError ?? bccError) is { } error) return BadRequest(new { message = error });
            foreach (var a in cc.Concat(bcc))
                if (await _filter.IsBlockedAsync(a, null, ct)) return BadRequest(new { message = $"L’adresse {a} est bannie : elle ne reçoit plus aucun e-mail." });

            var signature = await SignatureAsync(box!, ct);
            string? subject = null;
            string? html = null;
            int? customerId = null;
            var result = await box!.Client!.ReplyAsync((uint)id, async origin =>
            {
                // UNE ADRESSE BANNIE NE REÇOIT PLUS RIEN, réponse comprise : lever ici arrête l'envoi avant qu'il parte.
                if (await _filter.IsBlockedAsync(origin.FromAddress, null, ct))
                    throw new MailboxRefusedException("Cette adresse est bannie : elle ne reçoit plus aucun e-mail.");
                var customer = (await _customers.FindByEmailsAsync(new[] { origin.FromAddress! }, ct)).FirstOrDefault();
                customerId = customer?.CustomerId;
                subject = MailboxRules.ReplySubject(origin.Subject);
                var body = MailboxComposition.ReplyBody(
                    MailboxRules.Greeting(origin.FromName, customer?.FirstName, customer?.LastName),
                    r.Body, signature, origin.Date, origin.Text ?? origin.Excerpt);
                var composed = _composer.Compose(subject, string.IsNullOrWhiteSpace(origin.Subject) ? "Votre message" : origin.Subject,
                    body, null, MailboxComposition.Footer(box.IsSupport));
                html = composed.Html;
                return composed;
            }, cc, bcc, ct);

            if (!result.Sent) return StatusCode(500, new { message = "La réponse n’a pas pu être envoyée.", detail = result.Detail });

            await LogAsync(result.Recipient!, customerId, subject ?? "Réponse", html, ct);
            await _repo.DeleteReplyDraftAsync(UserId, box.Mailbox, id, ct);
            return Ok(new
            {
                message = "Réponse envoyée.", recipient = result.Recipient, cc, bcc, serverReply = result.ServerReply, copySaved = result.CopySaved,
            });
        }

        /// <summary>
        /// APERÇU D'UNE RÉPONSE, composée EXACTEMENT comme <see cref="Reply"/> (salutation, signature de la boîte, message
        /// cité, pied) — rien n'est envoyé.
        /// </summary>
        [HttpPost("{id:long}/reply/preview")]
        public async Task<IActionResult> ReplyPreview(long id, [FromBody] ReplyRequest r, [FromQuery] string? mailbox, CancellationToken ct)
        {
            if (id <= 0 || id > uint.MaxValue) return NotFound();
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            if (string.IsNullOrWhiteSpace(r?.Body)) return BadRequest(new { message = "Écrivez d’abord la réponse." });
            if (r.Body.Length > 100_000) return BadRequest(new { message = "La réponse est trop longue." });

            var origin = await box!.Client!.ReadAsync((uint)id, MailFolders.Inbox, false, ct);
            if (origin == null) return NotFound(new { message = "Ce message n’existe plus." });

            // Comme à l'envoi : « Répondre à » d'abord (formulaire de contact), sinon l'expéditeur.
            var toAddress = origin.ReplyTo ?? origin.FromAddress;
            var toName = origin.ReplyTo != null ? null : origin.FromName;
            var customer = string.IsNullOrWhiteSpace(toAddress) ? null
                : (await _customers.FindByEmailsAsync(new[] { toAddress! }, ct)).FirstOrDefault();

            var signature = await SignatureAsync(box, ct);
            var subject = MailboxRules.ReplySubject(origin.Subject);
            var body = MailboxComposition.ReplyBody(
                MailboxRules.Greeting(toName, customer?.FirstName, customer?.LastName),
                r.Body, signature, origin.Date, origin.Text ?? origin.Excerpt);
            var composed = _composer.Compose(subject, string.IsNullOrWhiteSpace(origin.Subject) ? "Votre message" : origin.Subject,
                body, null, MailboxComposition.Footer(box.IsSupport));
            return Ok(new { subject, to = toAddress, html = _composer.PreviewHtml(composed) });
        }

        // ---------- Modèles (School IA : la colonne « Templates » d'« Écrire à un parent ») ----------

        /// <summary>
        /// LES MODÈLES DE DIFFUSION, lisibles depuis la Messagerie (avec le seul droit « messagerie ») : seuls les modèles de
        /// diffusion sont proposés — un courriel automatique part tout seul (School IA, natureFixe).
        /// </summary>
        [HttpGet("templates")]
        public async Task<IActionResult> Templates(CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            return Ok((await _emails.GetTemplatesAsync(ct)).Where(t => t.Nature == EmailTemplateNatures.Diffusion)
                .Select(t => EmailTemplateView.Summary(t, now)));
        }

        /// <summary>Un modèle de diffusion : objet, titre, message, pièces (sans leur contenu).</summary>
        [HttpGet("templates/{templateId:int}")]
        public async Task<IActionResult> Template(int templateId, CancellationToken ct)
        {
            var t = await _emails.GetTemplateAsync(templateId, ct);
            if (t == null || t.Nature != EmailTemplateNatures.Diffusion) return NotFound(new { message = "Modèle introuvable." });
            return Ok(new { t.Id, t.Name, t.Description, t.Theme, t.Subject, t.Title, t.Body, t.FullHtml, t.IsFullHtml, t.Pieces });
        }

        /// <summary>
        /// « ÉCRIRE UN NOUVEAU MESSAGE » depuis la boîte choisie : salutation, signature de la boîte, documents joints (5 Mo).
        /// <paramref name="templateId"/> : le message vient d'un modèle — ses images et documents sont joints, et ses variables
        /// ({{prenom}}, {{nom}}) sont remplacées pour le destinataire (le client trouvé à cette adresse).
        /// <paramref name="fullHtml"/> : le mode « HTML complet » (School IA) — <paramref name="html"/> part tel quel, sans
        /// le gabarit, sans salutation ni signature (la maquette porte les siennes), nettoyé, variables remplacées.
        /// </summary>
        [HttpPost("send")]
        [RequestSizeLimit(7 * 1024 * 1024)]
        public async Task<IActionResult> Send([FromForm] string? to, [FromForm] string? subject, [FromForm] string? body,
            [FromForm] List<string>? cc, [FromForm] List<string>? bcc, [FromForm] int? draftId, [FromForm] List<IFormFile>? documents,
            [FromQuery] string? mailbox, CancellationToken ct, [FromForm] int? templateId = null,
            [FromForm] string? html = null, [FromForm] bool fullHtml = false)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            to = to?.Trim();
            if (!MailboxRules.IsValidAddress(to)) return BadRequest(new { message = "L’adresse du destinataire n’est pas valide." });
            if (string.IsNullOrWhiteSpace(subject)) return BadRequest(new { message = "L’objet est obligatoire." });
            if (fullHtml)
            {
                // Un message de la Messagerie n'est jamais une offre : pas de {{lien_desinscription}} (vérifié plus bas).
                if (EmailFullHtmlRules.SendProblem(true, html, false) is { } htmlProblem) return BadRequest(new { message = htmlProblem });
                if (subject.Length > 200) return BadRequest(new { message = "Objet trop long." });
            }
            else
            {
                if (string.IsNullOrWhiteSpace(body)) return BadRequest(new { message = "Le message est vide." });
                if (subject.Length > 200 || body.Length > 100_000) return BadRequest(new { message = "Objet ou message trop long." });
            }
            var (ccList, ccError) = MailboxRules.ParseAddresses(cc, new[] { to! });
            var (bccList, bccError) = MailboxRules.ParseAddresses(bcc, ccList.Append(to!));
            if ((ccError ?? bccError) is { } error) return BadRequest(new { message = error });
            foreach (var a in ccList.Concat(bccList).Prepend(to!))
                if (await _filter.IsBlockedAsync(a, null, ct)) return BadRequest(new { message = $"L’adresse {a} est bannie : elle ne reçoit plus aucun e-mail." });

            // LE MODÈLE CHOISI : ses pièces, et jamais d'offre depuis la Messagerie (pas de consentement vérifié ici).
            IReadOnlyList<EmailPiece> templatePieces = Array.Empty<EmailPiece>();
            if (templateId is int tid)
            {
                var template = await _emails.GetTemplateAsync(tid, ct);
                if (template == null || template.Nature != EmailTemplateNatures.Diffusion) return BadRequest(new { message = "Le modèle choisi n’existe plus." });
                templatePieces = await _emails.GetPiecesAsync(tid, ct);
            }
            if (EmailMarkup.ContainsUnsubscribeVariable(subject, fullHtml ? html : body))
                return BadRequest(new { message = "Ce message contient {{lien_desinscription}} : c’est une offre. Envoyez-la depuis « Message de diffusion » (seuls les clients inscrits aux offres la reçoivent), ou retirez cette variable." });
            var templateImages = templatePieces.Where(p => p.Kind == EmailPieceKinds.Image).OrderBy(p => p.Position).ToList();
            var templateDocuments = templatePieces.Where(p => p.Kind == EmailPieceKinds.Document).OrderBy(p => p.Position).ToList();

            var files = documents ?? new List<IFormFile>();
            if (files.Sum(f => f.Length) + templatePieces.Sum(p => (long)p.Data.Length) > _emailOptions.MaxPiecesBytes)
                return BadRequest(new { message = $"Les documents dépassent {_emailOptions.MaxPiecesBytes / (1024 * 1024)} Mo." });
            var attachments = new List<MailAttachment>();
            foreach (var f in files.Take(10))
            {
                using var memory = new MemoryStream();
                await f.CopyToAsync(memory, ct);
                attachments.Add(new MailAttachment(Path.GetFileName(f.FileName), string.IsNullOrWhiteSpace(f.ContentType) ? "application/octet-stream" : f.ContentType, memory.ToArray()));
            }

            attachments.InsertRange(0, templateDocuments.Select(d => new MailAttachment(d.FileName, d.ContentType, d.Data)));

            var customer = (await _customers.FindByEmailsAsync(new[] { to! }, ct)).FirstOrDefault();
            var signature = await SignatureAsync(box!, ct);
            // Les variables du modèle sont remplacées pour CE destinataire (vides si l'adresse n'est pas celle d'un client).
            var variables = MailboxComposition.TemplateVariables(customer?.FirstName, customer?.LastName);
            var finalSubject = EmailMarkup.ReplaceVariables(subject, variables).Trim();
            if (finalSubject.Length == 0) finalSubject = subject.Trim();
            ComposedEmail composed;
            if (fullHtml)
            {
                // HTML COMPLET : tel quel (nettoyé, variables échappées), version texte écrite depuis lui, logos et images
                // du modèle joints s'ils sont cités (cid:) ; ni salutation, ni signature, ni gabarit.
                (composed, _) = _composer.ComposeDraft(
                    new MessageDraft(subject, null, string.Empty, templateImages, html ?? string.Empty),
                    new MessageContext(false, null, customer?.FirstName, customer?.LastName, null, FooterHtml: MailboxComposition.Footer(box!.IsSupport)));
                if (finalSubject != composed.Subject) composed = composed with { Subject = finalSubject };
            }
            else
            {
                var bodyHtml = MailboxComposition.NewMessageBody(MailboxRules.Greeting(null, customer?.FirstName, customer?.LastName), body!, signature,
                               variables, templateImages.Count)
                           + EmailLayout.AttachmentsBlock(attachments.Select(a => a.FileName).ToList());
                composed = _composer.Compose(finalSubject, finalSubject, bodyHtml, null, MailboxComposition.Footer(box!.IsSupport));
                if (templateImages.Count > 0)
                {
                    var inline = composed.InlineImages.ToList();
                    for (var i = 0; i < templateImages.Count; i++)
                    {
                        var cid = EmailMarkup.ImageContentId(i + 1);
                        if (composed.Html.Contains($"cid:{cid}\"", StringComparison.Ordinal))
                            inline.Add(new EmailInlineImage(cid, templateImages[i].FileName, templateImages[i].ContentType, templateImages[i].Data));
                    }
                    composed = composed with { InlineImages = inline };
                }
            }
            var result = await box!.Client!.SendAsync(new NewMailboxMessage(to!, ccList, bccList, composed, attachments), ct);
            if (!result.Sent) return StatusCode(500, new { message = "Le message n’a pas pu être envoyé.", detail = result.Detail });

            await LogAsync(result.Recipient!, customer?.CustomerId, composed.Subject, composed.Html, ct);
            if (draftId is int d) await _repo.DeleteDraftsAsync(UserId, box.Mailbox, new[] { d }, ct);
            return Ok(new { message = "Message envoyé.", recipient = result.Recipient, cc = ccList, bcc = bccList, serverReply = result.ServerReply, copySaved = result.CopySaved });
        }

        public sealed record PreviewRequest(string? To, string? Subject, string? Body, int? TemplateId, string? Html, bool FullHtml,
            List<string>? DocumentNames);

        /// <summary>
        /// Aperçu d'un nouveau message, composé EXACTEMENT comme à l'envoi (gabarit, salutation, signature de la boîte, pied,
        /// variables remplacées pour le destinataire s'il est client ; HTML complet nettoyé) — rien n'est envoyé.
        /// </summary>
        [HttpPost("preview")]
        public async Task<IActionResult> Preview([FromBody] PreviewRequest r, [FromQuery] string? mailbox, CancellationToken ct)
        {
            var (box, refusal) = await OpenAsync(mailbox, ct);
            if (refusal != null) return refusal;
            var to = r.To?.Trim();
            var subject = string.IsNullOrWhiteSpace(r.Subject) ? "(sans objet)" : r.Subject!.Trim();
            if (r.FullHtml)
            {
                if (EmailFullHtmlRules.SendProblem(true, r.Html, false) is { } htmlProblem) return BadRequest(new { message = htmlProblem });
            }
            else if (string.IsNullOrWhiteSpace(r.Body)) return BadRequest(new { message = "Écrivez d’abord le message." });

            IReadOnlyList<EmailPiece> images = Array.Empty<EmailPiece>();
            if (r.TemplateId is int tid && (await _emails.GetTemplateAsync(tid, ct))?.Nature == EmailTemplateNatures.Diffusion)
                images = (await _emails.GetPiecesAsync(tid, ct)).Where(p => p.Kind == EmailPieceKinds.Image).OrderBy(p => p.Position).ToList();

            // Le destinataire est-il un client ? Son prénom remplit la salutation et les variables, comme à l'envoi.
            var customer = MailboxRules.IsValidAddress(to) ? (await _customers.FindByEmailsAsync(new[] { to! }, ct)).FirstOrDefault() : null;
            var variables = MailboxComposition.TemplateVariables(customer?.FirstName, customer?.LastName);
            var finalSubject = EmailMarkup.ReplaceVariables(subject, variables).Trim();
            ComposedEmail composed;
            if (r.FullHtml)
            {
                (composed, _) = _composer.ComposeDraft(
                    new MessageDraft(subject, null, string.Empty, images, r.Html ?? string.Empty),
                    new MessageContext(false, null, customer?.FirstName, customer?.LastName, null, FooterHtml: MailboxComposition.Footer(box!.IsSupport)));
            }
            else
            {
                var signature = await SignatureAsync(box!, ct);
                var bodyHtml = MailboxComposition.NewMessageBody(MailboxRules.Greeting(null, customer?.FirstName, customer?.LastName), r.Body!, signature,
                                   variables, images.Count)
                               + EmailLayout.AttachmentsBlock((r.DocumentNames ?? new List<string>()).Take(10).ToList());
                composed = _composer.Compose(finalSubject, finalSubject, bodyHtml, null, MailboxComposition.Footer(box!.IsSupport));
                if (images.Count > 0)
                {
                    var inline = composed.InlineImages.ToList();
                    for (var i = 0; i < images.Count; i++)
                        inline.Add(new EmailInlineImage(EmailMarkup.ImageContentId(i + 1), images[i].FileName, images[i].ContentType, images[i].Data));
                    composed = composed with { InlineImages = inline };
                }
            }
            return Ok(new
            {
                subject = finalSubject.Length > 0 ? finalSubject : composed.Subject,
                from = box!.Address,
                recipientIsCustomer = customer != null,
                html = _composer.PreviewHtml(composed),
            });
        }

        // ---------- Outils ----------

        private const string KeyMissingMessage =
            "La clé de chiffrement des boîtes manque sur le serveur (Mailboxes:EncryptionKey ou MIMIARTE_MAILBOX_KEY) : aucune boîte ne peut être connectée.";

        /// <summary>
        /// La boîte demandée, ou la réponse à renvoyer : 403 sans le droit « Boîte Support », 409 avec un code que l'écran
        /// sait lire (« a_configurer » : formulaire de connexion ; « support_non_configure » : explication).
        /// </summary>
        private async Task<(ResolvedMailbox? Box, IActionResult? Refusal)> OpenAsync(string? mailbox, CancellationToken ct, bool needClient = true)
        {
            var wanted = MailboxKinds.Normalize(mailbox);
            if (wanted == MailboxKinds.Support)
            {
                var profile = await _access.GetProfileAsync(User, ct);
                if (profile?.Has(AdminPermissions.MessagerieSupport) != true)
                    return (null, StatusCode(403, new { code = RequirePermissionAttribute.MissingCode, message = "La boîte Support demande le droit « Boîte Support ». Demandez-le au super-admin." }));
            }
            var box = await _resolver.ResolveAsync(UserId, wanted, ct);
            if (box.Client != null || (!needClient && (box.IsSupport || box.Problem is MailboxResolver.Unreadable)))
                return (box, null);
            var superAdmin = box.IsSupport && (await _access.GetProfileAsync(User, ct))?.IsSuperAdmin == true;
            return (null, Conflict(new
            {
                code = box.Problem,
                mailbox = box.Mailbox,
                // Le Support se connecte depuis l'écran, par le super-admin seul.
                canConnect = !box.IsSupport || superAdmin,
                message = box.Problem switch
                {
                    MailboxResolver.KeyMissing => KeyMissingMessage,
                    MailboxResolver.Unreadable => "Le mot de passe enregistré ne peut plus être lu : saisissez-le de nouveau.",
                    MailboxResolver.SupportNotConfigured => superAdmin
                        ? "Connectez la boîte Support pour que l’équipe puisse y lire et y répondre."
                        : "La boîte Support n’est pas encore connectée par le super-admin.",
                    _ => $"Connectez d’abord votre boîte @{Options.Domain} pour lire et envoyer vos messages.",
                },
                address = box.Address ?? Suggested(UserEmail),
            }));
        }

        /// <summary>La signature selon la boîte : celle attribuée à la boîte Support, ou celle de la personne connectée.</summary>
        private Task<string> SignatureAsync(ResolvedMailbox box, CancellationToken ct) => box.IsSupport
            ? _composer.SignatureForSupportAsync(Options.Support.Name, Options.Support.Address, Options.Support.DefaultTitle, ct)
            : _composer.SignatureForUserAsync(UserId, ct, box.Address);

        private async Task LogAsync(string recipient, int? customerId, string subject, string? html, CancellationToken ct)
        {
            try
            {
                await _emails.AddLogAsync(new EmailLogWrite(recipient, customerId, subject, EmailKinds.Client, EmailStatuses.Sent, null, UserEmail, html, null), ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Historique des e-mails : réponse non inscrite.");
            }
        }

        /// <summary>L'adresse de connexion proposée d'office quand elle est au nom du site.</summary>
        private string? Suggested(string? email) =>
            MailboxRules.IsAllowedAddress(email, Options.Domain) ? email : null;
    }
}
