using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Html;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>
    /// Aides des formulaires du compte, dans la langue de la page.
    /// VALIDATION : les attributs [Required(ErrorMessage = "…")] donnaient des messages figés en français. Chaque page
    /// valide désormais elle-même dans OnPost (ModelState.Clear() puis ModelState.AddModelError(champ, T("…"))) :
    /// les messages passent par T(), avec le texte français comme clé.
    /// </summary>
    public static class FormText
    {
        private static readonly EmailAddressAttribute EmailCheck = new();

        /// <summary>Adresse e-mail de forme valide (même règle que l'ancien [EmailAddress]).</summary>
        public static bool IsEmail(string? value) => !string.IsNullOrWhiteSpace(value) && EmailCheck.IsValid(value.Trim());

        /// <summary>Champ vide ou trop long ?</summary>
        public static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);
        public static bool TooLong(string? value, int max) => value != null && value.Length > max;

        /// <summary>
        /// Texte traduit contenant du HTML (lien, gras) : le texte est échappé, puis chaque {nom} est remplacé par le HTML
        /// donné. Usage : FormText.Rich(Model.T("Compte {email}"), ("email", $"&lt;strong&gt;{FormText.Enc(Model.Email)}&lt;/strong&gt;")).
        /// Le texte vient de T() SANS variables : les {nom} y restent, la traduction peut les déplacer.
        /// </summary>
        public static IHtmlContent Rich(string translated, params (string Name, string Html)[] parts)
        {
            var html = WebUtility.HtmlEncode(translated);
            foreach (var (name, value) in parts) html = html.Replace("{" + name + "}", value);
            return new HtmlString(html);
        }

        public static string Enc(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        // ---------------------------------------------------------------- messages d'accès partagés (Shared/AdminAccess.cs)
        // Mêmes textes que BanRules.Message, MaintenanceRules.Message et MaintenanceRules.RegisterMessage, traduits.
        public static string Banned(string? lang) => Mimiarte.I18n.Texts.T(lang, "Ce compte n’est plus accessible. Si vous pensez qu’il s’agit d’une erreur, contactez-nous.");
        public static string Maintenance(string? lang) => Mimiarte.I18n.Texts.T(lang, "Le site est en maintenance : la connexion est réservée à l’équipe Mimiarte pour le moment.");
        public static string RegistrationClosed(string? lang) => Mimiarte.I18n.Texts.T(lang, "Le site est en maintenance : les inscriptions sont fermées pour le moment. Revenez bientôt.");
    }
}
