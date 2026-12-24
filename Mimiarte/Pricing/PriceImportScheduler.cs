using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Pricing
{
    /// <summary>
    /// Mise à jour automatique de la grille de coûts du fournisseur :
    /// - au démarrage, si la grille est vide ;
    /// - puis chaque semaine, au jour et à l'heure de « Pricing:ImportDay » / « ImportHour » (heure de « TimeZone »).
    /// Chaque import est inscrit au journal (visible dans l'admin, page Tarifs). Le bouton de l'admin reste disponible.
    /// </summary>
    public class PriceImportScheduler : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IOptionsMonitor<PricingOptions> _options;
        private readonly ILogger<PriceImportScheduler> _logger;

        public PriceImportScheduler(IServiceScopeFactory scopes, IOptionsMonitor<PricingOptions> options, ILogger<PriceImportScheduler> logger)
        {
            _scopes = scopes;
            _options = options;
            _logger = logger;
        }

        /// <summary>Prochain import automatique prévu (UTC), affiché dans l'admin.</summary>
        public DateTime? NextRunUtc { get; private set; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                await RunAsync(PriceImportTriggers.Startup, onlyIfEmpty: true, stoppingToken);

                while (!stoppingToken.IsCancellationRequested)
                {
                    NextRunUtc = NextOccurrenceUtc(DateTime.UtcNow, _options.CurrentValue);
                    _logger.LogInformation("Prochaine mise à jour des tarifs : {Next:u}.", NextRunUtc);
                    // Attente par paliers d'une heure : un changement de réglage est pris en compte rapidement.
                    while (DateTime.UtcNow < NextRunUtc && !stoppingToken.IsCancellationRequested)
                    {
                        var wait = NextRunUtc.Value - DateTime.UtcNow;
                        await Task.Delay(wait > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : wait, stoppingToken);
                        var recomputed = NextOccurrenceUtc(DateTime.UtcNow, _options.CurrentValue);
                        if (recomputed < NextRunUtc) NextRunUtc = recomputed;
                    }
                    await RunAsync(PriceImportTriggers.Scheduled, onlyIfEmpty: false, stoppingToken);
                }
            }
            catch (OperationCanceledException) { /* arrêt de l'application */ }
        }

        private async Task RunAsync(string trigger, bool onlyIfEmpty, CancellationToken ct)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var sp = scope.ServiceProvider;
                var provider = sp.GetRequiredService<IOptionsSnapshot<FulfillmentOptions>>().Value.Provider;
                var pricing = sp.GetRequiredService<IPricingService>();
                if (onlyIfEmpty && (await pricing.GetCostsAsync(provider)).Count > 0) return;

                var source = sp.GetServices<IFulfillmentPriceSource>().FirstOrDefault(s => s.Provider == provider);
                if (source == null)
                {
                    _logger.LogInformation("Le fournisseur {Provider} ne publie pas de grille : pas de mise à jour automatique.", provider);
                    return;
                }
                var result = await pricing.ImportAsync(source, _options.CurrentValue.Country, trigger, ct);
                if (result.Success)
                {
                    _logger.LogInformation("Tarifs {Provider} mis à jour ({Trigger}) : {Added} ajoutés, {Updated} modifiés.", provider, trigger, result.Added, result.Updated);
                    await sp.GetRequiredService<Services.Pricing.PriceLadderCostSync>().AfterImportAsync(ct);
                }
                else
                    _logger.LogWarning("Mise à jour des tarifs {Provider} échouée ({Trigger}) : {Message}", provider, trigger, result.Message);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur pendant la mise à jour automatique des tarifs.");
            }
        }

        /// <summary>Prochaine occurrence (UTC) du créneau hebdomadaire, strictement après « nowUtc ».</summary>
        public static DateTime NextOccurrenceUtc(DateTime nowUtc, PricingOptions o)
        {
            var tz = FindTimeZone(o.TimeZone);
            var local = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz);
            var hour = Math.Clamp(o.ImportHour, 0, 23);
            var days = ((int)o.ImportDay - (int)local.DayOfWeek + 7) % 7;
            var candidate = local.Date.AddDays(days).AddHours(hour);
            if (candidate <= local) candidate = candidate.AddDays(7);
            // Heure inexistante (passage à l'heure d'été) : une heure plus tard.
            if (tz.IsInvalidTime(candidate)) candidate = candidate.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(candidate, DateTimeKind.Unspecified), tz);
        }

        private static TimeZoneInfo FindTimeZone(string id)
        {
            foreach (var candidate in new[] { id, "Europe/Paris", "Romance Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(candidate); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            return TimeZoneInfo.Utc;
        }
    }
}
