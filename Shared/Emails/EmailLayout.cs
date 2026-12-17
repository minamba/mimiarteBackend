// Mise en page commune des e-mails Mimiarte, PARTAGÉE par l'Api et le serveur d'identité
// (lien <Compile Include> dans chaque .csproj, comme Shared/AdminAccess.cs).
// Repris de School IA (gabarit « enveloppe ») : un seul gabarit pour TOUS les e-mails — diffusions, offres,
// messages écrits à un client, e-mails du compte, et ceux des commandes s'ils l'utilisent — pour que chaque
// message ressemble aux autres et non à un envoi de masse anonyme.
// Aucune dépendance : uniquement du texte, testable sans serveur.

using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimiarte.Emails
{
    /// <summary>Une image jointe au message et citée dans le HTML par <c>cid:</c>.</summary>
    public sealed record EmailInlineImage(string ContentId, string FileName, string ContentType, byte[] Data);

    /// <summary>Un e-mail prêt à partir : objet, HTML, version texte et images liées.</summary>
    public sealed record ComposedEmail(string Subject, string Html, string Text, IReadOnlyList<EmailInlineImage> InlineImages);

    /// <summary>Ce que le gabarit reçoit.</summary>
    public sealed record EmailLayoutContent
    {
        /// <summary>Objet (balise &lt;title&gt;).</summary>
        public string Subject { get; init; } = string.Empty;
        /// <summary>Titre affiché en haut de la carte (texte brut, échappé ici). Vide : pas de titre.</summary>
        public string? Heading { get; init; }
        /// <summary>Corps déjà mis en forme (HTML sûr : voir <see cref="EmailMarkup"/>).</summary>
        public string BodyHtml { get; init; } = string.Empty;
        /// <summary>Signature (HTML) : celle de la personne qui écrit, ou <see cref="EmailLayout.TeamSignOff"/>.</summary>
        public string? SignatureHtml { get; init; }
        /// <summary>Encart des documents joints (vide s'il n'y en a pas).</summary>
        public string? AttachmentsHtml { get; init; }
        /// <summary>Texte d'aperçu affiché par la boîte de réception à côté de l'objet.</summary>
        public string? Preheader { get; init; }
        /// <summary>Mention de bas de page (HTML) : <see cref="EmailLayout.InformationFooter"/>, <see cref="EmailLayout.CommercialFooter"/>…</summary>
        public string? FooterHtml { get; init; }
        /// <summary>Adresse du site (liens du logo et du pied).</summary>
        public string SiteUrl { get; init; } = "https://mimiarte.com";
        /// <summary>Langue du message (fr, en, de, es, it, ar, zh) : attribut lang/dir et textes fixes du gabarit. FACULTATIF : français par défaut.</summary>
        public string Language { get; init; } = Mimiarte.I18n.Texts.Default;
    }

    /// <summary>
    /// LE GABARIT MIMIARTE : ivoire, noir et or, titre en Playfair Display italique (Georgia italique à défaut),
    /// largeur 600 px, tableaux et styles en ligne — Outlook rend le HTML avec le moteur de Word, qui ignore flexbox,
    /// grid et la plupart des feuilles de style. Le logo est JOINT au message (<c>cid:</c>) : les images distantes
    /// sont bloquées par défaut dans beaucoup de messageries.
    /// </summary>
    public static class EmailLayout
    {
        public const string Ivory = "#F7F4ED";
        public const string Ink = "#202421";
        public const string Black = "#151515";
        public const string Gold = "#A58A58";
        public const string Muted = "#7A776F";
        public const string Line = "#E6E0D2";

        public const string BodyFont = "Arial,Helvetica,sans-serif";
        public const string TitleFont = "'Playfair Display',Georgia,'Times New Roman',serif";

        /// <summary>Le logo clair (lettres ivoire) sur le bandeau noir de l'en-tête.</summary>
        public const string HeaderLogoId = "mimiarte-logo";
        /// <summary>Le logo sombre de la signature (sur fond blanc).</summary>
        public const string SignatureLogoId = "mimiarte-logo-sombre";

        public static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

        /// <summary>Le message complet, dans le gabarit.</summary>
        public static string Render(EmailLayoutContent c)
        {
            var site = Enc(c.SiteUrl.TrimEnd('/'));
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.0 Transitional//EN\" \"http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd\">\n");
            var lang = Mimiarte.I18n.Texts.Normalize(c.Language);
            sb.Append($"<html xmlns=\"http://www.w3.org/1999/xhtml\" lang=\"{(lang == "zh" ? "zh-Hans" : lang)}\" dir=\"{(Mimiarte.I18n.Texts.IsRtl(lang) ? "rtl" : "ltr")}\"><head>");
            sb.Append("<meta http-equiv=\"Content-Type\" content=\"text/html; charset=UTF-8\" />");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />");
            // Toujours en clair, même en thème sombre (Apple Mail, Outlook) : l'ivoire et l'or ne s'inversent pas bien.
            sb.Append("<meta name=\"color-scheme\" content=\"light only\" /><meta name=\"supported-color-schemes\" content=\"light only\" />");
            sb.Append($"<title>{Enc(c.Subject)}</title>");
            // Playfair Display : lue par Apple Mail et iOS ; les autres retombent sur Georgia italique.
            sb.Append("<link href=\"https://fonts.googleapis.com/css2?family=Playfair+Display:ital,wght@1,400;1,500&amp;display=swap\" rel=\"stylesheet\" type=\"text/css\" />");
            sb.Append("<style type=\"text/css\">:root{color-scheme:light only;supported-color-schemes:light only;}");
            // Sur téléphone : la carte prend la largeur de l'écran SANS jamais la dépasser (table-layout:fixed), et un mot très long
            // (une adresse e-mail dans le titre) passe à la ligne au lieu d'élargir la carte.
            sb.Append("@media only screen and (max-width:620px){table.m-card{width:100%!important;table-layout:fixed!important}td.m-pad,td.m-pad h1,td.m-pad p,td.m-pad a,td.m-pad td{word-break:break-word!important;overflow-wrap:anywhere!important}td.m-pad{padding-left:22px!important;padding-right:22px!important}");
            sb.Append("img{max-width:100%!important;height:auto!important}.sig-logo{padding-right:12px!important}.sig-logo img{width:84px!important}.sig-texte{padding-left:12px!important}}</style>");
            sb.Append("</head>");
            sb.Append($"<body style=\"margin:0;padding:0;background-color:{Ivory};-webkit-font-smoothing:antialiased;\">");

            if (!string.IsNullOrWhiteSpace(c.Preheader))
                sb.Append($"<div style=\"display:none;max-height:0;overflow:hidden;opacity:0;color:transparent;height:0;width:0;\">{Enc(c.Preheader)}</div>");

            sb.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"{Ivory}\" style=\"background-color:{Ivory};\"><tr><td align=\"center\" style=\"padding:32px 12px;\">");

            // La carte.
            sb.Append($"<table role=\"presentation\" class=\"m-card\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:600px;max-width:600px;background-color:#ffffff;border:1px solid {Line};\">");

            // En-tête : bandeau noir, logo clair, devise en or.
            sb.Append($"<tr><td align=\"center\" bgcolor=\"{Black}\" style=\"background-color:{Black};padding:30px 32px 24px 32px;\">");
            sb.Append($"<a href=\"{site}\" style=\"text-decoration:none;\"><img src=\"cid:{HeaderLogoId}\" width=\"230\" alt=\"MIMIARTE\" style=\"display:block;width:230px;max-width:100%;height:auto;border:0;color:{Ivory};font-family:Georgia,serif;font-size:24px;letter-spacing:4px;\" /></a>");
            sb.Append($"<div style=\"margin-top:12px;font-family:{BodyFont};font-size:10px;letter-spacing:4px;color:{Gold};text-transform:uppercase;\">The art of living</div>");
            sb.Append("</td></tr>");
            // Filet d'or.
            sb.Append($"<tr><td height=\"2\" bgcolor=\"{Gold}\" style=\"height:2px;line-height:2px;font-size:0;background-color:{Gold};\">&nbsp;</td></tr>");

            // Contenu.
            sb.Append($"<tr><td class=\"m-pad\" style=\"padding:40px 44px 38px 44px;font-family:{BodyFont};font-size:15px;line-height:1.7;color:{Ink};word-break:break-word;overflow-wrap:break-word;\">");
            if (!string.IsNullOrWhiteSpace(c.Heading))
                sb.Append($"<h1 style=\"margin:0 0 24px 0;font-family:{TitleFont};font-style:italic;font-weight:400;font-size:28px;line-height:1.25;color:{Black};word-break:break-word;overflow-wrap:anywhere;\">{Enc(c.Heading!.Trim())}</h1>");
            sb.Append(c.BodyHtml);
            if (!string.IsNullOrEmpty(c.SignatureHtml)) sb.Append(c.SignatureHtml);
            if (!string.IsNullOrEmpty(c.AttachmentsHtml)) sb.Append(c.AttachmentsHtml);
            sb.Append("</td></tr></table>");

            // Pied.
            sb.Append("<table role=\"presentation\" class=\"m-card\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:600px;max-width:600px;\">");
            sb.Append($"<tr><td align=\"center\" style=\"padding:24px 24px 6px 24px;font-family:{BodyFont};font-size:12px;line-height:1.6;color:{Muted};\">");
            sb.Append($"<span style=\"font-family:{TitleFont};font-style:italic;font-size:14px;color:{Ink};\">Mimiarte</span> — {Enc(Mimiarte.I18n.Texts.T(lang, "œuvres d’art imprimées et encadrées à la commande"))}<br />");
            sb.Append($"<a href=\"{site}\" style=\"color:{Muted};text-decoration:underline;\">mimiarte.com</a> &nbsp;·&nbsp; © {DateTime.UtcNow.Year}");
            sb.Append("</td></tr>");
            if (!string.IsNullOrWhiteSpace(c.FooterHtml))
                sb.Append($"<tr><td align=\"center\" style=\"padding:4px 24px 28px 24px;font-family:{BodyFont};font-size:11px;line-height:1.6;color:#9A968C;\">{c.FooterHtml}</td></tr>");
            sb.Append("</table>");

            sb.Append("</td></tr></table></body></html>");
            return sb.ToString();
        }

        /// <summary>Un paragraphe de texte (échappé).</summary>
        public static string Paragraph(string text) =>
            $"<p style=\"margin:0 0 18px 0;font-family:{BodyFont};font-size:15px;line-height:1.7;color:{Ink};\">{Enc(text)}</p>";

        /// <summary>Un bouton noir arrondi (lien sûr : https, http ou mailto ; sinon rien).</summary>
        public static string Button(string text, string url)
        {
            if (!IsSafeUrl(url)) return Paragraph(text);
            return $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:6px 0 26px 0;\"><tr>"
                + $"<td align=\"center\" bgcolor=\"{Black}\" style=\"background-color:{Black};border-radius:999px;\">"
                + $"<a href=\"{Enc(url)}\" style=\"display:inline-block;padding:14px 30px;font-family:{BodyFont};font-size:13px;letter-spacing:1.5px;text-transform:uppercase;color:{Ivory};text-decoration:none;border-radius:999px;\">{Enc(text)}</a>"
                + "</td></tr></table>";
        }

        /// <summary>La formule de fin des e-mails sans signature personnelle (diffusions, e-mails du compte, commandes).</summary>
        public static string TeamSignOff(string closing = "Belle journée,") =>
            $"<p style=\"margin:26px 0 0 0;font-family:{BodyFont};font-size:15px;line-height:1.7;color:{Ink};\">{Enc(closing)}<br />"
            + $"<span style=\"font-family:{TitleFont};font-style:italic;font-size:17px;color:{Black};\">L’équipe Mimiarte</span></p>";

        /// <summary>L'encart « Documents joints » (seulement s'il y en a : un encart vide ferait croire à un fichier manquant).</summary>
        public static string AttachmentsBlock(IReadOnlyList<string> fileNames)
        {
            if (fileNames.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            sb.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:28px 0 0 0;background-color:{Ivory};border-left:2px solid {Gold};\"><tr><td style=\"padding:18px 22px;\">");
            sb.Append($"<div style=\"font-family:{BodyFont};font-size:11px;letter-spacing:2px;text-transform:uppercase;color:{Muted};\">{(fileNames.Count == 1 ? "Document joint" : "Documents joints")}</div>");
            sb.Append($"<div style=\"margin-top:8px;font-family:{BodyFont};font-size:14px;line-height:1.8;color:{Ink};\">");
            foreach (var n in fileNames) sb.Append($"{Enc(n)}<br />");
            sb.Append("</div></td></tr></table>");
            return sb.ToString();
        }

        /// <summary>Pied d'une information de service (pas de lien de désinscription : ce n'est pas une offre).</summary>
        public static string InformationFooter(string? contactEmail) =>
            "Vous recevez ce message parce que vous avez un compte Mimiarte."
            + (string.IsNullOrWhiteSpace(contactEmail) ? string.Empty
                : $" Une question ? Écrivez-nous à <a href=\"mailto:{Enc(contactEmail)}\" style=\"color:#9A968C;text-decoration:underline;\">{Enc(contactEmail)}</a>.");

        /// <summary>
        /// Pied d'une OFFRE : la raison de l'envoi, l'identité de l'annonceur (configurable) et le lien de désinscription
        /// en un clic, propre au destinataire. Sans lien, une offre ne part pas (vérifié avant l'envoi).
        /// </summary>
        public static string CommercialFooter(string? unsubscribeUrl, string? legalMention, string? contactEmail)
        {
            var sb = new StringBuilder("Vous recevez ce message parce que vous avez accepté de recevoir les offres et nouveautés de Mimiarte par e-mail.");
            if (!string.IsNullOrWhiteSpace(contactEmail))
                sb.Append($" Une question ? <a href=\"mailto:{Enc(contactEmail)}\" style=\"color:#9A968C;text-decoration:underline;\">{Enc(contactEmail)}</a>.");
            if (!string.IsNullOrWhiteSpace(legalMention)) sb.Append("<br />").Append(Enc(legalMention));
            if (!string.IsNullOrWhiteSpace(unsubscribeUrl) && IsSafeUrl(unsubscribeUrl!))
                sb.Append($"<br /><a href=\"{Enc(unsubscribeUrl)}\" style=\"color:#7A776F;text-decoration:underline;\">Me désinscrire de ces e-mails</a>");
            return sb.ToString();
        }

        /// <summary>Pied d'un e-mail transactionnel (compte, commande).</summary>
        public static string TransactionalFooter(string reason) => Enc(reason);

        public static bool IsSafeUrl(string? url) =>
            !string.IsNullOrWhiteSpace(url)
            && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase));

        // ---------- Version texte ----------

        private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex Breaks = new(@"<\s*(br|/p|/h1|/div|/tr|/table)\b[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Links = new("<a\\s[^>]*href=\"([^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex Head = new("<head>.*?</head>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex Hidden = new("<div style=\"display:none[^>]*>.*?</div>", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex Blank = new(@"\n[ \t]*\n(\s*\n)+", RegexOptions.Compiled);

        /// <summary>Version texte d'un HTML (à défaut d'une version écrite) : liens « texte (adresse) », sauts de ligne gardés.</summary>
        public static string ToPlainText(string html)
        {
            var s = Head.Replace(html, string.Empty);
            s = Hidden.Replace(s, string.Empty);
            s = Links.Replace(s, m =>
            {
                var text = Tags.Replace(m.Groups[2].Value, string.Empty).Trim();
                var href = WebUtility.HtmlDecode(m.Groups[1].Value);
                if (href.StartsWith("cid:", StringComparison.OrdinalIgnoreCase)) return text;
                return string.IsNullOrEmpty(text) || text == href ? href : $"{text} ({href})";
            });
            s = Breaks.Replace(s, "\n");
            s = Tags.Replace(s, string.Empty);
            s = WebUtility.HtmlDecode(s).Replace("\r", string.Empty);
            var lines = s.Split('\n').Select(l => l.Trim());
            s = string.Join("\n", lines);
            s = Blank.Replace(s, "\n\n");
            return s.Trim();
        }

        // ---------- Images du gabarit (ressources incorporées) ----------

        private static readonly (string Id, string Resource)[] Assets =
        {
            (HeaderLogoId, "Mimiarte.Emails.logo-email-clair.png"),
            (SignatureLogoId, "Mimiarte.Emails.logo-email-sombre.png"),
        };

        /// <summary>Les images du gabarit que ce HTML cite (<c>cid:</c>), à joindre au message.</summary>
        public static IReadOnlyList<EmailInlineImage> UsedAssets(string html)
        {
            var list = new List<EmailInlineImage>();
            foreach (var (id, resource) in Assets)
            {
                if (!html.Contains($"cid:{id}\"", StringComparison.Ordinal)) continue;
                var data = ReadResource(resource);
                if (data != null) list.Add(new EmailInlineImage(id, id + ".png", "image/png", data));
            }
            return list;
        }

        /// <summary>
        /// Pour un aperçu dans le navigateur, qui ne sait pas lire <c>cid:</c> : les images en base64.
        /// <paramref name="extra"/> : les images du message (celles du modèle).
        /// </summary>
        public static string InlineForPreview(string html, IEnumerable<EmailInlineImage>? extra = null)
        {
            var images = UsedAssets(html).Concat(extra ?? Array.Empty<EmailInlineImage>());
            foreach (var img in images)
                html = html.Replace($"cid:{img.ContentId}\"", $"data:{img.ContentType};base64,{Convert.ToBase64String(img.Data)}\"", StringComparison.Ordinal);
            return html;
        }

        private static readonly Dictionary<string, byte[]?> Cache = new();

        private static byte[]? ReadResource(string name)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(name, out var cached)) return cached;
                using var stream = typeof(EmailLayout).Assembly.GetManifestResourceStream(name);
                byte[]? data = null;
                if (stream != null)
                {
                    using var mem = new MemoryStream();
                    stream.CopyTo(mem);
                    data = mem.ToArray();
                }
                Cache[name] = data;
                return data;
            }
        }
    }
}
