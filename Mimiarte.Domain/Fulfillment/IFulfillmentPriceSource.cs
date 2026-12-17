using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Fulfillment
{
    /// <summary>
    /// Tarifs d'un fournisseur (fabrication + livraison vers un pays), traduits dans nos codes produits.
    /// Facultatif : un fournisseur sans grille publique se gère en saisissant les coûts dans l'admin.
    /// </summary>
    public interface IFulfillmentPriceSource
    {
        /// <summary>Nom du fournisseur (le même que IFulfillmentProvider.Name).</summary>
        string Provider { get; }

        Task<IReadOnlyList<PrintCost>> FetchCostsAsync(string countryCode, CancellationToken ct = default);
    }
}
