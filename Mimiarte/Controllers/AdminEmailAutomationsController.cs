using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Mimiarte.Emails;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>Ce que l'écran reçoit d'un modèle (liste et détail), programmation comprise.</summary>
    public static class EmailTemplateView
    {
        public static object Summary(EmailTemplate t, DateTime nowUtc)
        {
            var s = t.Automation;
            return new
            {
                t.Id, t.Name, t.Description, t.Subject, t.UpdatedAt, t.CreatedAt, t.LastSentAt, t.LastSentSummary,
                t.Nature, t.Code, t.Theme, t.IsFullHtml,
                system = OrderEmailCodes.IsOrderEmail(t.Code),
                deletable = t.Code == null,
                active = s?.Active ?? false,
                purpose = s?.Purpose,
                trigger = s?.Trigger,
                summary = s == null ? null : EmailAutomationRules.Summary(s, t.Code),
                nextRun = s?.Trigger == EmailTriggers.Scheduled ? EmailAutomationSchedule.NextRun(s, nowUtc) : null,
                lastResult = s?.LastResult,
            };
        }

        public static object Detail(EmailTemplate t, DateTime nowUtc, EmailAutomationStats? stats)
        {
            var s = t.Automation;
            var system = OrderEmailCodes.IsOrderEmail(t.Code);
            var trigger = EmailTriggers.Find(s?.Trigger);
            return new
            {
                t.Id, t.Name, t.Description, t.Subject, t.Title, t.Body, t.CreatedAt, t.UpdatedAt, t.LastSentAt, t.LastSentSummary, t.Pieces,
                t.Nature, t.Code, t.Theme,
                // Mode « HTML complet » (School IA) : le HTML gardé à côté du texte, et la case.
                t.FullHtml, t.IsFullHtml,
                system,
                deletable = t.Code == null,
                recap = system ? OrderEmailCodes.RecapDescription(t.Code!) : null,
                automation = s == null ? null : new
                {
                    s.Active, s.Purpose, s.Trigger, s.DelayValue, s.DelayUnit,
                    sendHour = s.SendHour?.ToString("HH:mm", CultureInfo.InvariantCulture),
                    s.Frequency, s.WeekDay, s.MonthDay,
                    segments = (s.Segments ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries),
                    s.ActivatedAt, s.LastRunAt, s.LastResult,
                    forcedPurpose = system ? EmailPurposes.Service : trigger?.ForcedPurpose,
                    summary = EmailAutomationRules.Summary(s, t.Code),
                    nextRun = s.Trigger == EmailTriggers.Scheduled ? EmailAutomationSchedule.NextRun(s, nowUtc) : null,
                    stats,
                },
                variables = (t.Nature == EmailTemplateNatures.Automatic
                        ? EmailTriggers.VariablesFor(s?.Trigger, s?.Purpose, system ? OrderEmailCodes.Variables(t.Code!) : null)
                        : EmailMarkup.KnownVariables.Select(v => new EmailVariableInfo(v.Key, v.Label)).ToList())
                    .Select(v => new { key = v.Key, label = v.Label }),
            };
        }
    }

    /// <summary>
    /// LA PROGRAMMATION D'UN COURRIEL AUTOMATIQUE (School IA, ModelesMailController.Planifier + aperçu) : quand il part,
    /// à qui, actif ou non ; aperçu et envoi de test à soi-même, avec des valeurs d'exemple pour les variables.
    /// Le contenu (objet, message, pièces) s'enregistre par les routes des modèles (AdminEmailsController).
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Emails)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Droit « emails » requis")]
    [Route("api/admin/emails/templates/{id:int}/automation")]
    public class AdminEmailAutomationsController : Controller
    {
        public record AutomationRequest(bool Active, string? Purpose, string? Trigger, int DelayValue, string? DelayUnit, string? SendHour,
            string? Frequency, int? WeekDay, int? MonthDay, List<string>? Segments);

        private static readonly ConcurrentDictionary<string, DateTime> LastTest = new();
        private static readonly TimeSpan TestInterval = TimeSpan.FromSeconds(15);

        private readonly IEmailRepository _emails;
        private readonly IEmailAutomationRepository _repo;
        private readonly EmailAutomationEngine _engine;
        private readonly IEmailComposer _composer;
        private readonly IMailer _mailer;
        private readonly IMailTransport _transport;
        private readonly UnsubscribeLinks _links;
        private readonly EmailTeamReader _team;
        private readonly SiteUrls _urls;
        private readonly ILogger<AdminEmailAutomationsController> _logger;

        public AdminEmailAutomationsController(IEmailRepository emails, IEmailAutomationRepository repo, EmailAutomationEngine engine,
            IEmailComposer composer, IMailer mailer, IMailTransport transport, UnsubscribeLinks links, EmailTeamReader team, SiteUrls urls,
            ILogger<AdminEmailAutomationsController> logger)
        {
            _emails = emails;
            _repo = repo;
            _engine = engine;
            _composer = composer;
            _mailer = mailer;
            _transport = transport;
            _links = links;
            _team = team;
            _urls = urls;
            _logger = logger;
        }

        private string? UserId => User.FindFirst("sub")?.Value;
        private string? UserEmail => User.FindFirst("email")?.Value;

        /// <summary>
        /// Enregistre la programmation. L'interrupteur et les champs partent ensemble ; un courriel commercial ne s'allume
        /// pas sans clé de désinscription, un courriel de service jamais avec {{lien_desinscription}}.
        /// </summary>
        [HttpPut]
        [SwaggerResponse(200, "Le modèle, programmation à jour")]
        [SwaggerResponse(400, "Programmation incomplète ou refusée")]
        public async Task<IActionResult> Save(int id, [FromBody] AutomationRequest r, CancellationToken ct)
        {
            var t = await _emails.GetTemplateAsync(id, ct);
            if (t == null) return NotFound(new { message = "Modèle introuvable." });
            if (t.Nature != EmailTemplateNatures.Automatic || t.Automation == null) return BadRequest(new { message = "Seul un courriel automatique se programme." });

            var system = OrderEmailCodes.IsOrderEmail(t.Code);
            var input = new EmailAutomationInput(r.Active, r.Purpose, r.Trigger, r.DelayValue, r.DelayUnit, r.SendHour, r.Frequency, r.WeekDay, r.MonthDay, r.Segments);
            // Le contenu qui part (HTML complet ou texte) : un commercial en HTML complet doit y porter {{lien_desinscription}}.
            var (settings, error) = EmailAutomationRules.Validate(input, system, t.Subject, t.EffectiveTitle, t.EffectiveBody, t.Automation, t.IsFullHtml);
            if (error != null) return BadRequest(new { message = error });
            if (settings!.Active && settings.Purpose == EmailPurposes.Commercial && !_links.Available)
                return BadRequest(new { message = "Clé de désinscription absente sur le serveur (Emails:UnsubscribeKey) : un courriel commercial ne peut pas être allumé." });

            var now = DateTime.UtcNow;
            var previous = settings.Trigger == EmailTriggers.Scheduled ? EmailAutomationSchedule.PreviousOccurrence(now, settings) : null;
            var saved = await _repo.SaveAutomationAsync(id, settings, now, previous, ct);
            if (saved == null) return NotFound(new { message = "Modèle introuvable." });

            _logger.LogWarning("Courriel automatique {Id} « {Name} » {State} par {Admin} : {Summary} ({Purpose}).",
                id, t.Name, settings.Active ? "ALLUMÉ" : "éteint", UserEmail, EmailAutomationRules.Summary(settings, t.Code), settings.Purpose);
            var full = await _emails.GetTemplateAsync(id, ct);
            return Ok(EmailTemplateView.Detail(full!, now, await _repo.GetStatsAsync(id, now, ct)));
        }

        /// <summary>Le courriel tel qu'un client le recevra, avec vos prénom et nom et une commande d'exemple.</summary>
        [HttpPost("preview")]
        [Produces("text/html")]
        public async Task<IActionResult> Preview(int id, CancellationToken ct)
        {
            var (email, _, error) = await ComposeForMeAsync(id, ct);
            if (error != null) return BadRequest(new { message = error });
            return Content(_composer.PreviewHtml(email!), "text/html; charset=utf-8");
        }

        /// <summary>ENVOI DE TEST À SOI-MÊME (objet préfixé « [TEST] ») ; en développement, vers la boîte de test.</summary>
        [HttpPost("test")]
        public async Task<IActionResult> Test(int id, CancellationToken ct)
        {
            var to = UserEmail;
            if (string.IsNullOrWhiteSpace(to)) return BadRequest(new { message = "Votre compte n’a pas d’adresse e-mail." });
            var key = UserId ?? to;
            var now = DateTime.UtcNow;
            if (LastTest.TryGetValue(key, out var last) && now - last < TestInterval)
                return StatusCode(429, new { message = "Un test vient de partir : attendez quelques secondes avant le suivant." });
            if (_transport.ConfigurationProblem is { } problem) return BadRequest(new { message = problem });

            var (email, attachments, error) = await ComposeForMeAsync(id, ct);
            if (error != null) return BadRequest(new { message = error });
            LastTest[key] = now;

            var mail = new OutgoingEmail(to, null, email! with { Subject = $"[TEST] {email!.Subject}" }) { Attachments = attachments! };
            var (outcome, sendError) = await _mailer.SendAsync(mail, new MailLog(EmailKinds.Test, null, UserEmail, id), ct);
            return outcome switch
            {
                MailOutcome.Sent => Ok(new { sentTo = _transport.DevRedirect ?? to, redirected = _transport.DevRedirect != null }),
                MailOutcome.Blocked => BadRequest(new { message = sendError }),
                _ => StatusCode(502, new { message = $"Le test n’est pas parti : {sendError}" }),
            };
        }

        private async Task<(ComposedEmail? Email, IReadOnlyList<MailAttachment>? Attachments, string? Error)> ComposeForMeAsync(int id, CancellationToken ct)
        {
            var t = await _emails.GetTemplateAsync(id, ct);
            if (t == null) return (null, null, "Modèle introuvable.");
            if (t.Automation is not { } s) return (null, null, "Ce modèle n’est pas un courriel automatique.");
            if (string.IsNullOrWhiteSpace(t.Subject) || string.IsNullOrWhiteSpace(t.EffectiveBody))
                return (null, null, t.IsFullHtml ? EmailFullHtmlRules.Empty : "L’objet et le message sont nécessaires.");

            var me = UserId == null ? null : await _team.GetAsync(UserId, ct);
            var pieces = await _emails.GetPiecesAsync(id, ct);
            if (OrderEmailCodes.IsOrderEmail(t.Code))
            {
                var order = OrderEmailTemplates.SampleOrder(me?.FirstName, me?.LastName, UserEmail ?? "client@exemple.fr");
                var (oe, oa) = OrderEmailTemplates.Compose(t, pieces, order, t.Code!, _composer, _urls.Site);
                return (oe, oa, null);
            }
            if (s.Purpose != EmailPurposes.Commercial && EmailMarkupRules.ContainsUnsubscribe(t.Subject, t.EffectiveTitle, t.EffectiveBody))
                return (null, null, EmailAutomationRules.ServiceWithUnsubscribe);
            if (EmailFullHtmlRules.SendProblem(t.IsFullHtml, t.FullHtml, s.Purpose == EmailPurposes.Commercial) is { } htmlProblem)
                return (null, null, htmlProblem);

            var commercial = s.Purpose == EmailPurposes.Commercial;
            var sample = EmailAutomationVariables.Sample(me?.FirstName, me?.LastName, UserEmail ?? "client@exemple.fr");
            // Un lien d'exemple : il mène à la vraie page, qui dira « lien invalide » (personne n'est désinscrit par un test).
            var unsubscribe = commercial ? $"{_urls.Site}/desinscription?jeton=exemple" : null;
            var orderBased = EmailTriggers.Find(s.Trigger)?.OrderBased ?? false;
            var (email, attachments) = _engine.Compose(t, pieces, sample, commercial, orderBased, unsubscribe);
            return (email, attachments, null);
        }
    }
}
