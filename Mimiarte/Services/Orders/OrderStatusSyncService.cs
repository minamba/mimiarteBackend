using Microsoft.Extensions.Options;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>
    /// Relecture périodique (toutes les heures par défaut, Orders:SyncIntervalMinutes) de l'état des commandes
    /// en fabrication chez leur fournisseur. Les notifications de Printumo sont envoyées une seule fois, sans nouvel
    /// essai (et pas du tout en sandbox) : cette tâche rattrape celles qui sont perdues.
    /// </summary>
    public class OrderStatusSyncService : BackgroundService
    {
        private const int BatchSize = 50;

        private readonly IServiceScopeFactory _scopes;
        private readonly IOptionsMonitor<OrderOptions> _options;
        private readonly ILogger<OrderStatusSyncService> _logger;

        public OrderStatusSyncService(IServiceScopeFactory scopes, IOptionsMonitor<OrderOptions> options, ILogger<OrderStatusSyncService> logger)
        {
            _scopes = scopes;
            _options = options;
            _logger = logger;
        }

        private TimeSpan Interval => TimeSpan.FromMinutes(Math.Max(5, _options.CurrentValue.SyncIntervalMinutes));

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);   // laisse l'application démarrer
                while (!stoppingToken.IsCancellationRequested)
                {
                    await RunOnceAsync(stoppingToken);
                    await Task.Delay(Interval, stoppingToken);
                }
            }
            catch (OperationCanceledException) { /* arrêt de l'application */ }
        }

        /// <summary>Un passage : relit les commandes qui ne l'ont pas été depuis un intervalle. Renvoie le nombre de changements.</summary>
        public async Task<int> RunOnceAsync(CancellationToken ct = default)
        {
            var changed = 0;
            try
            {
                using var scope = _scopes.CreateScope();
                var orders = scope.ServiceProvider.GetRequiredService<IOrderRepository>();
                var workflow = scope.ServiceProvider.GetRequiredService<OrderWorkflow>();
                var due = await orders.ListToSyncAsync(DateTime.UtcNow - Interval + TimeSpan.FromMinutes(1), BatchSize);
                foreach (var order in due)
                {
                    if (ct.IsCancellationRequested) break;
                    var before = order.Status;
                    var result = await workflow.SyncAsync(order, OrderAuthors.Provider);
                    if (result.Value?.Status != before) changed++;
                    if (result.Status != Utils.OperationStatus.Success)
                        _logger.LogInformation("Relecture de {Number} : {Message}", order.Number, result.Message);
                }
                if (due.Count > 0) _logger.LogInformation("Suivi fabricant : {Count} commande(s) relue(s), {Changed} changement(s) d'étape.", due.Count, changed);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Relecture des commandes chez le fabricant en échec.");
            }
            return changed;
        }
    }
}
