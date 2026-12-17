using Mimiarte.Domain.Models;

namespace Mimiarte.Api.ViewModels
{
    /// <summary>Ce que l'API montre d'une adresse et d'un carnet (espace client et admin : mêmes champs).</summary>
    public static class AddressViews
    {
        public static object? Address(CustomerAddress? a) => a == null ? null : new
        {
            id = a.Id,
            kind = a.Kind,
            label = a.Label,
            firstName = a.FirstName,
            lastName = a.LastName,
            company = a.Company,
            line1 = a.Line1,
            line2 = a.Line2,
            postalCode = a.PostalCode,
            city = a.City,
            country = a.Country,
            phone = a.Phone,
            isDefault = a.IsDefault,
            createdAt = a.CreatedAt,
            updatedAt = a.UpdatedAt,
        };

        /// <summary>
        /// Carnet : livraison (favorite en premier), facturation enregistrée, choix « identique »,
        /// facturation effective (celle qui partira sur la commande), limite du carnet et pays où l'on livre
        /// (une adresse hors zone reste enregistrable, le paiement la refuse).
        /// </summary>
        public static object Book(CustomerAddressBook book, IReadOnlyList<string> shippingCountries) => new
        {
            shipping = book.Shipping.Select(Address).ToList(),
            billing = Address(book.Billing),
            billingSameAsShipping = book.BillingSameAsShipping,
            effectiveBilling = Address(book.EffectiveBilling),
            maxShipping = AddressRules.MaxShippingAddresses,
            shippingCountries,
        };
    }
}
