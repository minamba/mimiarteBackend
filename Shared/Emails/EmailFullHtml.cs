// LE MODE « HTML COMPLET » DES E-MAILS DE L'ADMIN — repris de School IA (HtmlComplet + DiffusionService.ComposerHtmlComplet).
// Demande du propriétaire : « c'est un agent (IA) qui va créer les mails et les templates : il faut qu'il puisse les écrire
// en HTML ». Un courriel déjà mis en page (du <!DOCTYPE html> au </html>) part TEL QUEL, sans le gabarit du site ;
// ses variables {{…}} sont remplacées pour chaque destinataire, valeurs ÉCHAPPÉES.
// Partagé par l'Api et le serveur d'identité (comme EmailLayout) ; aucune dépendance : testable sans serveur.

using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimiarte.Emails
{
    /// <summary>
    /// Le HTML complet collé dans l'admin : NETTOYÉ (rien ne peut s'y exécuter), variables remplacées, version texte,
    /// pied obligatoire ajouté s'il manque. Ce qui part est toujours passé par <see cref="Compose"/>.
    /// </summary>
    public static class EmailFullHtml
    {
        /// <summary>
        /// Taille maximale du HTML (caractères) : environ 200 Ko. Au-delà, Gmail coupe le message (« [Message tronqué] »)
        /// et beaucoup de filtres le jugent suspect. Les images se citent par adresse https, pas en base64.
        /// </summary>
        public const int MaxLength = 200_000;

        /// <summary>
        /// Le courriel composé pour un destinataire. <paramref name="promotion"/> : une offre — <c>{{lien_desinscription}}</c>
        /// devient son lien signé ; s'il manque (l'écran et le serveur le refusent avant), le pied commercial complet est
        /// ajouté en bas : AUCUNE OFFRE SANS LIEN DE DÉSINSCRIPTION. Sinon <paramref name="footerHtml"/> (« Vous recevez ce
        /// message… ») est ajouté si le HTML ne le dit pas déjà, comme le pied d'information de School IA.
        /// </summary>
        public static string Compose(string? html, IReadOnlyDictionary<string, EmailVariable>? variables, bool promotion,
            string? footerHtml, string? commercialFooterHtml)
        {
            // NETTOYÉ AVANT les variables : le texte nettoyé n'a plus de chevron dans une valeur d'attribut ni de note en
            // commentaire, donc « dans une balise » se juge de façon fiable.
            var source = Sanitize(html);
            var hasUnsubscribe = UnsubscribeMarker.IsMatch(source);

            var clean = Variable.Replace(source, m =>
            {
                var key = m.Groups[1].Value;
                if (variables == null || !variables.TryGetValue(key, out var v))
                    return m.Value;   // une variable inconnue reste visible, comme en mode texte

                if (InsideTag(source, m.Index))
                {
                    // href="{{lien_desinscription}}" : l'ADRESSE seule (« # » si elle n'existe pas pour ce message).
                    if (v.Url != null) return EmailLayout.IsSafeUrl(v.Url) ? WebUtility.HtmlEncode(v.Url) : "#";
                    if (UnsubscribeMarker.IsMatch(m.Value)) return "#";
                    return WebUtility.HtmlEncode(v.Text);
                }
                if (v.Url != null)
                    return EmailLayout.IsSafeUrl(v.Url)
                        ? $"<a href=\"{WebUtility.HtmlEncode(v.Url)}\" style=\"color:inherit;text-decoration:underline;\">{WebUtility.HtmlEncode(v.Text)}</a>"
                        : string.Empty;
                return WebUtility.HtmlEncode(v.Text);
            });

            // NETTOYÉ UNE 2E FOIS APRÈS les variables (School IA, contrôle d'Omar v2) : ce qui part est jugé tel quel.
            clean = Sanitize(clean);

            if (promotion)
            {
                if (!hasUnsubscribe && !string.IsNullOrWhiteSpace(commercialFooterHtml))
                    clean = AppendFooter(clean, commercialFooterHtml!);
            }
            else if (!string.IsNullOrWhiteSpace(footerHtml) && !SaysWhy.IsMatch(clean))
            {
                clean = AppendFooter(clean, footerHtml!);
            }
            return clean;
        }

        /// <summary>
        /// La version texte, ÉCRITE DEPUIS LE HTML (School IA, TexteBrut.Depuis) : sans en-tête, styles ni commentaires ;
        /// les liens deviennent « texte (adresse) ».
        /// </summary>
        public static string ToPlainText(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return string.Empty;
            var s = NotText.Replace(html, string.Empty);
            // Le texte d'aperçu caché (« preheader ») n'a pas sa place dans la version texte.
            s = HiddenBlock.Replace(s, string.Empty);
            return EmailLayout.ToPlainText(s);
        }

        /// <summary>Vrai si le HTML (commentaires exclus) contient <c>{{lien_desinscription}}</c>.</summary>
        public static bool ContainsUnsubscribe(string? html) =>
            !string.IsNullOrEmpty(html) && UnsubscribeMarker.IsMatch(Comments.Replace(html, string.Empty));

        // ----------------------------------------------------------------- outils de composition

        private static readonly Regex Variable = new(@"\{\{\s*(\w+)\s*\}\}", RegexOptions.Compiled);
        private static readonly Regex UnsubscribeMarker = new(@"\{\{\s*lien_?desinscription\s*\}\}", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Comments = new("<!--.*?-->", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex BodyEnd = new(@"</body\s*>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.RightToLeft);
        private static readonly Regex NotText = new(
            @"<head\b.*?</head\s*>|<style\b.*?</style\s*>|<title\b.*?</title\s*>|<!--.*?-->",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex HiddenBlock = new(
            @"<(div|span)\b[^>]*display\s*:\s*none[^>]*>.*?</\1\s*>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

        /// <summary>« Vous recevez ce message… » : le HTML dit déjà pourquoi le client le reçoit.</summary>
        private static readonly Regex SaysWhy = new(@"Vous(?:\s|&nbsp;|&#160;|\xa0)+recevez(?:\s|&nbsp;|&#160;|\xa0)+ce(?:\s|&nbsp;|&#160;|\xa0)+(?:message|courriel|e-mail)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Vrai si la position tombe DANS une balise (une valeur d'attribut : <c>href="{{…}}"</c>).</summary>
        private static bool InsideTag(string html, int position) =>
            position > 0 && html.LastIndexOf('<', position - 1) > html.LastIndexOf('>', position - 1);

        /// <summary>Le pied ajouté juste avant <c>&lt;/body&gt;</c> (à la fin s'il n'y en a pas).</summary>
        private static string AppendFooter(string html, string footerHtml)
        {
            var block = $"<div style=\"padding:18px 24px 26px 24px;font-family:{EmailLayout.BodyFont};font-size:11px;line-height:1.6;color:#9A968C;text-align:center;\">{footerHtml}</div>";
            var end = BodyEnd.Match(html);
            return end.Success ? html.Insert(end.Index, block) : html + block;
        }

        // ----------------------------------------------------------------- nettoyage (repris de School IA, HtmlComplet.Nettoyer)

        /// <summary>
        /// Le HTML collé, sans rien qui puisse s'exécuter — dans une messagerie (qui le bloque déjà), mais surtout dans
        /// l'aperçu et l'historique de l'admin. UN ANALYSEUR, PAS DES REGEX : le texte est découpé en balises et attributs
        /// comme le fait un navigateur (HTML5) — un attribut commence après une espace OU un « / », ou juste après une
        /// valeur entre guillemets ; un « &gt; » entre guillemets ne ferme pas la balise ; les entités sont décodées avant
        /// de juger une adresse. Ce qu'on juge est donc ce que le navigateur verra.
        ///
        /// Ce qui part :
        /// - <c>script</c>, <c>iframe</c>, <c>noscript</c>, <c>noembed</c>, <c>noframes</c>, <c>xmp</c> AVEC leur contenu ;
        ///   les balises <c>object</c>, <c>embed</c>, <c>applet</c>, <c>frameset</c>, <c>frame</c>, <c>base</c>, <c>svg</c>,
        ///   <c>math</c>, <c>template</c>, <c>plaintext</c>, <c>meta refresh</c> ;
        /// - tout attribut <c>on…</c> (quelle que soit la façon de l'écrire), <c>srcdoc</c>, <c>formaction</c>, et tout
        ///   attribut au nom invalide ;
        /// - toute adresse dont le protocole n'est pas http, https, mailto, tel, sms ou cid (ou <c>data:image/…</c> pour une
        ///   image) : remplacée par « # » — donc <c>javascript:</c> ;
        /// - un <c>style</c> qui contient <c>expression(</c>, <c>javascript:</c>, <c>behavior:</c> ou <c>-moz-binding</c> ;
        /// - les commentaires ordinaires (les commentaires conditionnels d'Outlook restent, leur contenu nettoyé).
        ///
        /// Une balise sans rien à retirer est recopiée À L'IDENTIQUE (la maquette ne bouge pas). Le nettoyage est stable :
        /// le repasser ne change plus rien.
        /// </summary>
        public static string Sanitize(string? html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            var output = new StringBuilder(html.Length);
            Parse(html, output);
            return output.ToString();
        }

        /// <summary>Retirés avec leur contenu (texte brut jusqu'à la balise de fin, comme le lit le navigateur).</summary>
        private static readonly HashSet<string> RemovedWithContent = new(StringComparer.OrdinalIgnoreCase)
        {
            "script", "iframe", "noscript", "noembed", "noframes", "xmp",
        };

        /// <summary>Retirés seuls (leur contenu reste, nettoyé). <c>svg</c> et <c>math</c> partent : rien n'est lu en « contenu étranger ».</summary>
        private static readonly HashSet<string> RemovedAlone = new(StringComparer.OrdinalIgnoreCase)
        {
            "object", "embed", "applet", "frameset", "frame", "base", "svg", "math", "template", "plaintext",
            "param", "portal", "isindex",
        };

        /// <summary>Gardés, mais leur contenu est du texte brut jusqu'à la balise de fin.</summary>
        private static readonly HashSet<string> RawTextKept = new(StringComparer.OrdinalIgnoreCase)
        {
            "style", "title", "textarea",
        };

        /// <summary>Les attributs qui portent une adresse.</summary>
        private static readonly HashSet<string> UrlAttributes = new(StringComparer.OrdinalIgnoreCase)
        {
            "href", "src", "action", "background", "poster", "cite", "longdesc", "usemap", "lowsrc", "dynsrc",
            "codebase", "data", "xlink:href", "profile", "manifest", "ping", "srcset", "imagesrcset", "archive",
            "classid", "icon", "itemtype",
        };

        /// <summary>Les attributs d'image, seuls à accepter <c>data:image/…</c>.</summary>
        private static readonly HashSet<string> ImageAttributes = new(StringComparer.OrdinalIgnoreCase)
        {
            "src", "background", "poster", "lowsrc", "srcset", "imagesrcset",
        };

        private static readonly HashSet<string> ForbiddenAttributes = new(StringComparer.OrdinalIgnoreCase) { "srcdoc", "formaction" };

        private static readonly HashSet<string> AllowedSchemes = new(StringComparer.Ordinal) { "http", "https", "mailto", "tel", "sms", "cid" };

        private static readonly Regex ValidName = new(@"^[a-zA-Z][a-zA-Z0-9:_.-]*$", RegexOptions.Compiled);
        private static readonly Regex ValidAttributeName = new(@"^[a-zA-Z_:][a-zA-Z0-9:_.-]*$", RegexOptions.Compiled);
        private static readonly Regex ImageData = new(@"^data:image/(png|gif|jpe?g|webp|bmp);", RegexOptions.Compiled);
        private static readonly Regex DangerousCss = new(@"expression\s*\(|javascript\s*:|vbscript\s*:|behavior\s*:|-moz-binding",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DoctypeOrOutlook = new(@"^<!(doctype\s[^<>]*|\[if\s[^<>\]]*\]|\[endif\])>$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex OutlookMarker = new(@"^(\[if\s[^<>\]]{0,80}\]><!|<!\[endif\]|>?)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex OutlookConditional = new(@"^(?<si>\[if\s[^<>\]]{0,80}\]>)(?<dedans>.*?)(?<fin><!\[endif\])?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

        /// <summary>Espaces, contrôles et caractères invisibles : retirés avant de lire un protocole.</summary>
        private static readonly Regex Invisible = new(@"[\x00-\x20\x7f-\xa0\xad​-‏  ⁠﻿]+", RegexOptions.Compiled);

        private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\f' or '\r';

        private static bool IsLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

        private static void Parse(string html, StringBuilder output)
        {
            var i = 0;
            var n = html.Length;

            while (i < n)
            {
                var c = html[i];
                if (c != '<')
                {
                    output.Append(c);
                    i++;
                    continue;
                }

                // « <!-- » : un commentaire.
                if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
                {
                    i = Comment(html, i, output);
                    continue;
                }

                // « <!…> » et « <?…> » : un commentaire de fortune jusqu'au premier « > ». Seuls le DOCTYPE et les marques
                // d'Outlook « <![if …]> » / « <![endif]> » (inertes pour un navigateur) sont gardés.
                if (i + 1 < n && html[i + 1] is '!' or '?')
                {
                    var end = html.IndexOf('>', i + 2);
                    var part = end < 0 ? html[i..] : html[i..(end + 1)];
                    if (DoctypeOrOutlook.IsMatch(part)) output.Append(part);
                    i = end < 0 ? n : end + 1;
                    continue;
                }

                // « </nom …> » : une balise de fin, réécrite « </nom> » (ses attributs, ignorés du navigateur, partent).
                if (i + 1 < n && html[i + 1] == '/')
                {
                    if (i + 2 < n && IsLetter(html[i + 2]))
                    {
                        var closing = ReadTag(html, i + 2);
                        if (!RemovedWithContent.Contains(closing.Name) && !RemovedAlone.Contains(closing.Name) && ValidName.IsMatch(closing.Name))
                            output.Append("</").Append(closing.Name).Append('>');
                        i = closing.End;
                        continue;
                    }

                    // « </> » est ignoré, « </ autre chose> » est un commentaire de fortune : rien ne part.
                    var end = html.IndexOf('>', i + 2);
                    i = end < 0 ? n : end + 1;
                    continue;
                }

                // « < » suivi d'une lettre : une balise d'ouverture. Sinon, c'est du texte (écrit « &lt; », même rendu).
                if (i + 1 >= n || !IsLetter(html[i + 1]))
                {
                    output.Append("&lt;");
                    i++;
                    continue;
                }

                var tag = ReadTag(html, i + 1);
                var name = tag.Name;

                if (RemovedWithContent.Contains(name))
                {
                    // Le contenu part jusqu'à la balise de fin ; sans elle, seule l'ouverture part (rien ne s'exécute).
                    var contentEnd = EndOfRawText(html, tag.End, name);
                    i = contentEnd < 0 ? tag.End : contentEnd;
                    continue;
                }

                if (RemovedAlone.Contains(name) || !ValidName.IsMatch(name) || IsMetaRefresh(tag))
                {
                    i = tag.End;
                    continue;
                }

                output.Append(Rewrite(html, i, tag));
                i = tag.End;

                if (RawTextKept.Contains(name))
                {
                    var closeStart = StartOfEndTag(html, i, name);
                    if (closeStart < 0) continue;   // pas de fin : la suite est lue comme du HTML ordinaire

                    var content = html[i..closeStart];
                    if (name.Equals("style", StringComparison.OrdinalIgnoreCase))
                    {
                        content = DangerousCss.Replace(content, m => m.Value.StartsWith('-') ? "x-moz-bloque" : "x-" + m.Value.Replace(":", "-").Replace("(", "-"));
                        content = CssChevrons(content);
                    }
                    else
                    {
                        // « title » et « textarea » décodent les entités : « &lt; » s'y affiche « < », aucune balise possible.
                        content = content.Replace("<", "&lt;");
                    }

                    output.Append(content);
                    i = closeStart;   // la balise de fin est lue au tour suivant
                }
            }
        }

        /// <summary>
        /// AUCUN « &lt; » DANS UNE FEUILLE DE STYLE : un analyseur ancien y lirait des balises. Chaque « &lt; » devient
        /// l'échappement CSS « \3c » (même caractère pour le CSS), sauf la marque « &lt;!-- » des vieux courriels.
        /// </summary>
        private static string CssChevrons(string css)
        {
            if (css.IndexOf('<') < 0) return css;
            var sb = new StringBuilder(css.Length + 8);
            for (var k = 0; k < css.Length; k++)
            {
                if (css[k] == '<' && string.CompareOrdinal(css, k, "<!--", 0, 4) != 0) sb.Append(@"\3c ");
                else sb.Append(css[k]);
            }
            return sb.ToString();
        }

        /// <summary>Un commentaire à partir de « &lt;!-- » ; rend la position qui suit. Les ordinaires partent, ceux d'Outlook restent.</summary>
        private static int Comment(string html, int start, StringBuilder output)
        {
            var n = html.Length;
            var body = start + 4;

            int bodyEnd, after;
            if (body < n && html[body] == '>') { bodyEnd = body; after = body + 1; }
            else if (body + 1 < n && html[body] == '-' && html[body + 1] == '>') { bodyEnd = body; after = body + 2; }
            else
            {
                var a = html.IndexOf("-->", body, StringComparison.Ordinal);
                var b = html.IndexOf("--!>", body, StringComparison.Ordinal);
                if (a < 0 && b < 0) return n;   // jamais fermé : un commentaire jusqu'au bout
                if (a >= 0 && (b < 0 || a <= b)) { bodyEnd = a; after = a + 3; }
                else { bodyEnd = b; after = b + 4; }
            }

            var content = html[body..bodyEnd];

            // « <!--[if !mso]><!--> », « <!--<![endif]--> » : des marques sans contenu, gardées telles quelles.
            if (OutlookMarker.IsMatch(content))
            {
                output.Append(html, start, after - start);
                return after;
            }

            // « <!--[if mso]> … <![endif]--> » : le HTML d'Outlook, nettoyé comme le reste.
            var conditional = OutlookConditional.Match(content);
            if (conditional.Success)
            {
                var inside = Sanitize(conditional.Groups["dedans"].Value);
                // Le contenu nettoyé ne doit pas pouvoir fermer le commentaire avant l'heure.
                if (!inside.Contains("-->") && !inside.Contains("--!>") && !inside.EndsWith('-') && !inside.EndsWith("--!"))
                {
                    output.Append("<!--").Append(conditional.Groups["si"].Value).Append(inside)
                        .Append(conditional.Groups["fin"].Value).Append(html, bodyEnd, after - bodyEnd);
                }
            }

            return after;
        }

        private sealed record Attribute(string Name, string? Value);

        private sealed record Tag(string Name, List<Attribute> Attributes, bool SelfClosing, int End);

        /// <summary>Une balise lue comme le fait le navigateur (HTML5) à partir de la première lettre du nom ; End = après le « &gt; ».</summary>
        private static Tag ReadTag(string html, int start)
        {
            var n = html.Length;
            var i = start;
            while (i < n && !IsSpace(html[i]) && html[i] != '/' && html[i] != '>') i++;
            var name = html[start..i].ToLowerInvariant();

            var attributes = new List<Attribute>();
            var selfClosing = false;

            while (i < n)
            {
                var c = html[i];
                if (IsSpace(c)) { i++; continue; }
                if (c == '>') { i++; return new Tag(name, attributes, selfClosing, i); }
                if (c == '/')
                {
                    i++;
                    selfClosing = i < n && html[i] == '>';
                    continue;
                }

                selfClosing = false;

                // Le nom : jusqu'à une espace, « / », « > » ou « = » (un « = » en tête fait partie du nom).
                var nameStart = i;
                i++;
                while (i < n && !IsSpace(html[i]) && html[i] != '/' && html[i] != '>' && html[i] != '=') i++;
                var attributeName = html[nameStart..i].ToLowerInvariant();

                var j = i;
                while (j < n && IsSpace(html[j])) j++;
                if (j >= n || html[j] != '=')
                {
                    attributes.Add(new Attribute(attributeName, null));
                    i = j;
                    continue;
                }

                i = j + 1;
                while (i < n && IsSpace(html[i])) i++;
                if (i >= n) { attributes.Add(new Attribute(attributeName, string.Empty)); break; }

                string value;
                if (html[i] is '"' or '\'')
                {
                    var quote = html[i];
                    var valueEnd = html.IndexOf(quote, i + 1);
                    if (valueEnd < 0) { value = html[(i + 1)..]; i = n; }
                    else { value = html[(i + 1)..valueEnd]; i = valueEnd + 1; }
                    // Juste après le guillemet, un autre attribut peut commencer SANS espace : src="x"onerror=…
                }
                else if (html[i] == '>')
                {
                    value = string.Empty;
                }
                else
                {
                    var valueStart = i;
                    while (i < n && !IsSpace(html[i]) && html[i] != '>') i++;
                    value = html[valueStart..i];
                }

                attributes.Add(new Attribute(attributeName, value));
            }

            return new Tag(name, attributes, selfClosing, n);
        }

        /// <summary>La position du « &lt; » de la balise de fin « &lt;/nom » d'un texte brut, ou -1.</summary>
        private static int StartOfEndTag(string html, int from, string name)
        {
            var i = from;
            while (true)
            {
                var p = html.IndexOf("</", i, StringComparison.Ordinal);
                if (p < 0) return -1;
                var afterName = p + 2 + name.Length;
                if (afterName <= html.Length
                    && string.Compare(html, p + 2, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0
                    && (afterName == html.Length || IsSpace(html[afterName]) || html[afterName] is '/' or '>'))
                    return p;
                i = p + 2;
            }
        }

        /// <summary>La position après la balise de fin d'un élément retiré avec son contenu, ou -1.</summary>
        private static int EndOfRawText(string html, int from, string name)
        {
            var closeStart = StartOfEndTag(html, from, name);
            return closeStart < 0 ? -1 : ReadTag(html, closeStart + 2).End;
        }

        private static bool IsMetaRefresh(Tag tag) =>
            tag.Name == "meta"
            && tag.Attributes.Any(a => a.Name == "http-equiv"
                                       && Invisible.Replace(Decode(a.Value ?? string.Empty), string.Empty).Equals("refresh", StringComparison.OrdinalIgnoreCase));

        /// <summary>La balise recopiée telle quelle si rien n'est à retirer, sinon réécrite avec ce qui reste.</summary>
        private static string Rewrite(string html, int start, Tag tag)
        {
            var kept = new List<Attribute>();
            var changed = false;

            foreach (var attribute in tag.Attributes)
            {
                var judged = Judge(attribute);
                if (!ReferenceEquals(judged, attribute)) changed = true;
                if (judged is not null) kept.Add(judged);
            }

            var raw = html[start..tag.End];

            // Recopiée telle quelle seulement si elle est fermée et qu'aucune valeur ne contient « < » ou « > ».
            if (!changed && raw.EndsWith('>') && !tag.Attributes.Any(a => a.Value is not null && a.Value.IndexOfAny(['<', '>']) >= 0))
                return raw;

            var sb = new StringBuilder("<").Append(tag.Name);
            foreach (var a in kept)
            {
                sb.Append(' ').Append(a.Name);
                if (a.Value is not null)
                    sb.Append("=\"").Append(a.Value.Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;")).Append('"');
            }

            if (tag.SelfClosing) sb.Append(" /");
            return sb.Append('>').ToString();
        }

        /// <summary>L'attribut tel quel, corrigé (adresse remplacée par « # »), ou null s'il part.</summary>
        private static Attribute? Judge(Attribute attribute)
        {
            var name = attribute.Name;
            if (!ValidAttributeName.IsMatch(name)) return null;
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase)) return null;
            if (ForbiddenAttributes.Contains(name)) return null;
            if (attribute.Value is null) return attribute;

            var read = Decode(attribute.Value);

            if (name == "style")
            {
                var css = Invisible.Replace(Regex.Replace(read, @"/\*.*?\*/|\\", string.Empty, RegexOptions.Singleline), string.Empty);
                return DangerousCss.IsMatch(css) ? null : attribute;
            }

            if (UrlAttributes.Contains(name))
            {
                var allowed = name is "srcset" or "imagesrcset"
                    ? read.Split(',').All(candidate => IsAllowedUrl(candidate.Trim().Split(' ', '\t', '\n')[0], image: true))
                    : IsAllowedUrl(read, ImageAttributes.Contains(name));
                return allowed ? attribute : attribute with { Value = "#" };
            }

            // Tout autre attribut : une adresse exécutable n'a rien à y faire (values, to, content…).
            var compact = Invisible.Replace(read, string.Empty).ToLowerInvariant();
            return compact.Contains("javascript:") || compact.Contains("vbscript:") || compact.Contains("data:text/html")
                ? attribute with { Value = "#" }
                : attribute;
        }

        /// <summary>
        /// Vrai si l'adresse (déjà décodée) est relative ou d'un protocole permis. Les espaces et invisibles sont retirés
        /// AVANT de lire le protocole (« java&amp;#9;script: » est du javascript: pour un navigateur).
        /// </summary>
        private static bool IsAllowedUrl(string url, bool image)
        {
            var a = Invisible.Replace(url, string.Empty);
            if (a.Length == 0) return true;

            var colon = a.IndexOf(':');
            var separator = a.IndexOfAny(['/', '?', '#']);
            var head = separator < 0 ? a : a[..separator];

            if (colon < 0 || (separator >= 0 && separator < colon))
                return !head.Contains('&') && !head.Contains('\\');   // relative

            var scheme = a[..colon].ToLowerInvariant();
            if (AllowedSchemes.Contains(scheme)) return true;
            return image && scheme == "data" && ImageData.IsMatch(a.ToLowerInvariant());
        }

        // ----------------------------------------------------------------- entités du HTML5

        /// <summary>Une entité numérique prend TOUS ses chiffres, comme le navigateur (« &amp;#0000000058; » est « : »).</summary>
        private static readonly Regex Entity = new(
            @"&(?:#(?<dec>[0-9]+);?|#[xX](?<hex>[0-9a-fA-F]+);?|(?<nom>[a-zA-Z][a-zA-Z0-9]{1,31});)", RegexOptions.Compiled);

        private static int NumericValue(string digits, int @base)
        {
            const int Beyond = 0x110000;
            var value = 0;
            foreach (var c in digits)
            {
                var digit = c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;
                value = value * @base + digit;
                if (value >= Beyond) return Beyond;
            }
            return value;
        }

        /// <summary>Les entités du HTML5 absentes du HTML 4 qui servent à cacher un protocole : &amp;Tab;, &amp;colon;, &amp;NewLine;…</summary>
        private static readonly Dictionary<string, string> Html5Entities = new(StringComparer.Ordinal)
        {
            ["Tab"] = "\t", ["NewLine"] = "\n", ["colon"] = ":", ["sol"] = "/", ["quest"] = "?", ["num"] = "#",
            ["lpar"] = "(", ["rpar"] = ")", ["period"] = ".", ["excl"] = "!", ["comma"] = ",", ["semi"] = ";",
            ["equals"] = "=", ["plus"] = "+", ["lowbar"] = "_", ["UnderBar"] = "_", ["dollar"] = "$", ["percnt"] = "%",
            ["ast"] = "*", ["midast"] = "*", ["bsol"] = "\\", ["Hat"] = "^", ["grave"] = "`", ["DiacriticalGrave"] = "`",
            ["lsqb"] = "[", ["lbrack"] = "[", ["rsqb"] = "]", ["rbrack"] = "]", ["lcub"] = "{", ["lbrace"] = "{",
            ["rcub"] = "}", ["rbrace"] = "}", ["verbar"] = "|", ["vert"] = "|", ["VerticalLine"] = "|", ["apos"] = "'",
            ["QUOT"] = "\"", ["AMP"] = "&", ["LT"] = "<", ["GT"] = ">", ["NonBreakingSpace"] = " ",
            ["ZeroWidthSpace"] = "​", ["NegativeVeryThinSpace"] = "​", ["NegativeThinSpace"] = "​",
            ["NegativeMediumSpace"] = "​", ["NegativeThickSpace"] = "​", ["NoBreak"] = "⁠",
            ["shy"] = "­", ["commat"] = "@", ["newline"] = "\n",
        };

        /// <summary>Une valeur d'attribut telle que le navigateur la lit (un seul décodage, comme lui).</summary>
        private static string Decode(string value) =>
            value.IndexOf('&') < 0
                ? value
                : Entity.Replace(value, m =>
                {
                    if (m.Groups["dec"].Success || m.Groups["hex"].Success)
                    {
                        var code = m.Groups["dec"].Success ? NumericValue(m.Groups["dec"].Value, 10) : NumericValue(m.Groups["hex"].Value, 16);
                        if (code is <= 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF)) return "�";
                        return char.ConvertFromUtf32(code);
                    }

                    var entityName = m.Groups["nom"].Value;
                    if (Html5Entities.TryGetValue(entityName, out var text)) return text;
                    var html4 = WebUtility.HtmlDecode(m.Value);
                    return html4 != m.Value ? html4 : m.Value;
                });
    }
}
