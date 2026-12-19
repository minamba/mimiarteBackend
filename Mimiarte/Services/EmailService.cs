using System.Net;
using System.Text.RegularExpressions;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Mimiarte.Api.Services
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration _config;
        private readonly ILogger<EmailService> _logger;

        public EmailService(IConfiguration config, ILogger<EmailService> logger)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task SendEmailAsync(string subject, string htmlBody, string? to = null)
        {
            var settings = _config.GetSection("EmailSettings");
            var host = settings["SmtpHost"];
            var port = int.TryParse(settings["SmtpPort"], out var p) ? p : 465;
            var sender = settings["SenderEmail"];
            var password = settings["SenderPassword"];
            var recipient = to ?? settings["RecipientEmail"];

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(sender) || string.IsNullOrWhiteSpace(recipient))
                throw new InvalidOperationException("EmailSettings incomplet (SmtpHost, SenderEmail ou destinataire manquant).");

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Mimiarte", sender));
            message.To.Add(MailboxAddress.Parse(recipient));
            message.Subject = subject;
            // Toujours une version texte à côté du HTML : un e-mail « HTML seul » perd des points auprès des filtres anti-spam
            // (accusé de réception du formulaire de contact, e-mails de commande, avis…).
            message.Body = new BodyBuilder { HtmlBody = htmlBody, TextBody = HtmlToText(htmlBody) }.ToMessageBody();

            using var client = new SmtpClient();
            await client.ConnectAsync(host, port, SecureSocketOptions.Auto);
            if (!string.IsNullOrEmpty(password))
                await client.AuthenticateAsync(sender, password);
            await client.SendAsync(message);
            await client.DisconnectAsync(true);

            _logger.LogInformation("Email \"{Subject}\" envoyé.", subject);
        }

        // ---------- Gabarit HTML aux couleurs Mimiarte ----------

        /// <summary>
        /// Enveloppe un contenu (lignes générées par Row/RowLink) dans le gabarit Mimiarte. <paramref name="lang"/> (facultatif,
        /// français par défaut) : langue du destinataire (attribut lang ; en arabe, sens de lecture de droite à gauche).
        /// </summary>
        public static string BuildHtml(string title, string rows, string? lang = null)
        {
            var l = Mimiarte.I18n.Texts.Normalize(lang);
            var dir = Mimiarte.I18n.Texts.IsRtl(l) ? @" dir=""rtl""" : string.Empty;
            return $@"
<!doctype html>
<html lang=""{l}""{dir}>
<body{dir} style=""margin:0;padding:0;background:#F7F4ED;font-family:Arial,Helvetica,sans-serif;color:#202421;"">
  <table width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:#F7F4ED;padding:32px 0;"">
    <tr><td align=""center"">
      <table width=""600"" cellpadding=""0"" cellspacing=""0""{dir} style=""background:#ffffff;border:1px solid #e6e0d2;"">
        <tr><td style=""background:#151515;padding:28px 32px;"">
          <div style=""font-family:Georgia,serif;font-size:26px;letter-spacing:4px;color:#F7F4ED;"">MIMIARTE</div>
          <div style=""font-size:12px;letter-spacing:2px;color:#A58A58;margin-top:4px;"">THE ART OF LIVING</div>
        </td></tr>
        <tr><td style=""padding:32px;"">
          <h1 style=""font-family:Georgia,serif;font-weight:normal;font-size:22px;margin:0 0 24px;"">{Enc(title)}</h1>
          <table width=""100%"" cellpadding=""0"" cellspacing=""0"">{rows}</table>
        </td></tr>
        <tr><td style=""padding:20px 32px;border-top:1px solid #e6e0d2;font-size:12px;color:#7a776f;"">
          mimiarte.com
        </td></tr>
      </table>
    </td></tr>
  </table>
</body>
</html>";
        }

        public static string Row(string label, string? value) => $@"
<tr>
  <td style=""padding:8px 0;color:#7a776f;width:40%;vertical-align:top;"">{Enc(label)}</td>
  <td style=""padding:8px 0;"">{Enc(value ?? "-")}</td>
</tr>";

        public static string RowLink(string label, string url, string? text = null) => $@"
<tr>
  <td style=""padding:8px 0;color:#7a776f;width:40%;vertical-align:top;"">{Enc(label)}</td>
  <td style=""padding:8px 0;""><a href=""{Enc(url)}"" style=""color:#A58A58;"">{Enc(text ?? url)}</a></td>
</tr>";

        /// <summary>
        /// Ligne dont la valeur est un texte libre sur plusieurs lignes (message d'un client) : encodé UNE fois, retours à la
        /// ligne gardés. Ne jamais passer à <see cref="Row"/> un texte déjà encodé : il serait encodé deux fois (« &lt;br&gt; » visible).
        /// </summary>
        public static string RowMultiline(string label, string? value) => $@"
<tr>
  <td style=""padding:8px 0;color:#7a776f;width:40%;vertical-align:top;"">{Enc(label)}</td>
  <td style=""padding:8px 0;"">{Enc((value ?? "-").Replace("\r\n", "\n")).Replace("\n", "<br>")}</td>
</tr>";

        /// <summary>
        /// Version texte d'un e-mail HTML (gabarit Mimiarte) : ni balises, ni styles ; une ligne par rangée de tableau,
        /// « libellé : valeur », retours à la ligne gardés, entités décodées, lignes vides réduites.
        /// </summary>
        public static string HtmlToText(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return string.Empty;
            var s = Regex.Replace(html, @"<(style|script|head)[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<a\s[^>]*href\s*=\s*""([^""]+)""[^>]*>(.*?)</a>", m =>
            {
                var text = Regex.Replace(m.Groups[2].Value, "<[^>]+>", "").Trim();
                var url = WebUtility.HtmlDecode(m.Groups[1].Value);
                return text.Length == 0 || WebUtility.HtmlDecode(text) == url ? url : $"{text} ({url})";
            }, RegexOptions.Singleline | RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+", " ");                                                     // les sauts du code HTML ne comptent pas
            s = Regex.Replace(s, @"</td>\s*<td[^>]*>", " : ", RegexOptions.IgnoreCase);             // libellé : valeur
            s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"</(tr|p|div|h[1-6]|li|table)>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<[^>]+>", "");
            s = WebUtility.HtmlDecode(s);
            var lines = s.Split('\n').Select(l => l.Trim());
            return Regex.Replace(string.Join("\n", lines), @"\n{3,}", "\n\n").Trim();
        }

        private static string Enc(string value) => WebUtility.HtmlEncode(value);
    }
}
