using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Mimiarte.Emails;

namespace Mimiarte.Api.Services.Emails
{
    /// <summary>Réglages de l'admin · E-mails (section « Emails »). Aucun secret ici : la clé de désinscription vient des secrets.</summary>
    public class EmailOptions
    {
        public const string Section = "Emails";

        /// <summary>
        /// Clé de signature des liens de désinscription (32 caractères ou plus). NE DOIT JAMAIS CHANGER une fois des offres
        /// parties, sinon leurs liens cessent de fonctionner. user-secrets en dev, variable Emails__UnsubscribeKey en prod.
        /// Sans clé : jetable en développement, et en production AUCUNE OFFRE NE PART.
        /// </summary>
        public string? UnsubscribeKey { get; set; }
        /// <summary>Adresse de contact citée dans le pied des e-mails (ex. contact@mimiarte.com).</summary>
        public string? ContactEmail { get; set; }
        /// <summary>Identité de l'annonceur, au pied de chaque offre (raison sociale, forme, ville, SIRET).</summary>
        public string? LegalMention { get; set; }
        /// <summary>Adresse de réponse des diffusions (vide : l'adresse d'envoi).</summary>
        public string? ReplyTo { get; set; }
        /// <summary>Pause entre deux e-mails d'un envoi groupé (ms) : ménage le serveur d'envoi et la réputation du domaine.</summary>
        public int DelayBetweenMs { get; set; } = 300;
        /// <summary>Plafond d'un envoi groupé (garde-fou contre une erreur de ciblage).</summary>
        public int MaxRecipients { get; set; } = 5000;
        /// <summary>Poids total des images et documents d'un message (délivrabilité : au-delà, beaucoup de messageries refusent).</summary>
        public long MaxPiecesBytes { get; set; } = 5 * 1024 * 1024;
    }

    public sealed record MailAttachment(string FileName, string ContentType, byte[] Data);

    /// <summary>Un message prêt à confier au serveur d'envoi.</summary>
    public sealed record OutgoingEmail(string To, string? ToName, ComposedEmail Content)
    {
        public string? ReplyTo { get; init; }
        public string? ReplyToName { get; init; }
        public IReadOnlyList<MailAttachment> Attachments { get; init; } = Array.Empty<MailAttachment>();
        /// <summary>En-têtes ajoutés (List-Unsubscribe et List-Unsubscribe-Post pour les offres).</summary>
        public IReadOnlyDictionary<string, string>? Headers { get; init; }
        /// <summary>
        /// Destinataire = une boîte de l'équipe (ex. le Support) : jamais redirigé vers la boîte de test en développement
        /// (la redirection protège les vrais clients ; ici le destinataire est le nôtre).
        /// </summary>
        public bool TeamInbox { get; init; }
    }

    public interface IMailSession : IAsyncDisposable
    {
        Task SendAsync(OutgoingEmail mail, CancellationToken ct = default);
    }

    /// <summary>Le serveur d'envoi (SMTP, section EmailSettings — la même que les autres e-mails de l'Api).</summary>
    public interface IMailTransport
    {
        /// <summary>Pourquoi rien ne peut partir (réglage manquant), ou null.</summary>
        string? ConfigurationProblem { get; }
        /// <summary>L'adresse d'envoi et le nom affiché.</summary>
        (string? Address, string Name) Sender { get; }
        /// <summary>En développement : la boîte qui reçoit TOUS les e-mails à la place des vrais destinataires.</summary>
        string? DevRedirect { get; }
        /// <summary>Une connexion pour plusieurs messages (un envoi groupé n'ouvre pas une connexion par client).</summary>
        IMailSession Open();
    }

    /// <summary>
    /// Envoi SMTP par MailKit. EN DÉVELOPPEMENT, TOUT PART VERS LA BOÎTE DE TEST (EmailSettings:DevRedirectTo, sinon
    /// EmailSettings:RecipientEmail), objet préfixé « [test → adresse] » : aucun vrai client ne reçoit un e-mail d'essai.
    /// Sans boîte de test en développement, l'envoi est refusé. Le mot de passe SMTP n'est jamais dans un fichier versionné.
    /// </summary>
    public class MailTransport : IMailTransport
    {
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<MailTransport> _logger;

        public MailTransport(IConfiguration config, IWebHostEnvironment env, ILogger<MailTransport> logger)
        {
            _config = config;
            _env = env;
            _logger = logger;
        }

