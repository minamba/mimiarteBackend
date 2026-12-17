using System.Text.RegularExpressions;
using MimeKit;

namespace Mimiarte.Api.Services.Mailboxes
{
    /// <summary>
    /// LE HTML REÇU EST DU CONTENU HOSTILE (School IA, MessagerieService.Nettoyer) : n'importe qui connaissant l'adresse
    /// peut y écrire ce qu'il veut, et l'écran tourne dans une session qui a des droits d'administration.
    /// PREMIÈRE DES DEUX BARRIÈRES : on retire ici ce qui s'exécute ; l'écran l'affiche en plus dans un cadre isolé
    /// (iframe sandbox vide). Aucune des deux ne suffirait seule.
    /// </summary>
    public static class MailHtmlSanitizer
    {
        /// <summary>Les balises entières, contenu compris (sinon le code s'afficherait en clair).</summary>
        private static readonly Regex DangerousTags = new(
            @"<(script|iframe|object|embed|form|link|meta|base|frame|frameset|applet|svg|math|noscript|template)\b[^>]*>.*?</\1\s*>"
            + @"|<(script|iframe|object|embed|form|link|meta|base|frame|frameset|applet|svg|math|noscript|template|input|button|textarea|select)\b[^>]*/?>"
            + @"|</(script|iframe|object|embed|form|svg|math|noscript|template|button|textarea|select)\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        /// <summary>Les attributs d'événement (onclick, onerror…) : c'est par onerror qu'on exécute sans écrire « script ».</summary>
        private static readonly Regex EventAttributes = new(
            @"[\s/]on[a-z]+\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Les adresses javascript:, vbscript: et data:text/html dans les liens et sources.</summary>
        private static readonly Regex ScriptUrls = new(
            @"(href|src|action|formaction|xlink:href)\s*=\s*(""|')\s*(javascript|vbscript|data:text/html)[^""']*(""|')",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Les expressions CSS d'Internet Explorer.</summary>
        private static readonly Regex CssExpression = new(@"expression\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Les images en pièce liée (cid:) qui ne sont pas dans le message (logo d'un e-mail cité) : retirées.</summary>
        private static readonly Regex LinkedImage = new(
            @"<img\b[^>]*\ssrc\s*=\s*(""|')\s*cid:[^""']*(""|')[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Les sources d'images distantes, neutralisées par défaut (des traceurs d'ouverture, la plupart du temps).</summary>
        private static readonly Regex RemoteImage = new(
            @"(<img\b[^>]*?\s)src\s*=\s*(""|')(https?:)?//([^""']*)(""|')",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Les srcset distants (mêmes traceurs).</summary>
        private static readonly Regex RemoteSrcset = new(
            @"\ssrcset\s*=\s*(""|')[^""']*https?://[^""']*(""|')",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Les fonds distants : attribut background= et url(...) dans les styles.</summary>
        private static readonly Regex RemoteBackground = new(
            @"\sbackground\s*=\s*(""|')\s*(https?:)?//[^""']*(""|')",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RemoteCssUrl = new(
            @"url\(\s*(['""]?)\s*(https?:)?//[^)]*\)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Retire d'un HTML reçu ce qui peut s'exécuter.</summary>
        public static string Clean(string html)
        {
            var clean = DangerousTags.Replace(html, string.Empty);
            clean = LinkedImage.Replace(clean, string.Empty);
            clean = EventAttributes.Replace(clean, string.Empty);
            clean = ScriptUrls.Replace(clean, "$1=\"#\"");
            clean = CssExpression.Replace(clean, "invalid(");
            return clean;
        }

        /// <summary>Neutralise les images et fonds distants. <c>Blocked</c> : vrai s'il y en avait.</summary>
        public static (string Html, bool Blocked) BlockRemoteImages(string html)
        {
            var blocked = false;
            string Mark(Match m, string replacement) { blocked = true; return replacement; }

            var result = RemoteImage.Replace(html, m => Mark(m, $"{m.Groups[1].Value}data-src-bloquee={m.Groups[2].Value}{m.Groups[3].Value}//{m.Groups[4].Value}{m.Groups[5].Value}"));
            result = RemoteSrcset.Replace(result, m => Mark(m, string.Empty));
            result = RemoteBackground.Replace(result, m => Mark(m, string.Empty));
            result = RemoteCssUrl.Replace(result, m => Mark(m, "none"));
            return (result, blocked);
        }

        /// <summary>
        /// Les images du message lui-même, à leur place : chaque cid: que le message contient devient une image en base64
        /// (le navigateur ne sait pas résoudre cid:). Plafonné à 10 Mo : au-delà, elles restent dans les pièces jointes.
        /// </summary>
        public static string InlineLinkedImages(string html, MimeMessage message)
        {
            var total = 0L;
            foreach (var part in message.BodyParts.OfType<MimePart>())
            {
                if (string.IsNullOrEmpty(part.ContentId) || part.ContentType?.MediaType != "image") continue;
                if (!html.Contains($"cid:{part.ContentId}", StringComparison.OrdinalIgnoreCase)) continue;
                using var memory = new MemoryStream();
                part.Content.DecodeTo(memory);
                total += memory.Length;
                if (total > 10 * 1024 * 1024) break;
                html = Regex.Replace(html, $"cid:{Regex.Escape(part.ContentId)}",
                    $"data:{part.ContentType.MimeType};base64,{Convert.ToBase64String(memory.ToArray())}", RegexOptions.IgnoreCase);
            }
            return html;
        }
    }

    /// <summary>
    /// LES EN-TÊTES QUI TIENNENT LE FIL (School IA) : sans In-Reply-To et References, la réponse arrive détachée chez le
    /// client, qui reçoit un message isolé sans savoir de quoi on lui parle. References accumule toute la chaîne.
    /// </summary>
    public static class MailThreading
    {
        public static void Apply(MimeMessage reply, MimeMessage origin)
        {
            reply.Subject = Mimiarte.Domain.Emails.MailboxRules.ReplySubject(origin.Subject);
            if (string.IsNullOrWhiteSpace(origin.MessageId)) return;
            reply.InReplyTo = origin.MessageId;
            foreach (var reference in origin.References) reply.References.Add(reference);
            if (!reply.References.Contains(origin.MessageId)) reply.References.Add(origin.MessageId);
        }
    }

    /// <summary>
    /// LE GARDE-FOU DU DÉVELOPPEMENT (comme MailTransport) : en développement, une réponse ou un nouveau message part
    /// vers la boîte de test (EmailSettings:DevRedirectTo, sinon RecipientEmail), objet préfixé « [test → adresse] »,
    /// copies retirées. Sans boîte de test en développement, rien ne part. Aucun tiers ne reçoit un e-mail d'essai.
    /// </summary>
    public static class MailboxSendGuard
    {
        /// <summary>Rend l'erreur à afficher si l'envoi doit être refusé, sinon null (message éventuellement redirigé).</summary>
        public static string? Apply(MimeMessage message, bool isDevelopment, string? devRedirect)
        {
            if (!isDevelopment) return null;
            if (string.IsNullOrWhiteSpace(devRedirect))
                return "Développement : aucune boîte de test (EmailSettings:DevRedirectTo ou RecipientEmail). Rien ne part vers de vrais destinataires.";

            var original = string.Join(", ", message.To.Mailboxes.Select(m => m.Address));
            message.To.Clear();
            message.Cc.Clear();
            message.Bcc.Clear();
            message.To.Add(MailboxAddress.Parse(devRedirect));
            message.Subject = $"[test → {original}] {message.Subject}";
            return null;
        }
    }
}
