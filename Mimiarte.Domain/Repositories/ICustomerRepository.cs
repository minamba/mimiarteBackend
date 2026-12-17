using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Repositories
{
    public interface ICustomerRepository
    {
        /// <summary>
        /// Fiche du client connecté : créée au premier appel (avec le consentement donné à l'inscription),
        /// puis tenue à jour avec l'e-mail et sa confirmation venant du jeton.
        /// </summary>
        Task<Customer> SyncAsync(CustomerIdentity identity);

        /// <summary>Met à jour prénom, nom et téléphone (les adresses ont leur carnet). Null si la fiche n'existe pas.</summary>
        Task<Customer?> UpdateProfileAsync(string userId, Customer profile);

        /// <summary>Admin : prénom, nom et téléphone d'une fiche, par son id. Null si introuvable.</summary>
        Task<Customer?> UpdateContactAsync(int customerId, string? firstName, string? lastName, string? phone);

        /// <summary>Change le consentement aux offres et l'inscrit au journal (rien si la valeur ne change pas).</summary>
        Task<Customer?> SetOffersEmailAsync(string userId, bool offersEmail, string source);

        /// <summary>
        /// Achat payé (« soft opt-in », art. L.34-5 CPCE) : sans refus au paiement, le client est inscrit aux offres
        /// SAUF s'il s'en est déjà désinscrit une fois (sa décision est respectée) ; avec refus, il est désinscrit.
        /// Journalisé avec la source « achat ». Renvoie true si le consentement a changé.
        /// </summary>
        Task<bool> ApplyPurchaseConsentAsync(string userId, bool refused);

        /// <summary>Même chose par l'id de la fiche (admin, source « admin »).</summary>
        Task<Customer?> SetOffersEmailByIdAsync(int customerId, bool offersEmail, string source);

        // ------------------------------------------------------------ carnet d'adresses

        /// <summary>Carnet du client (livraison favorite en premier). Null si la fiche n'existe pas.</summary>
        Task<CustomerAddressBook?> GetAddressBookAsync(int customerId);

        /// <summary>Une adresse de livraison du client, uniquement si elle lui appartient (sinon null).</summary>
        Task<CustomerAddress?> GetShippingAddressAsync(int customerId, int addressId);

        /// <summary>Ajoute une adresse de livraison (favorite si demandé ou si c'est la première ; limite MaxShippingAddresses).</summary>
        Task<AddressBookResult> AddShippingAddressAsync(int customerId, CustomerAddress address, bool makeDefault);

        /// <summary>Modifie une adresse de livraison du client (et la rend favorite si demandé).</summary>
        Task<AddressBookResult> UpdateShippingAddressAsync(int customerId, int addressId, CustomerAddress address, bool makeDefault);

        /// <summary>Supprime une adresse de livraison ; si c'était la favorite, la plus récente des restantes le devient.</summary>
        Task<AddressBookResult> DeleteShippingAddressAsync(int customerId, int addressId);

        /// <summary>Choisit l'adresse de livraison favorite (une seule par client).</summary>
        Task<AddressBookResult> SetDefaultShippingAddressAsync(int customerId, int addressId);

        /// <summary>
        /// Adresse de facturation : <paramref name="billing"/> (null : garder celle enregistrée) et
        /// « identique à la livraison favorite ».
        /// </summary>
        Task<AddressBookResult> SetBillingAddressAsync(int customerId, CustomerAddress? billing, bool sameAsShipping);

        /// <summary>Admin : recherche (nom, e-mail, ville, téléphone), filtre newsletter, tri et pagination.</summary>
        Task<CustomerPage> SearchAsync(CustomerSearch search);

        /// <summary>Admin : fiche complète avec le journal des consentements. Null si introuvable.</summary>
        Task<CustomerDetail?> GetDetailAsync(int id);
    }
}