        private IConfigurationSection Settings => _config.GetSection("EmailSettings");

        public (string? Address, string Name) Sender =>
            (Settings["SenderEmail"], string.IsNullOrWhiteSpace(Settings["SenderName"]) ? "Mimiarte" : Settings["SenderName"]!);

        public string? DevRedirect
        {
            get
            {
                if (!_env.IsDevelopment()) return null;
                var r = Settings["DevRedirectTo"];
                return string.IsNullOrWhiteSpace(r) ? (string.IsNullOrWhiteSpace(Settings["RecipientEmail"]) ? null : Settings["RecipientEmail"]) : r;
            }
        }

        public string? ConfigurationProblem
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Settings["SmtpHost"]) || string.IsNullOrWhiteSpace(Settings["SenderEmail"]))
                    return "Envoi non configuré : EmailSettings:SmtpHost et EmailSettings:SenderEmail sont nécessaires.";
                if (_env.IsDevelopment() && DevRedirect == null)
                    return "Développement : aucune boîte de test (EmailSettings:DevRedirectTo ou RecipientEmail). Rien ne part vers de vrais clients.";
                return null;
            }
        }

        public IMailSession Open() => new Session(this);

        private sealed class Session : IMailSession
        {
            private readonly MailTransport _t;
            private SmtpClient? _client;

            public Session(MailTransport t) => _t = t;

            public async Task SendAsync(OutgoingEmail mail, CancellationToken ct = default)
            {
                var problem = _t.ConfigurationProblem;
                if (problem != null) throw new InvalidOperationException(problem);

                var redirect = mail.TeamInbox ? null : _t.DevRedirect;
                var to = redirect ?? mail.To;
                var (senderAddress, senderName) = _t.Sender;

                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(senderName, senderAddress));
                message.To.Add(new MailboxAddress(redirect == null ? mail.ToName ?? string.Empty : string.Empty, to));
                if (!string.IsNullOrWhiteSpace(mail.ReplyTo))
                    message.ReplyTo.Add(new MailboxAddress(mail.ReplyToName ?? string.Empty, mail.ReplyTo));
                message.Subject = redirect == null ? mail.Content.Subject : $"[test → {mail.To}] {mail.Content.Subject}";
                if (mail.Headers != null && redirect == null)
                    foreach (var (k, v) in mail.Headers) message.Headers.Add(k, v);

                var body = new BodyBuilder { HtmlBody = mail.Content.Html, TextBody = mail.Content.Text };
                foreach (var img in mail.Content.InlineImages)
                {
                    var res = body.LinkedResources.Add(img.FileName, img.Data, ContentType.Parse(img.ContentType));
                    res.ContentId = img.ContentId;
                }
                foreach (var a in mail.Attachments)
                    body.Attachments.Add(a.FileName, a.Data, ContentType.Parse(a.ContentType));
                message.Body = body.ToMessageBody();

                try
                {
                    var client = await ConnectAsync(ct);
                    await client.SendAsync(message, ct);
                }
                catch
                {
                    // Connexion abîmée : la suivante repart d'une connexion propre.
                    await CloseAsync();
                    throw;
                }
            }

            private async Task<SmtpClient> ConnectAsync(CancellationToken ct)
            {
                if (_client is { IsConnected: true }) return _client;
                await CloseAsync();
                var s = _t.Settings;
                var port = int.TryParse(s["SmtpPort"], out var p) ? p : 465;
                var user = string.IsNullOrWhiteSpace(s["SmtpUser"]) ? s["SenderEmail"]! : s["SmtpUser"]!;
                var password = s["SenderPassword"];
                var client = new SmtpClient { Timeout = 20000 };
                await client.ConnectAsync(s["SmtpHost"], port, SecureSocketOptions.Auto, ct);
                if (!string.IsNullOrEmpty(password)) await client.AuthenticateAsync(user, password, ct);
                _client = client;
                return client;
            }

            private async Task CloseAsync()
            {
                if (_client == null) return;
                try { if (_client.IsConnected) await _client.DisconnectAsync(true); }
                catch (Exception ex) { _t._logger.LogDebug(ex, "Fermeture SMTP."); }
                _client.Dispose();
                _client = null;
            }

            public async ValueTask DisposeAsync() => await CloseAsync();
        }
    }
}
