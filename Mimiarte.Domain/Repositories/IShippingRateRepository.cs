using Mimiarte.Domain.Orders;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>Tarifs de livraison par pays et palier, historique et chargements Printumo (migration AddShippingRates).</summary>
    public interface IShippingRateRepository
    {
        Task<IReadOnlyList<ShippingRate>> GetAllAsync(CancellationToken ct = default);
        /// <summary>Remplace les lignes données (ajout ou mise à jour) et ajoute l'historique, en une seule transaction.</summary>
        Task SaveAsync(IReadOnlyList<ShippingRate> rates, IReadOnlyList<ShippingRateChange> changes, CancellationToken ct = default);
        Task<IReadOnlyList<ShippingRateChange>> ListChangesAsync(int max, CancellationToken ct = default);
        Task<ShippingImportRun> AddImportAsync(ShippingImportRun run, CancellationToken ct = default);
        Task<ShippingImportRun?> GetImportAsync(int id, CancellationToken ct = default);
        Task UpdateImportAsync(ShippingImportRun run, CancellationToken ct = default);
        Task<IReadOnlyList<ShippingImportRun>> ListImportsAsync(int max, CancellationToken ct = default);
    }
}
