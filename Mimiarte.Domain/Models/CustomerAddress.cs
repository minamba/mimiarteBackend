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
            ["CA"] = "Canada", ["AU"] = "Australie", ["BG"] = "Bulgarie", ["CY"] = "Chypre", ["CZ"] = "Tchéquie",
            ["EE"] = "Estonie", ["HR"] = "Croatie", ["HU"] = "Hongrie", ["LT"] = "Lituanie", ["LV"] = "Lettonie",
            ["RO"] = "Roumanie", ["SI"] = "Slovénie", ["SK"] = "Slovaquie",
            // Lot « livraison monde » (24/12/2026) : Malte (UE, B013) et les 21 pays des grilles Printumo.
            ["MT"] = "Malte", ["AD"] = "Andorre", ["AE"] = "Émirats arabes unis", ["BH"] = "Bahreïn", ["GI"] = "Gibraltar",
            ["HK"] = "Hong Kong", ["IL"] = "Israël", ["IM"] = "Île de Man", ["IS"] = "Islande", ["KR"] = "Corée du Sud",
            ["KW"] = "Koweït", ["LI"] = "Liechtenstein", ["ME"] = "Monténégro", ["MY"] = "Malaisie", ["NZ"] = "Nouvelle-Zélande",
            ["OM"] = "Oman", ["QA"] = "Qatar", ["SA"] = "Arabie saoudite", ["SG"] = "Singapour", ["SM"] = "Saint-Marin",
            ["TH"] = "Thaïlande", ["TR"] = "Turquie",
        };

        /// <summary>
        /// Format du code postal par pays livré (le transporteur le demande ; Printumo l'exige). Pays absent : règle générale.
        /// Les espaces et tirets usuels sont acceptés tels que le client les tape.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, (Regex Pattern, string Example)> PostalFormats = new Dictionary<string, (Regex, string)>
        {
            ["FR"] = (new(@"^\d{5}$"), "5 chiffres en France"),
            ["MC"] = (new(@"^980\d{2}$"), "980 suivi de 2 chiffres à Monaco"),
            ["DE"] = (new(@"^\d{5}$"), "5 chiffres, ex. 10115"),
            ["ES"] = (new(@"^\d{5}$"), "5 chiffres, ex. 28001"),
            ["IT"] = (new(@"^\d{5}$"), "5 chiffres, ex. 00118"),
            ["FI"] = (new(@"^\d{5}$"), "5 chiffres, ex. 00100"),
            ["EE"] = (new(@"^\d{5}$"), "5 chiffres, ex. 10111"),
            ["HR"] = (new(@"^\d{5}$"), "5 chiffres, ex. 10000"),
            ["BE"] = (new(@"^\d{4}$"), "4 chiffres, ex. 1050"),
            ["LU"] = (new(@"^(L-?)?\d{4}$"), "4 chiffres, ex. 1150"),
            ["AT"] = (new(@"^\d{4}$"), "4 chiffres, ex. 1010"),
            ["CH"] = (new(@"^\d{4}$"), "4 chiffres, ex. 8001"),
            ["DK"] = (new(@"^\d{4}$"), "4 chiffres, ex. 1050"),
            ["NO"] = (new(@"^\d{4}$"), "4 chiffres, ex. 0150"),
            ["BG"] = (new(@"^\d{4}$"), "4 chiffres, ex. 1000"),
            ["CY"] = (new(@"^\d{4}$"), "4 chiffres, ex. 1010"),
            ["HU"] = (new(@"^\d{4}$"), "4 chiffres, ex. 1051"),
            ["SI"] = (new(@"^\d{4}$"), "4 chiffres, ex. 1000"),
            ["AU"] = (new(@"^\d{4}$"), "4 chiffres, ex. 2000"),
            ["NL"] = (new(@"^\d{4} ?[A-Z]{2}$"), "4 chiffres et 2 lettres, ex. 1012 AB"),
            ["PL"] = (new(@"^\d{2}-?\d{3}$"), "ex. 00-950"),
            ["PT"] = (new(@"^\d{4}-?\d{3}$"), "ex. 1100-148"),
            ["SE"] = (new(@"^\d{3} ?\d{2}$"), "5 chiffres, ex. 114 55"),
            ["CZ"] = (new(@"^\d{3} ?\d{2}$"), "5 chiffres, ex. 110 00"),
            ["SK"] = (new(@"^\d{3} ?\d{2}$"), "5 chiffres, ex. 811 01"),
            ["GR"] = (new(@"^\d{3} ?\d{2}$"), "5 chiffres, ex. 105 57"),
            ["RO"] = (new(@"^\d{6}$"), "6 chiffres, ex. 010011"),
            ["LT"] = (new(@"^(LT-?)?\d{5}$"), "5 chiffres, ex. 01100"),
            ["LV"] = (new(@"^(LV-?)?\d{4}$"), "4 chiffres, ex. LV-1050"),
            ["IE"] = (new(@"^[A-Z]\d[0-9W] ?[A-Z0-9]{4}$"), "Eircode, ex. D02 X285"),
            ["GB"] = (new(@"^[A-Z]{1,2}\d[A-Z\d]? ?\d[A-Z]{2}$"), "ex. SW1A 1AA"),
            ["US"] = (new(@"^\d{5}(-\d{4})?$"), "ZIP à 5 chiffres, ex. 10001"),
            ["CA"] = (new(@"^[A-Z]\d[A-Z] ?\d[A-Z]\d$"), "ex. H2X 1Y4"),
            // Lot « livraison monde » (24/12/2026). AE, HK, QA : pas de code postal dans ces pays, règle générale.
            ["MT"] = (new(@"^[A-Z]{3} ?\d{4}$"), "3 lettres et 4 chiffres, ex. VLT 1117"),
            ["AD"] = (new(@"^(AD)?\d{3}$"), "ex. AD500"),
            ["GI"] = (new(@"^GX11 ?1AA$"), "GX11 1AA"),
            ["IM"] = (new(@"^IM\d{1,2} ?\d[A-Z]{2}$"), "ex. IM1 1AA"),
            ["IS"] = (new(@"^\d{3}$"), "3 chiffres, ex. 101"),
            ["LI"] = (new(@"^94(8[5-9]|9[0-8])$"), "4 chiffres, ex. 9490"),
            ["ME"] = (new(@"^\d{5}$"), "5 chiffres, ex. 81000"),
            ["SM"] = (new(@"^4789\d$"), "47890 à 47899"),
            ["NZ"] = (new(@"^\d{4}$"), "4 chiffres, ex. 6011"),
            ["TR"] = (new(@"^\d{5}$"), "5 chiffres, ex. 34000"),
            ["IL"] = (new(@"^\d{7}$"), "7 chiffres, ex. 6100000"),
            ["KR"] = (new(@"^\d{5}$"), "5 chiffres, ex. 03187"),
            ["MY"] = (new(@"^\d{5}$"), "5 chiffres, ex. 50450"),
            ["SG"] = (new(@"^\d{6}$"), "6 chiffres, ex. 018956"),
            ["TH"] = (new(@"^\d{5}$"), "5 chiffres, ex. 10200"),
            ["SA"] = (new(@"^\d{5}(-?\d{4})?$"), "5 chiffres, ex. 11564"),
            ["KW"] = (new(@"^\d{5}$"), "5 chiffres, ex. 13001"),
            ["OM"] = (new(@"^\d{3}$"), "3 chiffres, ex. 112"),
            ["BH"] = (new(@"^\d{3,4}$"), "3 ou 4 chiffres, ex. 317"),
        };

        /// <summary>Message d'erreur si le code postal (déjà en majuscules) ne suit pas le format du pays, sinon null.</summary>
        public static string? CheckPostalCode(string country, string postalCode)
            => PostalFormats.TryGetValue(country, out var f) && !f.Pattern.IsMatch(postalCode) ? $"Code postal invalide ({f.Example})." : null;

        public static string CountryName(string? code)
            => code != null && KnownCountries.TryGetValue(code, out var name) ? name : code ?? string.Empty;

        private static readonly Regex PostalCodePattern = new(@"^[A-Za-z0-9 -]{2,20}$", RegexOptions.Compiled);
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
            if (CheckPostalCode(a.Country, a.PostalCode) is { } postalError) return postalError;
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
