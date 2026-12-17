using Mimiarte.Domain.Analytics;

namespace Mimiarte.Domain.Repositories
{
    public interface IAnalyticsRepository
    {
        Task AddAsync(AnalyticsEvent analyticsEvent, CancellationToken ct = default);

        /// <summary>Chiffres de la période [from ; to] (jours à l'heure de Paris, bornes incluses).</summary>
        /// <param name="timeZone">Fuseau des heures de visite (Europe/Paris).</param>
        Task<AnalyticsReport> GetReportAsync(DateOnly from, DateOnly to, CancellationToken ct = default, string timeZone = "Europe/Paris");

        /// <summary>Totaux seuls (pour la comparaison avec la période précédente).</summary>
        Task<AnalyticsTotals> GetTotalsAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

        /// <summary>Supprime les événements antérieurs à la date donnée (UTC). Renvoie le nombre de lignes supprimées.</summary>
        Task<int> PurgeBeforeAsync(DateTime beforeUtc, CancellationToken ct = default);

        /// <summary>Sel secret du jour (créé s'il n'existe pas) ; les sels des jours passés sont effacés.</summary>
        Task<byte[]> GetOrCreateDailySaltAsync(DateOnly day, CancellationToken ct = default);
    }
}
