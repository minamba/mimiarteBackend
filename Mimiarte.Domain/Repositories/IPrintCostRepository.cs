using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Repositories
{
    public interface IPrintCostRepository
    {
        Task<IReadOnlyList<PrintCost>> GetAsync(string provider);

        /// <summary>
        /// Enregistre une grille importée : ajoute les nouvelles lignes, met à jour fabrication et livraison
        /// des existantes en GARDANT le supplément passe-partout saisi à la main. Retourne (ajoutées, mises à jour).
        /// </summary>
        Task<(int Added, int Updated)> UpsertImportedAsync(string provider, IReadOnlyList<PrintCost> costs);

        /// <summary>Modification manuelle d'une ligne (admin). Null si introuvable.</summary>
        Task<PrintCost?> UpdateAsync(int id, int costCents, int shippingCents, int matCents);

        /// <summary>Ajoute une entrée au journal des imports.</summary>
        Task<PriceImport> AddImportAsync(PriceImport import);

        /// <summary>Derniers imports d'un fournisseur, du plus récent au plus ancien.</summary>
        Task<IReadOnlyList<PriceImport>> GetImportsAsync(string provider, int count);
    }
}
