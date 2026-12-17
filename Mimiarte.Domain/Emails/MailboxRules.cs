using System.Net;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Emails
{
    /// <summary>
    /// LES RÈGLES DE LA MESSAGERIE, sans serveur ni base : testables seules. Reprises de School IA (AdminController,
    /// MessagerieService), adaptées à Mimiarte : domaine imposé (mimia.fr → mimiarte.com), fonction de signature saisie.
    /// </summary>
    public static class MailboxRules
    {
        /// <summary>Longueur maximale de la fonction affichée sous le nom, dans une signature.</summary>
        public const int TitleMaxLength = 80;

        /// <summary>Au plus autant d'adresses en copie (Cc + Cci) : une réponse n'est pas une diffusion.</summary>
        public const int MaxCopies = 20;

        private static readonly Regex Address = new(@"^[^\s@,;<>""]+@[^\s@,;<>""]+\.[^\s@,;<>""]+$", RegexOptions.Compiled);
        private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

        /// <summary>Une adresse bien écrite (un seul @, un domaine avec un point, ni espace ni séparateur).</summary>
        public static bool IsValidAddress(string? address) =>
            !string.IsNullOrWhiteSpace(address) && address.Length <= 254 && Address.IsMatch(address.Trim());

        /// <summary>
        /// « MA BOÎTE » N'ACCEPTE QUE LE DOMAINE DU SITE : prenom@mimiarte.com, jamais une adresse Gmail ni un
        /// sous-domaine (le serveur IMAP/SMTP configuré est celui de mimiarte.com, et une réponse doit partir de chez nous).
        /// </summary>
        public static bool IsAllowedAddress(string? address, string domain)
        {
            if (!IsValidAddress(address) || string.IsNullOrWhiteSpace(domain)) return false;
            var at = address!.Trim().LastIndexOf('@');
            return string.Equals(address.Trim()[(at + 1)..], domain.Trim().TrimStart('@'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Une adresse qui ne lit pas ses e-mails : no-reply (et ses variantes), ou la boîte elle-même. School IA refuse
        /// d'y répondre plutôt que d'envoyer dans le vide.
        /// </summary>
        public static bool CannotReceive(string? address, string? ownAddress)
        {
            if (string.IsNullOrWhiteSpace(address)) return true;
            var local = address.Split('@')[0].ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(".", "");
            return local is "noreply" or "donotreply" or "nepasrepondre"
                   || string.Equals(address.Trim(), ownAddress?.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// « Bonjour Marie Dupont, » ou « Bonjour, » — jamais « Bonjour , », jamais une adresse en guise de nom.
        /// Le nom du compte client d'abord (prénom puis nom, dans le bon ordre), sinon le nom affiché par la messagerie.
        /// Le résultat est du HTML ÉCHAPPÉ.
        /// </summary>
        public static string Greeting(string? displayName, string? accountFirstName = null, string? accountLastName = null)
        {
            var fromAccount = string.Join(' ', new[] { accountFirstName, accountLastName }
                .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));
            var name = string.IsNullOrWhiteSpace(fromAccount)
                ? Spaces.Replace(displayName ?? string.Empty, " ").Trim().Trim('"', '\'').Trim()
                : fromAccount;
            if (string.IsNullOrWhiteSpace(name) || name.Contains('@')) return "Bonjour,";
            return $"Bonjour {WebUtility.HtmlEncode(name)},";
        }

        /// <summary>L'objet d'une réponse : « Re : … », sans doubler le « Re ».</summary>
        public static string ReplySubject(string? subject)
        {
            var s = (subject ?? string.Empty).Trim();
            if (s.Length == 0) return "Re : Votre message";
            return Regex.IsMatch(s, @"^re\s*:", RegexOptions.IgnoreCase) ? s : $"Re : {s}";
        }

        /// <summary>
        /// La fonction saisie pour une signature : espaces resserrés, bornée à <see cref="TitleMaxLength"/> caractères ;
        /// null si vide (on retombe alors sur le rôle). L'échappement HTML se fait au rendu.
        /// </summary>
        public static string? CleanTitle(string? title)
        {
            var t = Spaces.Replace(title ?? string.Empty, " ").Trim();
            if (t.Length == 0) return null;
            return t.Length <= TitleMaxLength ? t : t[..TitleMaxLength].TrimEnd();
        }

        /// <summary>L'adresse saisie pour une signature : null si vide OU mal écrite (le serveur refuse avant d'enregistrer).</summary>
        public static string? CleanDisplayEmail(string? email)
        {
            var e = (email ?? string.Empty).Trim();
            return IsValidAddress(e) ? e : null;
        }

        /// <summary>L'adresse affichée : celle saisie pour l'attribution, sinon celle du compte ou de la boîte.</summary>
        public static string? ResolveEmail(string? custom, string? fallback) => CleanDisplayEmail(custom) ?? fallback?.Trim();

        /// <summary>La fonction affichée : celle saisie pour l'attribution, sinon celle par défaut (rôle, « Service client »…).</summary>
        public static string? ResolveTitle(string? custom, string? fallback) => CleanTitle(custom) ?? CleanTitle(fallback);

        /// <summary>
        /// Lit une liste d'adresses de copie : espaces retirés, doublons retirés (sans casse), adresses déjà présentes
        /// (<paramref name="already"/>) écartées. Rend l'erreur à afficher pour une adresse mal écrite ou une liste trop longue.
        /// </summary>
        public static (IReadOnlyList<string> Addresses, string? Error) ParseAddresses(IEnumerable<string>? input, IEnumerable<string>? already = null)
        {
            var seen = new HashSet<string>((already ?? Array.Empty<string>()).Select(a => a.Trim()), StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var raw in (input ?? Array.Empty<string>()).SelectMany(x => (x ?? string.Empty).Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)))
            {
                var a = raw.Trim();
                if (!IsValidAddress(a)) return (Array.Empty<string>(), $"L’adresse « {a} » est mal écrite.");
                if (seen.Add(a)) list.Add(a);
            }
            if (list.Count > MaxCopies) return (Array.Empty<string>(), $"Au plus {MaxCopies} adresses en copie.");
            return (list, null);
        }

        /// <summary>Une liste d'adresses en une ligne « a@x.fr, b@y.fr » (brouillons), ou null si vide.</summary>
        public static string? Join(IEnumerable<string>? addresses)
        {
            var list = (addresses ?? Array.Empty<string>()).Select(a => a?.Trim()).Where(a => !string.IsNullOrEmpty(a)).ToList();
            return list.Count == 0 ? null : string.Join(", ", list);
        }

        /// <summary>Le texte coupé proprement pour une citation ou un extrait.</summary>
        public static string Cut(string? text, int max)
        {
            var t = text ?? string.Empty;
            return t.Length <= max ? t : t[..max].TrimEnd() + "…";
        }
    }
}
