using System.Text;
using System.Text.RegularExpressions;
using Mimiarte.Domain.Emails;
using Mimiarte.Emails;

namespace Mimiarte.Api.Services.Emails
{
    /// <summary>
    /// LA SIGNATURE MISE EN PAGE, DANS L'IDENTITÉ DU SITE (School IA, SignatureRendu) : la formule de politesse, puis le
    /// logo, un filet d'or vertical, le nom en Playfair italique à la couleur du modèle, le rôle, l'adresse, le téléphone,
    /// le site et la ligne libre. Un tableau et des styles en ligne : Outlook ignore le reste. Tout ce qui vient d'une
    /// saisie est échappé. Le logo est joint au message (<c>cid:</c>).
    /// </summary>
    public static class EmailSignatureRenderer
    {
        /// <summary>Les couleurs proposées pour le nom (celles du site).</summary>
        public static readonly IReadOnlyList<(string Value, string Name)> Colors = new[]
        {
            ("#151515", "Noir"),
            ("#A58A58", "Or"),
            ("#202421", "Encre"),
            ("#7A776F", "Taupe"),
            ("#5E6B57", "Sauge"),
            ("#7A2E2E", "Bordeaux"),
        };

        private static readonly Regex Hex = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

        public static string SafeColor(string? c) => c != null && Hex.IsMatch(c) ? c : "#151515";

        public static string Render(EmailSignatureModel model, EmailSignerIdentity signer, string siteUrl)
        {
            static string E(string? s) => EmailLayout.Enc(s?.Trim());
            var color = SafeColor(model.Color);
            var font = EmailLayout.BodyFont;
            var name = EmailAudienceRules.DisplayName(signer.FirstName, signer.LastName) ?? "L’équipe Mimiarte";
            var site = siteUrl.TrimEnd('/');
            var siteLabel = Regex.Replace(site, "^https?://(www\\.)?", string.Empty);

            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(model.Closing))
                sb.Append($"<p style=\"margin:26px 0 0 0;font-family:{font};font-size:15px;line-height:1.7;color:{EmailLayout.Ink};\">{E(model.Closing)}</p>");

            sb.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:16px 0 0 0;\"><tr>");
            sb.Append($"<td class=\"sig-logo\" style=\"padding:0 18px 0 0;vertical-align:middle;\"><img src=\"cid:{EmailLayout.SignatureLogoId}\" width=\"120\" alt=\"Mimiarte\" style=\"display:block;width:120px;height:auto;border:0;\" /></td>");
            sb.Append($"<td class=\"sig-texte\" style=\"padding:4px 0 4px 18px;border-left:2px solid {EmailLayout.Gold};vertical-align:middle;font-family:{font};\">");
            sb.Append($"<div style=\"font-family:{EmailLayout.TitleFont};font-style:italic;font-size:20px;line-height:1.2;color:{color};\">{E(name)}</div>");

            if (model.ShowRole && !string.IsNullOrWhiteSpace(signer.RoleName))
                sb.Append($"<div style=\"margin-top:4px;font-size:10.5px;letter-spacing:2px;text-transform:uppercase;color:{EmailLayout.Gold};\">{E(signer.RoleName)}</div>");

            var lines = new List<string>();
            if (model.ShowEmail && !string.IsNullOrWhiteSpace(signer.Email))
                lines.Add($"<a href=\"mailto:{E(signer.Email)}\" style=\"color:{EmailLayout.Ink};text-decoration:none;white-space:nowrap;\">{E(signer.Email)}</a>");
            if (!string.IsNullOrWhiteSpace(model.Phone))
            {
                var call = Regex.Replace(model.Phone, "[^0-9+]", string.Empty);
                lines.Add($"<a href=\"tel:{E(call)}\" style=\"color:{EmailLayout.Ink};text-decoration:none;white-space:nowrap;\">{E(model.Phone)}</a>");
            }
            if (model.ShowSite)
                lines.Add($"<a href=\"{E(site)}\" style=\"color:{EmailLayout.Ink};text-decoration:none;\">{E(siteLabel)}</a>");
            if (lines.Count > 0)
                sb.Append($"<div style=\"margin-top:8px;font-size:13.5px;line-height:1.6;color:{EmailLayout.Ink};\">{string.Join("<br />", lines)}</div>");

            if (!string.IsNullOrWhiteSpace(model.FreeLine))
            {
                sb.Append($"<div style=\"width:48px;height:1px;margin:10px 0 7px 0;background-color:{EmailLayout.Line};font-size:0;line-height:0;\">&nbsp;</div>");
                sb.Append($"<div style=\"font-family:{EmailLayout.TitleFont};font-style:italic;font-size:13.5px;line-height:1.45;color:{EmailLayout.Muted};\">{E(model.FreeLine)}</div>");
            }

            sb.Append("</td></tr></table>");
            return sb.ToString();
        }
    }
}
