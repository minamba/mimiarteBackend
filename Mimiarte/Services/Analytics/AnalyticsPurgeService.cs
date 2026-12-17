using Microsoft.Extensions.Options;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Services.Analytics
{
    /// <summary>
    /// Purge automatique de la fréquentation : les mesures de plus de 25 mois (« Analytics:RetentionMonths »)
    /// sont supprimées, comme le demande la CNIL. Une passe peu après le démarrage, puis une par jour.
    /// </summary>
    public class AnalyticsPurgeService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IOptionsMonitor<AnalyticsOptions> _options;
        private readonly ILogger<AnalyticsPurgeService> _logger;

        public AnalyticsPurgeService(IServiceScopeFactory scopes, IOptionsMonitor<AnalyticsOptions> options, ILogger<AnalyticsPurgeService> logger)
        {
            _scopes = scopes;
            _options = options;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    await PurgeAsync(stoppingToken);
                    await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
                }
            }
            catch (OperationCanceledException) { /* arrêt de l'application */ }
        }

        private async Task PurgeAsync(CancellationToken ct)
        {
            try
            {
                var months = Math.Clamp(_options.CurrentValue.RetentionMonths, 1, 25);
                using var scope = _scopes.CreateScope();
                var repo = scope.ServiceProvider.GetRequiredService<IAnalyticsRepository>();
                var deleted = await repo.PurgeBeforeAsync(DateTime.UtcNow.AddMonths(-months), ct);
                if (deleted > 0)
                    _logger.LogInformation("Fréquentation : {Count} mesures de plus de {Months} mois supprimées.", deleted, months);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Fréquentation : purge impossible, nouvel essai demain.");
            }
        }
    }
}
