using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Models
{
    /// <summary>
    /// Adresse du carnet d'un client (table customer_addresses).
    /// - « livraison » : plusieurs par client (au plus <see cref="AddressRules.MaxShippingAddresses"/>), une seule favorite ;
    /// - « facturation » : une seule par client (index unique partiel), utilisée quand la case
    ///   « identique à ma livraison favorite » est décochée.
    /// </summary>
    public class CustomerAddress
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public string Kind { get; set; } = AddressKinds.Shipping;

        /// <summary>Libellé facultatif choisi par le client (« Maison », « Bureau »…).</summary>
        public string? Label { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? Company { get; set; }
        public string Line1 { get; set; } = string.Empty;
        public string? Line2 { get; set; }
        public string PostalCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;

        /// <summary>Code ISO à 2 lettres (FR, BE…).</summary>
        public string Country { get; set; } = "FR";
        public string? Phone { get; set; }

        /// <summary>Adresse de livraison favorite (une seule par client ; toujours faux pour la facturation).</summary>
        public bool IsDefault { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        public string FullName => $"{FirstName} {LastName}".Trim();
    }

    public static class AddressKinds
    {
        public const string Shipping = "livraison";
        public const string Billing = "facturation";
    }

    /// <summary>
    /// Carnet d'adresses d'un client : ses adresses de livraison (favorite en premier, puis les plus récentes),
    /// son adresse de facturation enregistrée et le choix « identique à la livraison favorite ».
    /// </summary>
    public record CustomerAddressBook(
        IReadOnlyList<CustomerAddress> Shipping,
        CustomerAddress? Billing,
        bool BillingSameAsShipping)
    {
        public CustomerAddress? DefaultShipping => Shipping.FirstOrDefault(a => a.IsDefault) ?? Shipping.FirstOrDefault();

        /// <summary>
        /// Adresse de facturation à utiliser : la livraison favorite si « identique » est coché
        /// (ou si aucune adresse de facturation n'a été saisie), sinon l'adresse de facturation enregistrée.
        /// </summary>
        public CustomerAddress? EffectiveBilling => BillingSameAsShipping || Billing == null ? DefaultShipping : Billing;
    }

    /// <summary>Résultat d'une écriture dans le carnet : le carnet à jour, ou la raison du refus.</summary>
    public record AddressBookResult(CustomerAddressBook? Book, string? Error, bool NotFound = false)
    {
        public static AddressBookResult Ok(CustomerAddressBook book) => new(book, null);
        public static AddressBookResult Invalid(string error) => new(null, error);
        public static AddressBookResult Missing(string error) => new(null, error, true);
    }

    /// <summary>
    /// Règles des adresses, partagées par l'espace client, l'admin et le paiement
    /// (le serveur reste seul juge, le navigateur ne fait que prévenir).
    /// </summary>
    public static class AddressRules
    {
        public const int MaxShippingAddresses = 10;

        /// <summary>Pays connus (même liste que le site : components/account/countries.js).</summary>
        public static readonly IReadOnlyDictionary<string, string> KnownCountries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["FR"] = "France", ["BE"] = "Belgique", ["CH"] = "Suisse", ["LU"] = "Luxembourg", ["MC"] = "Monaco",
            ["DE"] = "Allemagne", ["AT"] = "Autriche", ["ES"] = "Espagne", ["IT"] = "Italie", ["NL"] = "Pays-Bas",
            ["PT"] = "Portugal", ["IE"] = "Irlande", ["DK"] = "Danemark", ["SE"] = "Suède", ["FI"] = "Finlande",
            ["NO"] = "Norvège", ["PL"] = "Pologne", ["GR"] = "Grèce", ["GB"] = "Royaume-Uni", ["US"] = "États-Unis",
            ["CA"] = "Canada",
        };

        public static string CountryName(string? code)
            => code != null && KnownCountries.TryGetValue(code, out var name) ? name : code ?? string.Empty;

        private static readonly Regex PostalCodePattern = new(@"^[A-Za-z0-9 -]{2,20}$", RegexOptions.Compiled);
        private static readonly Regex FrenchPostalCode = new(@"^\d{5}$", RegexOptions.Compiled);
        private static readonly Regex PhonePattern = new(@"^\+?[0-9 ().-]{6,30}$", RegexOptions.Compiled);

        /// <summary>
        /// Nettoie (espaces, majuscules du pays et du code postal) et vérifie une adresse saisie.
        /// Renvoie le message d'erreur à afficher, ou null si l'adresse est valide.
        /// Obligatoires : nom, ligne 1, code postal, ville, pays (connu). Code postal à 5 chiffres en France.
        /// </summary>
        public static string? Normalize(CustomerAddress a)
        {
            a.Label = Clean(a.Label);
            a.FirstName = Clean(a.FirstName);
            a.LastName = Clean(a.LastName);
            a.Company = Clean(a.Company);
            a.Line1 = Clean(a.Line1) ?? string.Empty;
            a.Line2 = Clean(a.Line2);
            a.PostalCode = (Clean(a.PostalCode) ?? string.Empty).ToUpperInvariant();
            a.City = Clean(a.City) ?? string.Empty;
            a.Country = (Clean(a.Country) ?? string.Empty).ToUpperInvariant();
            a.Phone = Clean(a.Phone);

            if (a.Label?.Length > 40) return "Le libellé est trop long (40 caractères au plus).";
            if (string.IsNullOrEmpty(a.LastName)) return "Indiquez le nom du destinataire.";
            if (a.LastName.Length > 100 || a.FirstName?.Length > 100) return "Le prénom ou le nom est trop long.";
            if (a.Company?.Length > 100) return "Le nom de la société est trop long.";
            if (a.Line1.Length == 0) return "Indiquez l’adresse (numéro et rue).";
            if (a.Line1.Length > 200) return "L’adresse est trop longue.";
            if (a.Line2?.Length > 200) return "Le complément d’adresse est trop long.";
            if (a.PostalCode.Length == 0) return "Indiquez le code postal.";
            if (!PostalCodePattern.IsMatch(a.PostalCode)) return "Le code postal n’est pas valide.";
            if (a.City.Length == 0) return "Indiquez la ville.";
            if (a.City.Length > 100) return "Le nom de la ville est trop long.";
            if (a.Country.Length == 0) return "Choisissez le pays.";
            if (!KnownCountries.ContainsKey(a.Country)) return "Ce pays n’est pas proposé.";
            if (a.Country == "FR" && !FrenchPostalCode.IsMatch(a.PostalCode)) return "Code postal invalide (5 chiffres en France).";
            if (a.Phone != null && !PhonePattern.IsMatch(a.Phone)) return "Le numéro de téléphone n’est pas valide.";
            return null;
        }

        /// <summary>Vérifie un téléphone facultatif (fiche contact). Null si valide ou vide.</summary>
        public static string? CheckPhone(string? phone)
            => string.IsNullOrWhiteSpace(phone) || PhonePattern.IsMatch(phone.Trim()) ? null : "Le numéro de téléphone n’est pas valide.";

        /// <summary>
        /// Favorite après la suppression de la favorite : la plus récente des adresses restantes (null s'il n'en reste pas).
        /// </summary>
        public static CustomerAddress? NextDefault(IEnumerable<CustomerAddress> remaining)
            => remaining.Where(a => a.Kind == AddressKinds.Shipping)
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
                .FirstOrDefault();

        /// <summary>Ordre d'affichage du carnet : favorite d'abord, puis les plus récentes.</summary>
        public static IReadOnlyList<CustomerAddress> DisplayOrder(IEnumerable<CustomerAddress> shipping)
            => shipping.OrderByDescending(a => a.IsDefault).ThenByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).ToList();

        /// <summary>Résumé lisible sur une ligne (journal d'audit, e-mails).</summary>
        public static string OneLine(CustomerAddress a)
            => string.Join(", ", new[] { a.FullName, a.Company, a.Line1, a.Line2, $"{a.PostalCode} {a.City}".Trim(), CountryName(a.Country) }
                .Where(s => !string.IsNullOrWhiteSpace(s)));

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
