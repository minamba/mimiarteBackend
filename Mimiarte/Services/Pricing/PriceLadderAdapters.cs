using Microsoft.Extensions.Options;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Services.Notifications;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;
using Mimiarte.Telegram;

namespace Mimiarte.Api.Services.Pricing
{
    /// <summary>Réglages de marge (section « Pricing ») : R064 50 % au moins, R065 35 % au moins pour les toiles d'au moins
    /// 4 600 cm² (seuil réglable par « Pricing:LargeCanvasMinAreaCm2 », jamais sous 4 600).</summary>
    public static class PriceLadderFees
    {
        /// <summary>Contrôle du DÉMARRAGE (<see cref="PricingOptionsSetup.AddPricingOptions"/>) : un réglage hors règle empêche l'API de démarrer.</summary>
        public static bool IsValid(PricingOptions o) => o.ToMarginFees().Problems().Count == 0;

        /// <summary>Frais et tranches de marge à partir des réglages du site (admin Tarifs pour la franchise et les cotisations).</summary>
        public static MarginFees From(PricingOptions o) => o.ToMarginFees().Checked();
    }

    /// <summary>Coût payé du jour d'une ligne : (production + port) HT de la table PrintCost du fournisseur actif, × 1,20 en franchise.</summary>
    public class PriceLadderCosts : IPriceLadderCosts
    {
        private readonly IPricingService _pricing;
        private readonly IOptionsSnapshot<FulfillmentOptions> _fulfillment;
        private readonly PricingSettingsProvider _settings;

        public PriceLadderCosts(IPricingService pricing, IOptionsSnapshot<FulfillmentOptions> fulfillment, PricingSettingsProvider settings)
        {
            _pricing = pricing; _fulfillment = fulfillment; _settings = settings;
        }

        public async Task<Func<PriceLadderEntry, decimal?>> PaidCostsAsync(CancellationToken ct = default)
        {
            var costs = await _pricing.GetCostsAsync(_fulfillment.Value.Provider);
            var (options, _, _) = await _settings.GetAsync();
            var fees = PriceLadderFees.From(options);
            return e =>
            {
                var framed = e.Finish != PriceLadderFinishes.CanvasBare;   // papier encadré, toile cadre flottant
                var c = costs.FirstOrDefault(x => string.Equals(x.Support, e.Support, StringComparison.OrdinalIgnoreCase)
                                               && string.Equals(x.Size, e.Size, StringComparison.OrdinalIgnoreCase) && x.Framed == framed);
                return c == null ? null : MarginFloor.PaidCost((c.CostCents + c.ShippingCents) / 100m, fees);
            };
        }
    }

    /// <summary>Alerte à Min's : canal Telegram « Alerts » du site (mécanisme existant) ; un échec d'envoi est journalisé, jamais bloquant.
    /// La même information reste lisible dans l'admin (Tarifs > Échelle > Historique, motifs cout-plancher / cout-ordre).</summary>
    public class PriceLadderAlerts : IPriceLadderAlerts
    {
        private readonly TeamNotifications? _notify;
        private readonly ILogger<PriceLadderAlerts> _logger;

        public PriceLadderAlerts(ILogger<PriceLadderAlerts> logger, TeamNotifications? notify = null) { _logger = logger; _notify = notify; }

        public Task SendAsync(string text, CancellationToken ct = default)
        {
            try
            {
                _notify?.Send(TelegramChannels.Alerts, Tg.E(text + "\n" + _notify.AdminUrl("/admin/pricing")),
                              dedupKey: $"echelle|{text.GetHashCode()}");
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Message Telegram « Alerts » de la grille de prix non envoyé."); }
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Après CHAQUE import de coûts appliqué (lundi, démarrage, bouton « Mettre à jour maintenant ») : relève la grille au
    /// plancher de marge et le prix pratiqué (prix barré légal). Un échec est journalisé, il ne casse jamais l'import.
    /// </summary>
    public class PriceLadderCostSync
    {
        public const string Actor = "import-printumo";

        private readonly PriceLadderService _service;
        private readonly Promotions.IPriceHistoryRecorder _recorder;
        private readonly ILogger<PriceLadderCostSync> _logger;

        public PriceLadderCostSync(PriceLadderService service, Promotions.IPriceHistoryRecorder recorder, ILogger<PriceLadderCostSync> logger)
        {
            _service = service; _recorder = recorder; _logger = logger;
        }

        public async Task AfterImportAsync(CancellationToken ct = default)
        {
            try
            {
                var raises = await _service.ApplyCostChangesAsync(Actor, ct);
                if (raises.Count == 0) return;
                _logger.LogInformation("Grille de prix : {Count} prix relevés au plancher de marge après l'import des coûts.", raises.Count);
                await _recorder.RecordNowAsync(ct);
            }
            catch (Exception ex) { _logger.LogError(ex, "Grille de prix : mise à jour après l'import des coûts impossible."); }
        }
    }
}
