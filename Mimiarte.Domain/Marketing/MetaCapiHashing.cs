using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Marketing
{
    /// <summary>
    /// Normalisation puis hachage SHA-256 des données client envoyées à l'API Conversions de Meta
    /// (Min's, Telegram 3563, 25/12/2026 : « Oui api conversion »). Règles de Meta : minuscules, espaces retirés,
    /// téléphone en chiffres seuls avec l'indicatif du pays, pays en code ISO à 2 lettres. Une valeur vide ne donne
    /// rien (null) : on n'envoie jamais le hachage d'une chaîne vide. Aucune donnée en clair ne sort de cette classe.
    /// </summary>
    public static class MetaCapiHashing
    {
        /// <summary>SHA-256 en hexadécimal minuscule (64 caractères) ; null si la valeur normalisée est vide.</summary>
        public static string? Sha256(string? normalized)
        {
            if (string.IsNullOrEmpty(normalized)) return null;
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        /// <summary>Adresse e-mail : espaces retirés, minuscules ; null si ce n'est pas une adresse (pas de @).</summary>
        public static string? NormalizeEmail(string? email)
        {
            if (string.IsNullOrWhiteSpace(email)) return null;
            var e = email.Trim().ToLowerInvariant();
            var at = e.IndexOf('@');
            return at > 0 && at < e.Length - 1 ? e : null;
        }

        /// <summary>
        /// Téléphone : chiffres seuls, avec l'indicatif du pays et sans zéro de tête. « +33 6 12… » et « 0033 6 12… »
        /// donnent 336… ; un numéro national (« 06 12… ») reçoit l'indicatif du pays de l'adresse s'il est connu
        /// (voir <see cref="CallingCode"/>), sinon il n'est pas envoyé (un numéro sans indicatif ne correspond à rien).
        /// </summary>
        public static string? NormalizePhone(string? phone, string? countryIso2)
        {
            if (string.IsNullOrWhiteSpace(phone)) return null;
            // « +33 (0)6 12… » : le 0 entre parenthèses ne se compose pas depuis l'étranger, on le retire.
            var raw = Regex.Replace(phone.Trim(), @"\(\s*0\s*\)", "");
            var digits = new StringBuilder();
            foreach (var c in raw) if (c >= '0' && c <= '9') digits.Append(c);
            var d = digits.ToString();
            if (d.Length == 0) return null;

            string international;
            if (raw.StartsWith("+", StringComparison.Ordinal)) international = d;
            else if (d.StartsWith("00", StringComparison.Ordinal)) international = d.Substring(2);
            else
            {
                var code = CallingCode(countryIso2);
                if (code == null) return null;
                international = code + d.TrimStart('0');
            }
            international = international.TrimStart('0');
            return international.Length is >= 7 and <= 15 ? international : null;
        }

        /// <summary>Prénom, nom, ville : minuscules, sans espaces ni ponctuation (lettres et chiffres seuls).</summary>
        public static string? NormalizeName(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var sb = new StringBuilder();
            foreach (var c in value.Trim().ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.Length == 0 ? null : sb.ToString();
        }

        /// <summary>Code postal : minuscules, sans espaces ni tirets.</summary>
        public static string? NormalizeZip(string? zip)
        {
            if (string.IsNullOrWhiteSpace(zip)) return null;
            var z = zip.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "");
            return z.Length == 0 ? null : z;
        }

        /// <summary>Pays : code ISO à 2 lettres en minuscules ; null sinon.</summary>
        public static string? NormalizeCountry(string? countryIso2)
        {
            if (string.IsNullOrWhiteSpace(countryIso2)) return null;
            var c = countryIso2.Trim().ToLowerInvariant();
            return c.Length == 2 && char.IsLetter(c[0]) && char.IsLetter(c[1]) ? c : null;
        }

        /// <summary>
        /// Indicatif téléphonique des pays livrés en priorité (Europe, Amérique du Nord, Japon…). Un pays absent de
        /// la liste rend null : le numéro national n'est alors pas envoyé (plutôt rien qu'un faux numéro).
        /// </summary>
        public static string? CallingCode(string? countryIso2)
        {
            switch (NormalizeCountry(countryIso2))
            {
                case "fr": return "33";
                case "mc": return "377";
                case "be": return "32";
                case "ch": return "41";
                case "lu": return "352";
                case "de": return "49";
                case "at": return "43";
                case "nl": return "31";
                case "es": return "34";
                case "pt": return "351";
                case "it": return "39";
                case "gb": return "44";
                case "ie": return "353";
                case "dk": return "45";
                case "se": return "46";
                case "no": return "47";
                case "fi": return "358";
                case "pl": return "48";
                case "us": case "ca": return "1";
                case "jp": return "81";
                default: return null;
            }
        }
    }
}
