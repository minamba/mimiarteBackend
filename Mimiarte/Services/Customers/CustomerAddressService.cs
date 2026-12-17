using Microsoft.Extensions.Options;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Services.Customers
{
    /// <summary>
    /// Carnet d'adresses d'un client, partagé par l'espace client (ses adresses uniquement, l'id vient du jeton)
    /// et l'admin (droit « clients »). Valide chaque adresse (AddressRules) avant d'écrire.
    /// Une adresse hors des pays de livraison peut être enregistrée : c'est le paiement qui la refuse.
    /// </summary>
    public class CustomerAddressService
    {
        private readonly ICustomerRepository _customers;
        private readonly IOptionsSnapshot<OrderOptions> _orders;

        public CustomerAddressService(ICustomerRepository customers, IOptionsSnapshot<OrderOptions> orders)
        {
            _customers = customers;
            _orders = orders;
        }

        /// <summary>Pays où l'on livre (Orders:ShippingCountries), pour signaler les adresses hors zone.</summary>
        public IReadOnlyList<string> ShippingCountries
            => _orders.Value.ShippingCountries.Select(c => c.Trim().ToUpperInvariant()).ToList();

        public async Task<OperationResult<CustomerAddressBook>> GetAsync(int customerId)
        {
            var book = await _customers.GetAddressBookAsync(customerId);
            return book == null
                ? OperationResult<CustomerAddressBook>.NotFound("Client introuvable.")
                : OperationResult<CustomerAddressBook>.Ok(book);
        }

        public async Task<OperationResult<CustomerAddressBook>> AddShippingAsync(int customerId, AddressRequest? request)
        {
            if (request == null) return OperationResult<CustomerAddressBook>.Invalid("Adresse manquante.");
            var address = request.ToModel(AddressKinds.Shipping);
            var error = AddressRules.Normalize(address);
            if (error != null) return OperationResult<CustomerAddressBook>.Invalid(error);
            return From(await _customers.AddShippingAddressAsync(customerId, address, request.IsDefault));
        }

        public async Task<OperationResult<CustomerAddressBook>> UpdateShippingAsync(int customerId, int addressId, AddressRequest? request)
        {
            if (request == null) return OperationResult<CustomerAddressBook>.Invalid("Adresse manquante.");
            var address = request.ToModel(AddressKinds.Shipping);
            var error = AddressRules.Normalize(address);
            if (error != null) return OperationResult<CustomerAddressBook>.Invalid(error);
            return From(await _customers.UpdateShippingAddressAsync(customerId, addressId, address, request.IsDefault));
        }

        public async Task<OperationResult<CustomerAddressBook>> DeleteShippingAsync(int customerId, int addressId)
            => From(await _customers.DeleteShippingAddressAsync(customerId, addressId));

        public async Task<OperationResult<CustomerAddressBook>> SetFavoriteAsync(int customerId, int addressId)
            => From(await _customers.SetDefaultShippingAddressAsync(customerId, addressId));

        public async Task<OperationResult<CustomerAddressBook>> SetBillingAsync(int customerId, BillingAddressRequest? request)
        {
            if (request == null) return OperationResult<CustomerAddressBook>.Invalid("Adresse de facturation manquante.");
            CustomerAddress? billing = null;
            // L'adresse saisie est enregistrée même si « identique » est coché (elle resservira si la case est décochée).
            if (request.Address != null && !(request.SameAsShipping && IsBlank(request.Address)))
            {
                billing = request.Address.ToModel(AddressKinds.Billing);
                var error = AddressRules.Normalize(billing);
                if (error != null) return OperationResult<CustomerAddressBook>.Invalid(error);
            }
            return From(await _customers.SetBillingAddressAsync(customerId, billing, request.SameAsShipping));
        }

        private static bool IsBlank(AddressRequest r)
            => string.IsNullOrWhiteSpace(r.Line1) && string.IsNullOrWhiteSpace(r.PostalCode) && string.IsNullOrWhiteSpace(r.City);

        private static OperationResult<CustomerAddressBook> From(AddressBookResult result)
        {
            if (result.Book != null) return OperationResult<CustomerAddressBook>.Ok(result.Book);
            return result.NotFound
                ? OperationResult<CustomerAddressBook>.NotFound(result.Error ?? "Introuvable.")
                : OperationResult<CustomerAddressBook>.Invalid(result.Error ?? "Adresse refusée.");
        }
    }
}
