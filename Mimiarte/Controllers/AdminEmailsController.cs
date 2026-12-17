using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Emails;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Admin · E-mails (repris de School IA, « Message de diffusion » et « Écrire à un parent ») : modèles, aperçu,
    /// destinataires par groupes, envoi groupé en arrière-plan, envoi à un client précis, envoi de test à soi-même.
    /// GARDE-FOUS : une offre ne part qu'aux inscrits aux offres, avec lien de désinscription ; une information ne peut
    /// pas contenir {{lien_desinscription}} ; adresses bannies écartées ; un seul envoi groupé à la fois ; plafond de
    /// destinataires ; 5 Mo de pièces ; en développement, tout part vers la boîte de test.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Emails)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Droit « emails » requis")]
    [Route("api/admin/emails")]
    public class AdminEmailsController : Controller
    {
        /// <param name="FullHtml">Le HTML complet (gardé même case décochée) ; null : inchangé.</param>
        /// <param name="IsFullHtml">Case « HTML complet » ; null : inchangée.</param>
        public record TemplateRequest(string? Name, string? Description, string? Subject, string? Title, string? Body,
            string? Theme = null, string? Nature = null, string? FullHtml = null, bool? IsFullHtml = null);
        public record ComposeRequest(int? TemplateId, string? Subject, string? Title, string? Body, bool Promotion, bool Sign,
            string? FullHtml = null, bool IsFullHtml = false);
        public record AudienceRequest(bool Promotion, List<string>? Segments, string? Subject);
        public record SendRequest(int TemplateId, bool Promotion, List<string>? Segments, List<string>? Excluded, bool Sign);
        public record SendOneRequest(int TemplateId, bool Promotion, int? CustomerId, string? Email, bool Sign);

        public const string InformationWithUnsubscribe =
            "Ce message contient {{lien_desinscription}} : c’est une offre. Cochez « Offre / nouveauté » (seuls les clients inscrits aux offres la recevront), ou retirez cette variable pour l’envoyer comme une information.";

        public const string AutomaticNotSentHere = "Un courriel automatique ne s’envoie pas d’ici : il part tout seul, selon sa programmation.";

        private static readonly ConcurrentDictionary<string, DateTime> LastTest = new();
        private static readonly TimeSpan TestInterval = TimeSpan.FromSeconds(15);

        private readonly IEmailRepository _repo;
        private readonly EmailAudienceService _audience;
        private readonly IEmailAudienceRepository _audienceRepo;
        private readonly IEmailComposer _composer;
        private readonly IMailer _mailer;
        private readonly IMailTransport _transport;
        private readonly EmailCampaignRunner _runner;
        private readonly UnsubscribeLinks _links;
        private readonly EmailTeamReader _team;
        private readonly EmailOptions _options;

        public AdminEmailsController(IEmailRepository repo, EmailAudienceService audience, IEmailAudienceRepository audienceRepo,
            IEmailComposer composer, IMailer mailer, IMailTransport transport, EmailCampaignRunner runner, UnsubscribeLinks links,
            EmailTeamReader team, IOptions<EmailOptions> options)
        {
            _repo = repo;
            _audience = audience;
            _audienceRepo = audienceRepo;
            _composer = composer;
            _mailer = mailer;
            _transport = transport;
            _runner = runner;
            _links = links;
            _team = team;
            _options = options.Value;
        }

        /// <summary>
        /// LES E-MAILS DE NO-REPLY@ PARTENT SANS SIGNATURE (demande du propriétaire, comme les e-mails système de School IA) :
        /// une signature personnelle sous une adresse qui ne lit pas ses réponses invite à répondre dans le vide. Pour
        /// écrire à un client en son nom, avec sa signature : Messagerie › « Écrire un nouveau message ». La case « Sign »
        /// des anciennes requêtes est ignorée.
        /// </summary>
        public const string? NoReplySignature = null;

        private string? UserId => User.FindFirst("sub")?.Value;
        private string? UserEmail => User.FindFirst("email")?.Value;

        // ---------- Réglages de l'écran ----------

        /// <summary>De quelle adresse part le message, la boîte de test en développement, les groupes et variables.</summary>
        [HttpGet("settings")]
        public async Task<IActionResult> Settings(CancellationToken ct)
        {
            var (address, name) = _transport.Sender;
            return Ok(new
            {
                sender = new { address, name },
                devRedirect = _transport.DevRedirect,
                configurationProblem = _transport.ConfigurationProblem,
                unsubscribeAvailable = _links.Available,
                replyTo = _options.ReplyTo,
                maxPiecesBytes = _options.MaxPiecesBytes,
                maxRecipients = _options.MaxRecipients,
                me = new { email = UserEmail },
                segments = EmailSegments.All.Select(s => new { code = s.Code, label = s.Label }),
                variables = EmailMarkup.KnownVariables.Select(v => new { key = v.Key, label = v.Label }),
                // Courriels automatiques (School IA, « Automatique ») : déclencheurs, catégories, groupes, rythme du moteur.
                automation = new
                {
                    triggers = EmailTriggers.All.Select(t => new { code = t.Code, label = t.Label, eventPhrase = t.EventPhrase, forcedPurpose = t.ForcedPurpose, orderBased = t.OrderBased }),
                    themes = EmailAutomationDefaults.Themes,
                    intervalMinutes = HttpContext.RequestServices.GetService<Microsoft.Extensions.Options.IOptions<EmailAutomationOptions>>()?.Value.IntervalMinutes ?? 5,
                    enabled = HttpContext.RequestServices.GetService<Microsoft.Extensions.Options.IOptions<EmailAutomationOptions>>()?.Value.Enabled ?? true,
                },
                // Plus de signature personnelle ici : ces messages partent de no-reply@ (voir NoReplySignature).
                mySignature = (string?)null,
            });
        }

        // ---------- Modèles ----------

        /// <param name="nature">diffusion (par défaut) ou automatique — les deux onglets du panneau « Templates ».</param>
        [HttpGet("templates")]
        public async Task<IActionResult> Templates([FromQuery] string? nature, CancellationToken ct)
        {
            var wanted = EmailTemplateNatures.Normalize(nature);
            var now = DateTime.UtcNow;
            return Ok((await _repo.GetTemplatesAsync(ct)).Where(t => t.Nature == wanted).Select(t => EmailTemplateView.Summary(t, now)));
        }

        [HttpGet("templates/{id:int}")]
        public async Task<IActionResult> Template(int id, [FromServices] IEmailAutomationRepository automations, CancellationToken ct)
        {
            var t = await _repo.GetTemplateAsync(id, ct);
            if (t == null) return NotFound(new { message = "Modèle introuvable." });
            var now = DateTime.UtcNow;
            var stats = t.Nature == EmailTemplateNatures.Automatic ? await automations.GetStatsAsync(id, now, ct) : null;
            return Ok(EmailTemplateView.Detail(t, now, stats));
        }

        [HttpPost("templates")]
        [SwaggerResponse(201, "Modèle créé")]
        public async Task<IActionResult> CreateTemplate([FromBody] TemplateRequest r, CancellationToken ct)
        {
            if (Validate(r) is { } error) return BadRequest(new { message = error });
            var t = await _repo.CreateTemplateAsync(new EmailTemplateInput(r.Name, r.Description, r.Subject, r.Title, r.Body, r.Theme ?? string.Empty, r.Nature,
                r.FullHtml, r.IsFullHtml), ct);
            return StatusCode(201, EmailTemplateView.Detail(t, DateTime.UtcNow, null));
        }

        [HttpPut("templates/{id:int}")]
        public async Task<IActionResult> UpdateTemplate(int id, [FromBody] TemplateRequest r, CancellationToken ct)
        {
            if (Validate(r) is { } error) return BadRequest(new { message = error });
            var existing = await _repo.GetTemplateAsync(id, ct);
            if (existing == null) return NotFound(new { message = "Modèle introuvable." });
            // Le contenu qui partira après l'enregistrement : le HTML complet si la case est cochée, sinon le texte.
            var isFullHtml = r.IsFullHtml ?? existing.IsFullHtml;
            var content = isFullHtml ? r.FullHtml ?? existing.FullHtml : r.Body;
            var shownTitle = isFullHtml ? null : r.Title;
            // UN E-MAIL DE COMMANDE GARDE LE GABARIT (le récapitulatif de la commande y est ajouté par le serveur).
            if (isFullHtml && !existing.IsFullHtml && OrderEmailCodes.IsOrderEmail(existing.Code))
                return BadRequest(new { message = EmailFullHtmlRules.NotForOrderEmails });
            // UN COURRIEL DE SERVICE ALLUMÉ NE REÇOIT PAS {{lien_desinscription}} : il partirait à tous avec un lien d'offre.
            if (existing.Automation is { Active: true } a && a.Purpose != EmailPurposes.Commercial
                && EmailMarkup.ContainsUnsubscribeVariable(r.Subject, shownTitle, content))
                return BadRequest(new { message = EmailAutomationRules.ServiceWithUnsubscribe });
            // UN COURRIEL COMMERCIAL ALLUMÉ EN HTML COMPLET GARDE SON LIEN DE DÉSINSCRIPTION.
            if (existing.Automation is { Active: true } c && c.Purpose == EmailPurposes.Commercial
                && EmailFullHtmlRules.SendProblem(isFullHtml, content, true) is { } htmlProblem)
                return BadRequest(new { message = htmlProblem });
            var t = await _repo.UpdateTemplateAsync(id, new EmailTemplateInput(r.Name, r.Description, r.Subject, r.Title, r.Body, r.Theme,
                FullHtml: r.FullHtml, IsFullHtml: r.IsFullHtml), ct);
            return t == null ? NotFound(new { message = "Modèle introuvable." }) : Ok(EmailTemplateView.Detail(t, DateTime.UtcNow, null));
        }

        [HttpDelete("templates/{id:int}")]
        public async Task<IActionResult> DeleteTemplate(int id, CancellationToken ct)
        {
            if (_runner.State is { Running: true }) return Conflict(new { message = "Un envoi est en cours : attendez qu’il se termine." });
            // LES COURRIELS CRÉÉS D'OFFICE NE SE SUPPRIMENT PAS (School IA, EstRelieAUnEnvoi) : ils s'éteignent.
            var t = await _repo.GetTemplateAsync(id, ct);
            if (t?.Code != null) return BadRequest(new { message = "Ce courriel créé d’office ne se supprime pas : éteignez-le pour qu’il ne parte plus." });
            return await _repo.DeleteTemplateAsync(id, ct) ? NoContent() : NotFound(new { message = "Modèle introuvable." });
        }

        private static string? Validate(TemplateRequest r)
        {
            if (r.Subject?.Length > 150) return "L’objet ne doit pas dépasser 150 caractères.";
            if (r.Title?.Length > 150) return "Le titre ne doit pas dépasser 150 caractères.";
            if (r.Name?.Length > 120) return "Le nom ne doit pas dépasser 120 caractères.";
            if (r.Description?.Length > 500) return "La description ne doit pas dépasser 500 caractères.";
            if (r.Theme?.Length > 60) return "La catégorie ne doit pas dépasser 60 caractères.";
            if (r.Body?.Length > 50_000) return "Le message est trop long.";
            if (EmailFullHtmlRules.LengthProblem(r.FullHtml) is { } tooLong) return tooLong;
            return null;
        }

        /// <summary>Ajoute une image (à placer avec [image:N]) ou un document joint. 5 Mo au plus pour toutes les pièces.</summary>
        [HttpPost("templates/{id:int}/pieces")]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> AddPiece(int id, [FromForm] string kind, IFormFile? file, CancellationToken ct)
        {
            if (!EmailPieceKinds.IsValid(kind)) return BadRequest(new { message = "Type de pièce inconnu." });
            if (file == null || file.Length == 0) return BadRequest(new { message = "Fichier manquant." });
            var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
            if (kind == EmailPieceKinds.Image && contentType is not ("image/png" or "image/jpeg" or "image/gif" or "image/webp"))
                return BadRequest(new { message = "Image refusée : PNG, JPEG, GIF ou WebP seulement." });
            var existing = await _repo.GetTemplateAsync(id, ct);
            if (existing == null) return NotFound(new { message = "Modèle introuvable." });
            var total = existing.Pieces.Sum(p => p.Size) + file.Length;
            if (total > _options.MaxPiecesBytes)
                return BadRequest(new { message = $"Pièces trop lourdes : {total / 1024:N0} Ko sur {_options.MaxPiecesBytes / 1024:N0} Ko autorisés. Au-delà, beaucoup de messageries refusent le message." });

            using var mem = new MemoryStream();
            await file.CopyToAsync(mem, ct);
            var name = Path.GetFileName(file.FileName);
            var piece = await _repo.AddPieceAsync(id, kind, string.IsNullOrWhiteSpace(name) ? "fichier" : name, contentType, mem.ToArray(), ct);
            return piece == null ? NotFound(new { message = "Modèle introuvable." }) : Ok(piece);
        }

        [HttpGet("templates/{id:int}/pieces/{pieceId:int}")]
        public async Task<IActionResult> GetPiece(int id, int pieceId, CancellationToken ct)
        {
            var p = await _repo.GetPieceAsync(id, pieceId, ct);
            return p == null ? NotFound() : File(p.Data, p.ContentType, p.FileName);
        }

        [HttpDelete("templates/{id:int}/pieces/{pieceId:int}")]
        public async Task<IActionResult> DeletePiece(int id, int pieceId, CancellationToken ct) =>
            await _repo.DeletePieceAsync(id, pieceId, ct) ? NoContent() : NotFound(new { message = "Pièce introuvable." });

        // ---------- Aperçu et test ----------

        /// <summary>Le message tel qu'un client le recevra (avec les pièces du modèle), à votre nom pour les variables.</summary>
        [HttpPost("preview")]
        [Produces("text/html")]
        public async Task<IActionResult> Preview([FromBody] ComposeRequest r, CancellationToken ct)
        {
            var (email, _, error) = await ComposeForMeAsync(r, ct);
            if (error != null) return BadRequest(new { message = error });
            return Content(_composer.PreviewHtml(email!), "text/html; charset=utf-8");
        }

        /// <summary>ENVOI DE TEST À SOI-MÊME : le message part à votre adresse (en développement : la boîte de test), objet préfixé « [TEST] ».</summary>
        [HttpPost("test")]
        public async Task<IActionResult> Test([FromBody] ComposeRequest r, CancellationToken ct)
        {
            var to = UserEmail;
            if (string.IsNullOrWhiteSpace(to)) return BadRequest(new { message = "Votre compte n’a pas d’adresse e-mail." });
            var key = UserId ?? to;
            var now = DateTime.UtcNow;
            if (LastTest.TryGetValue(key, out var last) && now - last < TestInterval)
                return StatusCode(429, new { message = "Un test vient de partir : attendez quelques secondes avant le suivant." });
            if (_transport.ConfigurationProblem is { } problem) return BadRequest(new { message = problem });

            var (email, attachments, error) = await ComposeForMeAsync(r, ct);
            if (error != null) return BadRequest(new { message = error });
            LastTest[key] = now;

            var mail = new OutgoingEmail(to, null, email! with { Subject = $"[TEST] {email!.Subject}" }) { Attachments = attachments! };
            var (outcome, sendError) = await _mailer.SendAsync(mail, new MailLog(EmailKinds.Test, null, UserEmail, r.TemplateId), ct);
            return outcome switch
            {
                MailOutcome.Sent => Ok(new { sentTo = _transport.DevRedirect ?? to, redirected = _transport.DevRedirect != null }),
                MailOutcome.Blocked => BadRequest(new { message = sendError }),
                _ => StatusCode(502, new { message = $"Le test n’est pas parti : {sendError}" }),
            };
        }

        /// <summary>Compose le message pour la personne connectée (aperçu, test) : ses variables, sa signature si demandée.</summary>
        private async Task<(ComposedEmail? Email, IReadOnlyList<MailAttachment>? Attachments, string? Error)> ComposeForMeAsync(ComposeRequest r, CancellationToken ct)
        {
            MessageDraft draft;
            if (r.TemplateId is int id)
            {
                var t = await _repo.GetTemplateAsync(id, ct);
                if (t == null) return (null, null, "Modèle introuvable.");
                draft = MessageDraft.Of(t, await _repo.GetPiecesAsync(id, ct));
            }
            else
                draft = new MessageDraft(r.Subject ?? string.Empty, r.Title, r.Body ?? string.Empty, Array.Empty<EmailPiece>(),
                    r.IsFullHtml ? r.FullHtml ?? string.Empty : null);

            if (ContentProblem(draft.Subject, draft.Title, draft.Body, draft.FullHtml, r.Promotion) is { } problem)
                return (null, null, problem);

            var me = UserId == null ? null : await _team.GetAsync(UserId, ct);
            var signature = NoReplySignature;
            // Un lien d'exemple : il mène à la vraie page, qui dira « lien invalide » (personne n'est désinscrit par un test).
            var sampleUnsubscribe = r.Promotion ? $"{HttpContext.RequestServices.GetRequiredService<Mimiarte.Api.Services.Orders.SiteUrls>().Site}/desinscription?jeton=exemple" : null;
            var (email, attachments) = _composer.ComposeDraft(draft, new MessageContext(r.Promotion, signature, me?.FirstName, me?.LastName, sampleUnsubscribe));
            return (email, attachments, null);
        }

        // ---------- Destinataires ----------

        /// <summary>À combien ça part : le même calcul que l'envoi. Et le décompte de chaque groupe.</summary>
        [HttpPost("audience")]
        public async Task<IActionResult> Audience([FromBody] AudienceRequest r, CancellationToken ct)
        {
            var segments = EmailSegments.Clean(r.Segments);
            var recipients = await _audience.RecipientsAsync(r.Promotion, segments, null, ct);
            return Ok(new { count = recipients.Count, groups = await _audience.GroupsAsync(r.Promotion, ct) });
        }

        /// <summary>
        /// « DÉJÀ REÇU » (School IA) : parmi les destinataires, ceux qui ont déjà reçu ce même objet, ou un e-mail écrit
        /// depuis l'admin dans les 24 h. L'admin peut les exclure en un clic ; rien n'est bloqué.
        /// </summary>
        [HttpPost("already-served")]
        public async Task<IActionResult> AlreadyServed([FromBody] AudienceRequest r, CancellationToken ct)
        {
            var recipients = await _audience.RecipientsAsync(r.Promotion, EmailSegments.Clean(r.Segments), null, ct);
            var served = await _repo.GetAlreadyServedAsync(recipients.Select(c => c.Email).ToList(), r.Subject ?? string.Empty, DateTime.UtcNow.AddHours(-24), ct);
            var byEmail = recipients.GroupBy(c => c.Email.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
            return Ok(served.Take(300).Select(s =>
            {
                byEmail.TryGetValue(s.Email.ToLowerInvariant(), out var c);
                return new
                {
                    email = c?.Email ?? s.Email,
                    name = c == null ? null : EmailAudienceRules.DisplayName(c.FirstName, c.LastName),
                    reason = s.Reason,
                    at = s.At,
                };
            }));
        }

        /// <summary>Chercher un client pour « Un client précis » (nom ou e-mail), avec son consentement aux offres.</summary>
        [HttpGet("recipients")]
        public async Task<IActionResult> SearchRecipients([FromQuery] string? q, [FromServices] ICustomerService customers)
        {
            if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Ok(Array.Empty<object>());
            var page = await customers.SearchAsync(new CustomerSearch(q, null, "name", 1, 10));
            return Ok(page.Items.Select(c => new
            {
                id = c.Id, email = c.Email, name = EmailAudienceRules.DisplayName(c.FirstName, c.LastName),
                firstName = c.FirstName, offersEmail = c.OffersEmail, emailConfirmed = c.EmailConfirmed,
            }));
        }

        // ---------- Envoi ----------

        /// <summary>Lance l'envoi groupé d'un modèle (arrière-plan). 409 si un envoi est déjà en cours.</summary>
        [HttpPost("send")]
        [SwaggerResponse(202, "Envoi lancé")]
        [SwaggerResponse(409, "Un envoi est déjà en cours")]
        public async Task<IActionResult> Send([FromBody] SendRequest r, CancellationToken ct)
        {
            var t = await _repo.GetTemplateAsync(r.TemplateId, ct);
            if (t == null) return NotFound(new { message = "Modèle introuvable." });
            if (t.Nature == EmailTemplateNatures.Automatic) return BadRequest(new { message = AutomaticNotSentHere });
            if (ContentProblem(t, r.Promotion) is { } contentProblem) return BadRequest(new { message = contentProblem });
            if (r.Promotion && !_links.Available) return BadRequest(new { message = "Clé de désinscription absente (Emails:UnsubscribeKey) : aucune offre ne peut partir." });
            if (_transport.ConfigurationProblem is { } problem) return BadRequest(new { message = problem });

            var excluded = new HashSet<string>((r.Excluded ?? new()).Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()), StringComparer.OrdinalIgnoreCase);
            var started = _runner.TryStart(new CampaignRequest(t.Id, r.Promotion, EmailSegments.Clean(r.Segments), excluded, UserId, r.Sign, UserEmail), t.Subject);
            return started ? StatusCode(202, _runner.State) : Conflict(new { message = "Un envoi est déjà en cours. Attendez qu’il se termine." });
        }

        [HttpGet("send/state")]
        public IActionResult State() => Ok(_runner.State);

        /// <summary>« Écrire à un client » : un modèle à UN client (ou une adresse), signé par la personne qui écrit.</summary>
        [HttpPost("send-one")]
        public async Task<IActionResult> SendOne([FromBody] SendOneRequest r, CancellationToken ct)
        {
            var t = await _repo.GetTemplateAsync(r.TemplateId, ct);
            if (t == null) return NotFound(new { message = "Modèle introuvable." });
            if (t.Nature == EmailTemplateNatures.Automatic) return BadRequest(new { message = AutomaticNotSentHere });
            if (ContentProblem(t, r.Promotion) is { } contentProblem) return BadRequest(new { message = contentProblem });
            if (_transport.ConfigurationProblem is { } problem) return BadRequest(new { message = problem });

            EmailCandidate? customer = null;
            string? to;
            if (r.CustomerId is int cid)
            {
                customer = await _repo.GetCustomerAsync(cid, ct);
                if (customer == null) return NotFound(new { message = "Client introuvable." });
                to = customer.Email;
            }
            else
            {
                to = r.Email?.Trim();
                if (!string.IsNullOrEmpty(to)) customer = (await _audienceRepo.FindByEmailsAsync(new[] { to }, ct)).FirstOrDefault();
            }
            if (EmailAudienceRules.CheckSingle(customer, to ?? string.Empty, r.Promotion) is { } refusal) return BadRequest(new { message = refusal });
            if (r.Promotion && !_links.Available) return BadRequest(new { message = "Clé de désinscription absente (Emails:UnsubscribeKey) : aucune offre ne peut partir." });

            var signature = NoReplySignature;
            var unsubscribe = r.Promotion && customer?.CustomerId is int id ? _links.PageUrl(id) : null;
            var (email, attachments) = _composer.ComposeDraft(
                MessageDraft.Of(t, await _repo.GetPiecesAsync(t.Id, ct)),
                new MessageContext(r.Promotion, signature, customer?.FirstName, customer?.LastName, unsubscribe));
            var mail = new OutgoingEmail(to!, EmailAudienceRules.DisplayName(customer?.FirstName, customer?.LastName), email)
            {
                // Une réponse du client arrive chez la personne qui a écrit.
                ReplyTo = r.Sign ? UserEmail : _options.ReplyTo,
                Attachments = attachments,
                Headers = r.Promotion && customer?.CustomerId is int hid ? _links.Headers(hid) : null,
            };
            var (outcome, error) = await _mailer.SendAsync(mail,
                new MailLog(r.Promotion ? EmailKinds.Promotion : EmailKinds.Client, customer?.CustomerId, UserEmail, t.Id), ct);

            if (outcome == MailOutcome.Blocked) return BadRequest(new { message = error });
            if (outcome == MailOutcome.Failed) return StatusCode(502, new { message = $"Le message n’est pas parti : {error}" });
            await _repo.MarkTemplateSentAsync(t.Id, DateTime.UtcNow, r.Promotion ? "Offre envoyée à un client" : "Envoyé à un client", ct);
            return Ok(new { sentTo = _transport.DevRedirect ?? to, redirected = _transport.DevRedirect != null });
        }

        // ---------- Règles du contenu ----------

        /// <summary>Pourquoi ce modèle ne peut pas partir (aperçu, test, envois), ou null.</summary>
        public static string? ContentProblem(EmailTemplate t, bool promotion) =>
            ContentProblem(t.Subject, t.Title, t.Body, t.IsFullHtml ? t.FullHtml ?? string.Empty : null, promotion);

        /// <summary>
        /// Les règles communes : objet et message présents ; une information sans {{lien_desinscription}} ; en HTML complet
        /// (<paramref name="fullHtml"/> non nul) : taille, et une OFFRE qui porte {{lien_desinscription}} dans sa maquette.
        /// </summary>
        public static string? ContentProblem(string? subject, string? title, string? body, string? fullHtml, bool promotion)
        {
            var isFullHtml = fullHtml != null;
            var content = isFullHtml ? fullHtml : body;
            if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(content))
                return isFullHtml ? EmailFullHtmlRules.Empty : "L’objet et le message sont nécessaires.";
            if (!promotion && EmailMarkup.ContainsUnsubscribeVariable(subject, isFullHtml ? null : title, content)) return InformationWithUnsubscribe;
            return EmailFullHtmlRules.SendProblem(isFullHtml, fullHtml, promotion);
        }
    }
}
