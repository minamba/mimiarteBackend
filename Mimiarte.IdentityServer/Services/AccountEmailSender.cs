using System.Net;
using System.Text;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using MimeKit;
using Mimiarte.IdentityServer.Data;

namespace Mimiarte.IdentityServer.Services
{
    /// <summary>
    /// E-mails du compte client : confirmation d'adresse, réinitialisation du mot de passe.
    /// Réglages : section EmailSettings (SmtpHost, SmtpPort, SenderEmail, SmtpUser, SenderPassword).
    /// Le mot de passe SMTP n'est jamais dans un fichier : user-secrets en dev, EmailSettings__SenderPassword en prod.
    /// En développement, EmailSettings:DevRedirectTo envoie TOUS les e-mails vers une seule boîte de test,
    /// et si l'envoi échoue, le lien est écrit dans la console pour pouvoir tester quand même.
    /// </summary>
    public class AccountEmailSender
    {
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<AccountEmailSender> _logger;
        private readonly AdminAccessService _access;

        public AccountEmailSender(IConfiguration config, IWebHostEnvironment env, UserManager<ApplicationUser> userManager,
            ILogger<AccountEmailSender> logger, AdminAccessService access)
        {
            _config = config;
            _env = env;
            _userManager = userManager;
            _logger = logger;
            _access = access;
        }

        /// <summary>Envoie le lien de confirmation d'adresse. <paramref name="baseUrl"/> : adresse publique du serveur d'identité.</summary>
        public async Task SendConfirmationLinkAsync(ApplicationUser user, string baseUrl)
        {
            var code = Encode(await _userManager.GenerateEmailConfirmationTokenAsync(user));
            var link = $"{baseUrl}/Account/ConfirmEmail?userId={Uri.EscapeDataString(user.Id)}&code={code}";
            await SendConfirmationAsync(user.Email!, user.FirstName, link, user.Language);
        }

        /// <summary>Envoie le lien de réinitialisation du mot de passe.</summary>
        public async Task SendPasswordResetLinkAsync(ApplicationUser user, string baseUrl)
        {
            var code = Encode(await _userManager.GeneratePasswordResetTokenAsync(user));
            var link = $"{baseUrl}/Account/ResetPassword?userId={Uri.EscapeDataString(user.Id)}&code={code}";
            await SendPasswordResetAsync(user.Email!, user.FirstName, link, user.Language);
        }

        /// <summary>
        /// Compte créé par l'équipe sans mot de passe : lien pour choisir son mot de passe
        /// (même page que la réinitialisation, l'adresse est déjà confirmée).
        /// </summary>
        public async Task SendSetPasswordLinkAsync(ApplicationUser user, string baseUrl)
        {
            var code = Encode(await _userManager.GeneratePasswordResetTokenAsync(user));
            var link = $"{baseUrl}/Account/ResetPassword?userId={Uri.EscapeDataString(user.Id)}&code={code}";
            var lang = user.Language;   // langue du compte (null → français)
            await SendAsync(
                user.Email!,
                lang,
                Mimiarte.I18n.Texts.T(lang, "Votre compte Mimiarte est prêt"),
                Hello(user.FirstName, lang),
                Mimiarte.I18n.Texts.T(lang, "L’équipe Mimiarte vient de créer votre compte. Choisissez votre mot de passe pour vous connecter et suivre vos commandes."),
                Mimiarte.I18n.Texts.T(lang, "Choisir mon mot de passe"),
                link,
                Mimiarte.I18n.Texts.T(lang, "Ce lien est valable 24 heures. Passé ce délai, utilisez « Mot de passe oublié » sur la page de connexion."));
        }

        /// <summary>Jeton d'Identity → texte sûr dans une URL (et l'inverse).</summary>
        public static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

