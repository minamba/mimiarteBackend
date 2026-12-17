// Le texte saisi dans l'admin · E-mails devient du HTML sûr (et sa version texte).
// Repris de School IA (DiffusionService.ComposerCorps) : PAS D'ÉDITEUR ENRICHI, et c'est un choix —
// un éditeur visuel produit du HTML qu'on ne relit jamais et qui casse dans la moitié des messageries.
// Ici le texte est du texte : ce qu'on écrit est ce qui part.

using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimiarte.Emails
{
    /// <summary>Valeur d'une variable : un texte, et une adresse si c'est un lien (<c>{{lien_desinscription}}</c>).</summary>
    public sealed record EmailVariable(string Text, string? Url = null);

    /// <summary>
    /// Règles d'écriture (rappelées sous le champ du message) :
    /// une ligne vide crée un paragraphe ; <c>**gras**</c> ; une adresse https devient un lien ;
    /// <c>[texte](https://…)</c> fait un lien avec un texte ; <c>[[Texte du bouton]](https://…)</c> seul dans son
    /// paragraphe fait un bouton ; <c>[image:1]</c> place la première image ; <c>{{prenom}}</c>, <c>{{nom}}</c>,
    /// <c>{{lien_desinscription}}</c> sont remplacées pour chaque destinataire.
    /// TOUT EST ÉCHAPPÉ D'ABORD, puis on réintroduit ce qu'on autorise : aucun HTML saisi ne part tel quel.
    /// </summary>
    public static class EmailMarkup
    {
        public const string FirstNameVariable = "prenom";
        public const string LastNameVariable = "nom";
        public const string UnsubscribeVariable = "lien_desinscription";

        /// <summary>Les variables proposées dans l'écran (avec leur règle).</summary>
        public static readonly IReadOnlyList<(string Key, string Label)> KnownVariables = new[]
        {
            (FirstNameVariable, "Prénom du client (vide s’il n’est pas renseigné)"),
            (LastNameVariable, "Nom du client"),
            (UnsubscribeVariable, "Lien de désinscription — seulement pour une offre"),
        };

        private const string ParagraphStyle = "margin:0 0 18px 0;font-family:" + EmailLayout.BodyFont + ";font-size:15px;line-height:1.7;color:" + EmailLayout.Ink + ";";
        private const string LinkStyle = "color:" + EmailLayout.Black + ";text-decoration:underline;text-decoration-color:" + EmailLayout.Gold + ";";

        private static readonly Regex Button = new(@"^\[\[(.+?)\]\]\((https?://[^\s)]+)\)$", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex ButtonVariable = new(@"^\[\[(.+?)\]\]\(\{\{\s*(\w+)\s*\}\}\)$", RegexOptions.Compiled | RegexOptions.Singleline);
        // Un seul passage pour les trois formes de lien : jamais un lien transformé deux fois.
        private static readonly Regex Links = new(
            @"\[([^\[\]]+)\]\(((?:https?://|mailto:)[^\s)]+)\)|\[([^\[\]]+)\]\(\{\{\s*(\w+)\s*\}\}\)|(?<![\w/=""])(https?://[^\s<]+[^\s<.,;:!?)\]'])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Bold = new(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
        private static readonly Regex Image = new(@"\[image:(\d{1,2})\]", RegexOptions.Compiled);
        private static readonly Regex Variable = new(@"\{\{\s*(\w+)\s*\}\}", RegexOptions.Compiled);
        private static readonly Regex UnsubscribeMarker = new(@"\{\{\s*lien_?desinscription\s*\}\}", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Le corps en HTML. <paramref name="imageSource"/> : adresse de l'image N (par défaut <c>cid:image-N</c>).</summary>
        public static string ToHtml(string? text, int imageCount, IReadOnlyDictionary<string, EmailVariable>? variables,
            Func<int, string>? imageSource = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            imageSource ??= ImageContentUrl;
            var sb = new StringBuilder();

            foreach (var block in Blocks(text))
            {
                // LE BOUTON, AVANT TOUT LE RESTE : le paragraphe entier est remplacé.
                if (Button.Match(block) is { Success: true } b)
                {
                    var label = ReplaceVariables(b.Groups[1].Value, variables).Trim();
                    if (label.Length > 0) { sb.Append(EmailLayout.Button(label, b.Groups[2].Value)); continue; }
                }
                if (ButtonVariable.Match(block) is { Success: true } bv)
                {
                    var label = ReplaceVariables(bv.Groups[1].Value, variables).Trim();
                    var url = variables != null && variables.TryGetValue(bv.Groups[2].Value, out var v) ? v.Url : null;
                    if (label.Length > 0 && EmailLayout.IsSafeUrl(url)) sb.Append(EmailLayout.Button(label, url!));
                    continue;   // un bouton sans adresse ne s'affiche pas (ex. lien de désinscription d'une information)
                }

                var content = WebUtility.HtmlEncode(block).Replace("\n", "<br />");

                content = Links.Replace(content, m =>
                {
                    if (m.Groups[1].Success)
                        return $"<a href=\"{m.Groups[2].Value}\" style=\"{LinkStyle}\">{m.Groups[1].Value}</a>";
                    if (m.Groups[3].Success)
                    {
                        var url = variables != null && variables.TryGetValue(m.Groups[4].Value, out var v) ? v.Url : null;
                        return EmailLayout.IsSafeUrl(url)
                            ? $"<a href=\"{WebUtility.HtmlEncode(url)}\" style=\"{LinkStyle}\">{m.Groups[3].Value}</a>"
                            : string.Empty;
                    }
                    return $"<a href=\"{m.Groups[5].Value}\" style=\"{LinkStyle}\">{m.Groups[5].Value}</a>";
                });

                content = Bold.Replace(content, "<strong>$1</strong>");

                content = Image.Replace(content, m =>
                {
                    var n = int.Parse(m.Groups[1].Value);
                    if (n < 1 || n > imageCount) return string.Empty;
                    return $"<img src=\"{WebUtility.HtmlEncode(imageSource(n))}\" alt=\"\" width=\"512\" style=\"display:block;width:100%;max-width:512px;height:auto;border:0;margin:8px 0;\" />";
                });

                // LES VARIABLES EN DERNIER, et leurs valeurs échappées : un prénom saisi par un client n'est pas du HTML.
                content = Variable.Replace(content, m =>
                {
                    if (variables == null || !variables.TryGetValue(m.Groups[1].Value, out var v)) return m.Value;
                    if (v.Url != null)
                        return EmailLayout.IsSafeUrl(v.Url)
                            ? $"<a href=\"{WebUtility.HtmlEncode(v.Url)}\" style=\"{LinkStyle}\">{WebUtility.HtmlEncode(v.Text)}</a>"
                            : string.Empty;
                    return WebUtility.HtmlEncode(v.Text);
                });

                // Un paragraphe réduit à une image n'a pas besoin de la marge d'un paragraphe de texte.
                sb.Append($"<p style=\"{ParagraphStyle}\">{content}</p>");
            }
            return sb.ToString();
        }

        /// <summary>La version texte du même message (pour les messageries qui n'affichent pas le HTML).</summary>
        public static string ToPlainText(string? text, IReadOnlyDictionary<string, EmailVariable>? variables)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var parts = new List<string>();
            foreach (var block in Blocks(text))
            {
                if (Button.Match(block) is { Success: true } b)
                {
                    parts.Add($"{ReplaceVariables(b.Groups[1].Value, variables).Trim()} : {b.Groups[2].Value}");
                    continue;
                }
                if (ButtonVariable.Match(block) is { Success: true } bv)
                {
                    var url = variables != null && variables.TryGetValue(bv.Groups[2].Value, out var v) ? v.Url : null;
                    if (EmailLayout.IsSafeUrl(url)) parts.Add($"{ReplaceVariables(bv.Groups[1].Value, variables).Trim()} : {url}");
                    continue;
                }
                var s = Links.Replace(block, m =>
                {
                    if (m.Groups[1].Success) return $"{m.Groups[1].Value} ({m.Groups[2].Value})";
                    if (m.Groups[3].Success)
                    {
                        var url = variables != null && variables.TryGetValue(m.Groups[4].Value, out var v) ? v.Url : null;
                        return EmailLayout.IsSafeUrl(url) ? $"{m.Groups[3].Value} ({url})" : string.Empty;
                    }
                    return m.Groups[5].Value;
                });
                s = Bold.Replace(s, "$1");
                s = Image.Replace(s, string.Empty);
                s = Variable.Replace(s, m =>
                {
                    if (variables == null || !variables.TryGetValue(m.Groups[1].Value, out var v)) return m.Value;
                    return v.Url != null ? (EmailLayout.IsSafeUrl(v.Url) ? $"{v.Text} ({v.Url})" : string.Empty) : v.Text;
                });
                if (!string.IsNullOrWhiteSpace(s)) parts.Add(s.Trim());
            }
            return string.Join("\n\n", parts);
        }

        /// <summary>Les variables d'un texte simple (objet, titre) : remplacées, sans HTML.</summary>
        public static string ReplaceVariables(string? text, IReadOnlyDictionary<string, EmailVariable>? variables)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (variables == null || variables.Count == 0) return text;
            var replaced = Variable.Replace(text, m =>
                variables.TryGetValue(m.Groups[1].Value, out var v) ? v.Text : m.Value);
            // « Bonjour {{prenom}}, » sans prénom : pas d'espace orphelin avant la virgule.
            return Regex.Replace(replaced, @" +([,.!?])", "$1").Replace("  ", " ");
        }

        /// <summary>Vrai si un des textes contient <c>{{lien_desinscription}}</c> : la marque d'une OFFRE.</summary>
        public static bool ContainsUnsubscribeVariable(params string?[] texts) =>
            texts.Any(t => !string.IsNullOrEmpty(t) && UnsubscribeMarker.IsMatch(t));

        /// <summary>Le plus grand numéro d'image cité (<c>[image:3]</c> → 3).</summary>
        public static int HighestImageMarker(string? text) =>
            string.IsNullOrEmpty(text) ? 0 : Image.Matches(text).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();

        public static string ImageContentId(int n) => $"image-{n}";

        public static string ImageContentUrl(int n) => $"cid:{ImageContentId(n)}";

        private static IEnumerable<string> Blocks(string text) =>
            text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
                .Select(b => b.Trim('\n', ' ', '\t'))
                .Where(b => b.Length > 0);
    }
}
