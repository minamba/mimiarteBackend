using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Mail;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Api.Services.Mailboxes;
using Mimiarte.Api.Services.Notifications;
using Mimiarte.Emails;
using Mimiarte.Telegram;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Formulaire de contact public (choix de l'utilisateur, 2026-12-16) : le message part dans la BOÎTE SUPPORT
    /// (adresse du client en « Répondre à » : on répond depuis la Messagerie), une alerte détaillée part dans le groupe
    /// Telegram « Mail », et le client reçoit un accusé de réception. Anti-robots : champ piège + 5 messages par heure et par visiteur.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/contact")]
    public class ContactController : ControllerBase
    {
        public static readonly IReadOnlyDictionary<string, string> Subjects = new Dictionary<string, string>
        {
            ["commande"] = "Ma commande",
            ["livraison"] = "Livraison",
            ["oeuvre"] = "Une question sur une œuvre",
            ["retour"] = "Œuvre abîmée ou non conforme",
            ["compte"] = "Mon compte",
            ["partenariat"] = "Partenariat, presse",
            ["autre"] = "Autre demande",
        };

        public class ContactRequest
        {
            [Required(ErrorMessage = "Indiquez votre nom.")]
            [StringLength(100, MinimumLength = 2, ErrorMessage = "Indiquez votre nom.")]
            public string Name { get; set; } = string.Empty;

            [Required(ErrorMessage = "Indiquez votre adresse e-mail.")]
            [StringLength(256)]
            public string Email { get; set; } = string.Empty;

            [Required(ErrorMessage = "Choisissez le sujet de votre message.")]
            public string Subject { get; set; } = string.Empty;

            [StringLength(30)]
            public string? OrderNumber { get; set; }

            [Required(ErrorMessage = "Écrivez votre message.")]
            [StringLength(3000, MinimumLength = 10, ErrorMessage = "Votre message doit faire entre 10 et 3 000 caractères.")]
            public string Message { get; set; } = string.Empty;

            /// <summary>Champ piège invisible : rempli par un robot, jamais par un humain.</summary>
            public string? Website { get; set; }
        }

        private static readonly ConcurrentDictionary<string, List<DateTime>> RecentByIp = new();
        private const int MaxPerHour = 5;

        private readonly IMailTransport _transport;
        private readonly IEmailService _email;
        private readonly MailboxOptions _mailboxes;
        private readonly TeamNotifications _team;
        private readonly ILogger<ContactController> _logger;

        public ContactController(IMailTransport transport, IEmailService email, IOptions<MailboxOptions> mailboxes,
            TeamNotifications team, ILogger<ContactController> logger)
        {
            _transport = transport;
            _email = email;
            _mailboxes = mailboxes.Value;
            _team = team;
            _logger = logger;
        }

        [HttpPost]
        [SwaggerResponse(200, "Message envoyé au Support")]
        [SwaggerResponse(400, "Formulaire incomplet")]
        [SwaggerResponse(429, "Trop de messages")]
        public async Task<IActionResult> Send([FromBody] ContactRequest r, CancellationToken ct)
        {
            // Robot : on fait comme si tout allait bien, sans rien envoyer.
            if (!string.IsNullOrWhiteSpace(r.Website)) return Ok(new { sent = true });

            var email = r.Email.Trim();
            if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || !parsed.Host.Contains('.'))
                return BadRequest(new { message = "Cette adresse e-mail n’est pas valide." });
            if (!Subjects.TryGetValue(r.Subject, out var subjectLabel))
                return BadRequest(new { message = "Choisissez le sujet de votre message." });

            var ip = Mimiarte.Api.Services.Analytics.AnalyticsCollector.ClientIp(HttpContext)?.ToString() ?? "inconnu";   // vrai visiteur, même derrière le proxy
            if (!Allow(ip)) return StatusCode(429, new { message = "Vous avez envoyé plusieurs messages : réessayez dans une heure, ou écrivez-nous à " + _mailboxes.Support.Address + "." });

            var name = r.Name.Trim();
            var order = string.IsNullOrWhiteSpace(r.OrderNumber) ? null : r.OrderNumber.Trim().ToUpperInvariant();
            var message = r.Message.Trim();
            var now = DateTime.UtcNow;

            // 1. Vers la boîte Support (répondre = répondre au client)
            try
            {
                var subject = $"[Contact] {subjectLabel}{(order != null ? $" · {order}" : "")} — {name}";
                var html = EmailService.BuildHtml(subject,
                    EmailService.Row("Nom", name)
                    + EmailService.Row("E-mail", email)
                    + EmailService.Row("Sujet", subjectLabel)
                    + (order != null ? EmailService.Row("Commande", order) : "")
                    + EmailService.Row("Envoyé le", Tg.Date(now))
                    + EmailService.Row("Message", WebUtility.HtmlEncode(message).Replace("\n", "<br>")));
                var text = $"Nom : {name}\nE-mail : {email}\nSujet : {subjectLabel}\n{(order != null ? $"Commande : {order}\n" : "")}\n{message}";
                await using var session = _transport.Open();
                await session.SendAsync(new OutgoingEmail(_mailboxes.Support.Address, _mailboxes.Support.Name,
                    new ComposedEmail(subject, html, text, Array.Empty<EmailInlineImage>()))
                {
                    ReplyTo = email, ReplyToName = name, TeamInbox = true,
                }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Formulaire de contact : message non transmis à la boîte Support.");
                return StatusCode(500, new { message = $"Votre message n’a pas pu être envoyé. Écrivez-nous directement à {_mailboxes.Support.Address}." });
            }

            // 2. Groupe Telegram « Mail »
            _team.Send(TelegramChannels.Mail,
                Tg.Title("💬", "Nouveau message · formulaire de contact")
                + Tg.Line("Nom", name)
                + Tg.Line("E-mail", email)
                + Tg.Line("Sujet", subjectLabel)
                + Tg.Line("Commande", order)
                + Tg.Line("Date", Tg.Date(now))
                + Tg.Block(message, 1500)
                + Tg.Link("Répondre depuis la Messagerie (boîte Support)", _team.AdminUrl("/admin/emails/messagerie")));

            // 3. Accusé de réception au client, dans la langue du site qu'il visite (en-tête Accept-Language ; défaut français).
            //    Un échec n'empêche rien : le Support a bien le message.
            try
            {
                var lang = Mimiarte.I18n.Texts.FirstKnown(Request.Headers.AcceptLanguage.ToString()) ?? Mimiarte.I18n.Texts.Default;
                var title = Mimiarte.I18n.Texts.T(lang, "Nous avons bien reçu votre message");
                await _email.SendEmailAsync($"{title} — Mimiarte", EmailService.BuildHtml(title,
                    EmailService.Row(Mimiarte.I18n.Texts.T(lang, "Bonjour"), Mimiarte.I18n.Texts.T(lang, "{name}, merci pour votre message. Notre équipe vous répond au plus vite, en général sous 48 heures ouvrées.", ("name", name)))
                    + EmailService.Row(Mimiarte.I18n.Texts.T(lang, "Sujet"), ClientSubjectLabel(lang, r.Subject, subjectLabel))
                    + (order != null ? EmailService.Row(Mimiarte.I18n.Texts.T(lang, "Commande"), order) : "")
                    + EmailService.Row(Mimiarte.I18n.Texts.T(lang, "Votre message"), WebUtility.HtmlEncode(message.Length > 600 ? message[..600] + "…" : message).Replace("\n", "<br>")), lang), email);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Formulaire de contact : accusé de réception non envoyé.");
            }

            _logger.LogInformation("Formulaire de contact : message transmis au Support ({Subject}).", r.Subject);
            return Ok(new { sent = true });
        }

        /// <summary>Sujets proposés (liste du formulaire).</summary>
        [HttpGet("subjects")]
        public IActionResult GetSubjects() => Ok(Subjects.Select(s => new { value = s.Key, label = s.Value }));

        /// <summary>Libellé du sujet dans la langue du client (clés littérales : extraites par le script des traductions).</summary>
        private static string ClientSubjectLabel(string lang, string key, string french) => key switch
        {
            "commande" => Mimiarte.I18n.Texts.T(lang, "Ma commande"),
            "livraison" => Mimiarte.I18n.Texts.T(lang, "Livraison"),
            "oeuvre" => Mimiarte.I18n.Texts.T(lang, "Une question sur une œuvre"),
            "retour" => Mimiarte.I18n.Texts.T(lang, "Œuvre abîmée ou non conforme"),
            "compte" => Mimiarte.I18n.Texts.T(lang, "Mon compte"),
            "partenariat" => Mimiarte.I18n.Texts.T(lang, "Partenariat, presse"),
            "autre" => Mimiarte.I18n.Texts.T(lang, "Autre demande"),
            _ => french,
        };

        private static bool Allow(string ip)
        {
            var now = DateTime.UtcNow;
            var list = RecentByIp.GetOrAdd(ip, _ => new List<DateTime>());
            lock (list)
            {
                list.RemoveAll(t => t < now.AddHours(-1));
                if (list.Count >= MaxPerHour) return false;
                list.Add(now);
                return true;
            }
        }
    }
}
