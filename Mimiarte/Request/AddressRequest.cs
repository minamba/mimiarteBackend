using Mimiarte.Domain.Models;

namespace Mimiarte.Api.Request
{
    /// <summary>
    /// Une adresse saisie (carnet du client, fiche admin, paiement). La validation est faite par
    /// <see cref="AddressRules.Normalize"/> (messages en français, mêmes règles partout).
    /// </summary>
    public class AddressRequest
    {
        public string? Label { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? Company { get; set; }
        public string? Line1 { get; set; }
        public string? Line2 { get; set; }
        public string? PostalCode { get; set; }
        public string? City { get; set; }
        public string? Country { get; set; }
        public string? Phone { get; set; }

        /// <summary>Livraison : en faire l'adresse favorite.</summary>
        public bool IsDefault { get; set; }

        public CustomerAddress ToModel(string kind = AddressKinds.Shipping) => new()
        {
            Kind = kind,
            Label = Label,
            FirstName = FirstName,
            LastName = LastName,
            Company = Company,
            Line1 = Line1 ?? string.Empty,
            Line2 = Line2,
            PostalCode = PostalCode ?? string.Empty,
            City = City ?? string.Empty,
            Country = Country ?? string.Empty,
            Phone = Phone,
        };
    }

    /// <summary>Adresse de facturation : « identique à la livraison favorite », ou l'adresse saisie.</summary>
    public class BillingAddressRequest
    {
        public bool SameAsShipping { get; set; } = true;

        /// <summary>Obligatoire si SameAsShipping est faux et qu'aucune adresse de facturation n'est enregistrée.</summary>
        public AddressRequest? Address { get; set; }
    }

    /// <summary>Admin · carte « Contact » : prénom, nom, téléphone (l'e-mail se change sur le compte, serveur d'identité).</summary>
    public class CustomerContactRequest
    {
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? Phone { get; set; }
    }

    /// <summary>Admin · carte « E-mails d'offres » : inscrire ou désinscrire, à la demande du client.</summary>
    public class CustomerOffersRequest
    {
        public bool? OffersEmail { get; set; }
    }
}