        public static string? Decode(string? code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code)); }
            catch (FormatException) { return null; }
        }

        private Task SendConfirmationAsync(string to, string? firstName, string link, string? lang) => SendAsync(
            to,
            lang,
            Mimiarte.I18n.Texts.T(lang, "Confirmez votre adresse e-mail"),
            Hello(firstName, lang),
            Mimiarte.I18n.Texts.T(lang, "Bienvenue chez Mimiarte. Pour finaliser la création de votre compte, confirmez votre adresse e-mail."),
            Mimiarte.I18n.Texts.T(lang, "Confirmer mon adresse"),
            link,
            Mimiarte.I18n.Texts.T(lang, "Ce lien est valable 24 heures. Si vous n'avez pas créé de compte, ignorez simplement cet e-mail."));

        private Task SendPasswordResetAsync(string to, string? firstName, string link, string? lang) => SendAsync(
            to,
            lang,
            Mimiarte.I18n.Texts.T(lang, "Réinitialisation de votre mot de passe"),
            Hello(firstName, lang),
            Mimiarte.I18n.Texts.T(lang, "Vous avez demandé à réinitialiser le mot de passe de votre compte Mimiarte."),
            Mimiarte.I18n.Texts.T(lang, "Choisir un nouveau mot de passe"),
            link,
            Mimiarte.I18n.Texts.T(lang, "Ce lien est valable 24 heures. Si vous n'êtes pas à l'origine de cette demande, ignorez cet e-mail : votre mot de passe reste inchangé."));

        private static string Hello(string? firstName, string? lang)
            => string.IsNullOrWhiteSpace(firstName)
                ? Mimiarte.I18n.Texts.T(lang, "Bonjour,")
                : Mimiarte.I18n.Texts.T(lang, "Bonjour {name},", ("name", firstName.Trim()));

        private async Task SendAsync(string to, string? lang, string subject, string hello, string intro, string button, string link, string outro)
        {
            var settings = _config.GetSection("EmailSettings");
            var host = settings["SmtpHost"];
            var port = int.TryParse(settings["SmtpPort"], out var p) ? p : 465;
            var sender = settings["SenderEmail"];
            var user = string.IsNullOrWhiteSpace(settings["SmtpUser"]) ? sender! : settings["SmtpUser"]!;
            var password = settings["SenderPassword"];
            var redirect = _env.IsDevelopment() ? settings["DevRedirectTo"] : null;
            var recipient = string.IsNullOrWhiteSpace(redirect) ? to : redirect;

            // Aucun e-mail n'est envoyé à une adresse bannie (réponse identique pour ne rien révéler).
            if (await _access.IsBannedAsync(to))
            {
                _logger.LogInformation("E-mail « {Subject} » non envoyé : adresse bannie.", subject);
                return;
            }

            try
            {
                if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(sender))
                    throw new InvalidOperationException("EmailSettings incomplet (SmtpHost ou SenderEmail manquant).");

                var message = new MimeMessage();
                message.From.Add(new MailboxAddress("Mimiarte", sender));
                message.To.Add(MailboxAddress.Parse(recipient));
                message.Subject = recipient == to ? subject : $"[test → {to}] {subject}";
                // La mise en page commune à tous les e-mails Mimiarte (Shared/Emails/EmailLayout.cs). SANS SIGNATURE : il part de
                // no-reply@, comme les e-mails du compte de School IA (confirmation, mot de passe) qui ne sont pas signés.
                var layoutHtml = Mimiarte.Emails.EmailLayout.Render(new Mimiarte.Emails.EmailLayoutContent
                {
                    Subject = subject,
                    Heading = subject,
                    BodyHtml = Mimiarte.Emails.EmailLayout.Paragraph(hello) + Mimiarte.Emails.EmailLayout.Paragraph(intro)
                        + Mimiarte.Emails.EmailLayout.Button(button, link)
                        + $"<p style=\"margin:0 0 14px 0;font-family:Arial,Helvetica,sans-serif;font-size:13px;line-height:1.6;color:#7A776F;\">{Enc(outro)}</p>"
                        + $"<p style=\"margin:0;font-family:Arial,Helvetica,sans-serif;font-size:12px;line-height:1.6;color:#9A968C;word-break:break-all;\">{Enc(Mimiarte.I18n.Texts.T(lang, "Si le bouton ne fonctionne pas, copiez ce lien dans votre navigateur :"))}<br />{Enc(link)}</p>",
                    SignatureHtml = null,
                    FooterHtml = Mimiarte.Emails.EmailLayout.TransactionalFooter(Mimiarte.I18n.Texts.T(lang, "Cet e-mail concerne votre compte Mimiarte.")),
                    Preheader = intro,
                    SiteUrl = _config["Frontend:Url"] ?? "https://mimiarte.com",
                    Language = Mimiarte.I18n.Texts.Normalize(lang),
                });
                var builder = new BodyBuilder
                {
                    HtmlBody = layoutHtml,
                    TextBody = $"{hello}\n\n{intro}\n\n{button} : {link}\n\n{outro}\n\nMimiarte — mimiarte.com",
                };
                foreach (var img in Mimiarte.Emails.EmailLayout.UsedAssets(layoutHtml))
                    builder.LinkedResources.Add(img.FileName, img.Data, ContentType.Parse(img.ContentType)).ContentId = img.ContentId;
                message.Body = builder.ToMessageBody();

                using var client = new SmtpClient();
                client.Timeout = 15000;
                await client.ConnectAsync(host, port, SecureSocketOptions.Auto);
                if (!string.IsNullOrEmpty(password))
                    await client.AuthenticateAsync(user, password);
                await client.SendAsync(message);
                await client.DisconnectAsync(true);

                _logger.LogInformation("E-mail « {Subject} » envoyé.", subject);
                await AccountEmailJournal.TryLogAsync(_config, _logger, to, subject, null);   // Admin · Historique des e-mails
            }
            catch (Exception ex)
            {
                await AccountEmailJournal.TryLogAsync(_config, _logger, to, subject, ex.Message);
                if (_env.IsDevelopment())
                {
                    // Dev sans SMTP configuré : le lien reste utilisable depuis la console.
                    _logger.LogWarning("E-mail « {Subject} » non envoyé ({Message}). Lien pour tester : {Link}", subject, ex.Message, link);
                    return;
                }
                _logger.LogError(ex, "Envoi de l'e-mail « {Subject} » impossible.", subject);
                throw;
            }
        }

        private static string Enc(string value) => WebUtility.HtmlEncode(value);
    }
}
