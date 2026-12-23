using System.Text.Json;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Services.Notifications;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Telegram;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>Section « Orders:ShippingRates » : sources des grilles de port Printumo et mise à jour hebdomadaire.</summary>
    public class ShippingRateOptions
    {
        public const string Section = "Orders:ShippingRates";

        /// <summary>Mise à jour automatique hebdomadaire (lundi 06:00, heure de Paris, par défaut).</summary>
        public bool AutoUpdate { get; set; } = true;
        public DayOfWeek Day { get; set; } = DayOfWeek.Monday;
        public int Hour { get; set; } = 6;
        public string TimeZone { get; set; } = "Europe/Paris";

        /// <summary>Grilles CSV publiques (vide = les 4 grilles officielles, voir <see cref="EffectiveSources"/>).</summary>
        public List<ShippingCsvSource> Sources { get; set; } = new();

        public static readonly IReadOnlyList<ShippingCsvSource> DefaultSources = new[]
        {
            new ShippingCsvSource { Support = "toile", Framed = false, Url = "https://printumo.com/shipping/download?currency=EUR&framed=false&id=canvas&market=europe" },
            new ShippingCsvSource { Support = "toile", Framed = true, Url = "https://printumo.com/shipping/download?currency=EUR&framed=true&id=canvas&market=europe" },
            new ShippingCsvSource { Support = "papier", Framed = false, Url = "https://printumo.com/shipping/download?currency=EUR&framed=false&id=fine-art-paper-print&market=fine-art-paper-prints" },
            new ShippingCsvSource { Support = "papier", Framed = true, Url = "https://printumo.com/shipping/download?currency=EUR&framed=true&id=fine-art-paper-print&market=fine-art-paper-prints" },
        };

        public IReadOnlyList<ShippingCsvSource> EffectiveSources() => Sources.Count > 0 ? Sources : DefaultSources;
    }

    public class ShippingCsvSource
    {
        public string Support { get; set; } = string.Empty;
        public bool Framed { get; set; }
        public string Url { get; set; } = string.Empty;
    }

    /// <summary>Téléchargement des grilles (remplacé par une doublure dans les tests).</summary>
    public interface IPrintumoShippingSource
    {
        Task<IReadOnlyList<PrintumoShippingFile>> DownloadAsync(CancellationToken ct = default);
    }

    public class PrintumoShippingSource : IPrintumoShippingSource
    {
        private readonly HttpClient _http;
        private readonly IOptionsMonitor<ShippingRateOptions> _options;

        public PrintumoShippingSource(HttpClient http, IOptionsMonitor<ShippingRateOptions> options)
        {
            _http = http;
            _http.Timeout = TimeSpan.FromSeconds(30);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mimiarte/1.0 (+https://mimiarte.com)");
            _options = options;
        }

        public async Task<IReadOnlyList<PrintumoShippingFile>> DownloadAsync(CancellationToken ct = default)
        {
            var files = new List<PrintumoShippingFile>();
            foreach (var s in _options.CurrentValue.EffectiveSources())
                files.Add(new PrintumoShippingFile(s.Support, s.Framed, await _http.GetStringAsync(s.Url, ct)));
            return files;
        }
    }

    /// <summary>Résultat d'un chargement (aperçu, application, passage automatique).</summary>
    public record ShippingLoadResult(bool Success, string? Error, ShippingImportRun? Run, IReadOnlyList<ShippingPlanLine> Plan, IReadOnlyList<string> Ignored);

    /// <summary>
    /// Tarifs de livraison par pays (écran admin « Livraison ») : une seule source pour le panier, la commande/Stripe et la
    /// grille publique. Chargement Printumo en deux temps (aperçu puis « Appliquer »), mise à jour hebdomadaire avec garde-fous,
    /// historique et message au canal Telegram « Alerts » (mécanisme existant du site).
    /// </summary>
    public class ShippingRateService
    {
        public const string SourceAdmin = "admin", SourceButton = "bouton", SourceAuto = "auto";
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly IShippingRateRepository _repo;
        private readonly IPrintumoShippingSource _source;
        private readonly IOptionsMonitor<OrderOptions> _orders;
        private readonly IOptionsMonitor<FulfillmentOptions> _fulfillment;
        private readonly TeamNotifications? _notify;
        private readonly ILogger<ShippingRateService> _logger;

        public ShippingRateService(IShippingRateRepository repo, IPrintumoShippingSource source, IOptionsMonitor<OrderOptions> orders,
            IOptionsMonitor<FulfillmentOptions> fulfillment, ILogger<ShippingRateService> logger, TeamNotifications? notify = null)
        {
            _repo = repo;
            _source = source;
            _orders = orders;
            _fulfillment = fulfillment;
            _logger = logger;
            _notify = notify;
        }

        public Task<IReadOnlyList<ShippingRate>> GetAllAsync(CancellationToken ct = default) => _repo.GetAllAsync(ct);
        public Task<IReadOnlyList<ShippingRateChange>> HistoryAsync(int max = 200, CancellationToken ct = default) => _repo.ListChangesAsync(max, ct);
        public Task<IReadOnlyList<ShippingImportRun>> ImportsAsync(int max = 20, CancellationToken ct = default) => _repo.ListImportsAsync(max, ct);

        private IReadOnlyDictionary<string, IReadOnlySet<string>>? SoldSizes()
        {
            var supports = _fulfillment.CurrentValue.Printumo.Supports;
            if (supports.Count == 0) return null;
            return supports.ToDictionary(kv => kv.Key.ToLowerInvariant(), kv => (IReadOnlySet<string>)new HashSet<string>(kv.Value.Sizes.Keys, StringComparer.OrdinalIgnoreCase));
        }

        private async Task<PrintumoShippingParse> DownloadAndParseAsync(CancellationToken ct)
        {
            IReadOnlyList<PrintumoShippingFile> files;
            try { files = await _source.DownloadAsync(ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "Téléchargement des grilles de port Printumo échoué.");
                return new PrintumoShippingParse(Array.Empty<ShippingCost>(), $"Téléchargement des grilles Printumo échoué : {ex.Message}", Array.Empty<string>());
            }
            return PrintumoShippingCsv.Parse(files, _orders.CurrentValue.Countries(), SoldSizes());
        }

        /// <summary>Bouton « Charger les tarifs Printumo » : aperçu des changements, RIEN n'est appliqué.</summary>
        public async Task<ShippingLoadResult> PreviewAsync(string actor, CancellationToken ct = default)
        {
            var parsed = await DownloadAndParseAsync(ct);
            if (parsed.Error != null)
            {
                var failed = await _repo.AddImportAsync(new ShippingImportRun { CreatedAt = DateTime.UtcNow, Trigger = SourceButton, Status = ShippingImportStatuses.Failed, Actor = actor, Message = parsed.Error }, ct);
                Alert(Array.Empty<ShippingPlanLine>(), parsed.Error, "bouton de l'admin");
                return new ShippingLoadResult(false, parsed.Error, failed, Array.Empty<ShippingPlanLine>(), Array.Empty<string>());
            }
            var current = await _repo.GetAllAsync(ct);
            var plan = ShippingImportPlanner.Plan(current, parsed.Costs, automatic: false);
            var run = await _repo.AddImportAsync(new ShippingImportRun
            {
                CreatedAt = DateTime.UtcNow, Trigger = SourceButton, Status = ShippingImportStatuses.Preview, Actor = actor,
                Unchanged = plan.Count(l => l.Kind == ShippingChangeKind.Unchanged),
                CostsJson = JsonSerializer.Serialize(parsed.Costs, Json), PlanJson = JsonSerializer.Serialize(plan, Json),
                Message = parsed.IgnoredDestinations.Count > 0 ? $"Destinations Printumo ignorées (non livrées par le site) : {string.Join(", ", parsed.IgnoredDestinations)}" : null,
            }, ct);
            return new ShippingLoadResult(true, null, run, plan, parsed.IgnoredDestinations);
        }

        /// <summary>Clic « Appliquer » sur un aperçu : applique les coûts relevés à ce moment-là (replanifiés sur l'état actuel).</summary>
        public async Task<ShippingLoadResult> ApplyPreviewAsync(int runId, string actor, CancellationToken ct = default)
        {
            var run = await _repo.GetImportAsync(runId, ct);
            if (run == null || run.Status != ShippingImportStatuses.Preview || run.CostsJson == null)
                return new ShippingLoadResult(false, "Aperçu introuvable ou déjà appliqué : rechargez les tarifs.", run, Array.Empty<ShippingPlanLine>(), Array.Empty<string>());
            var costs = JsonSerializer.Deserialize<List<ShippingCost>>(run.CostsJson, Json) ?? new();
            var current = await _repo.GetAllAsync(ct);
            var plan = ShippingImportPlanner.Plan(current, costs, automatic: false);
            var (rates, changes) = ShippingImportPlanner.Apply(current, plan, DateTime.UtcNow, actor, SourceButton);
            await _repo.SaveAsync(rates, changes, ct);
            run.Status = ShippingImportStatuses.Applied;
            run.Applied = plan.Count(l => l.Kind != ShippingChangeKind.Unchanged);
            run.Unchanged = plan.Count(l => l.Kind == ShippingChangeKind.Unchanged);
            run.PlanJson = JsonSerializer.Serialize(plan, Json);
            await _repo.UpdateImportAsync(run, ct);
            Alert(plan, null, "bouton de l'admin");
            return new ShippingLoadResult(true, null, run, plan, Array.Empty<string>());
        }

        /// <summary>
        /// Passage automatique hebdomadaire : applique les nouveaux coûts, sauf hausse &gt; 20 %, pays/palier nouveau ou retiré
        /// (mis « à valider »). Grille illisible = rien modifié. Table vide = rien (le premier chargement se fait au bouton).
        /// </summary>
        public async Task<ShippingLoadResult> RunAutomaticAsync(DateTime nowUtc, CancellationToken ct = default)
        {
            var current = await _repo.GetAllAsync(ct);
            if (current.Count == 0)
            {
                _logger.LogInformation("Tarifs de livraison : aucun tarif enregistré, premier chargement à faire par le bouton de l'admin.");
                return new ShippingLoadResult(true, null, null, Array.Empty<ShippingPlanLine>(), Array.Empty<string>());
            }
            var parsed = await DownloadAndParseAsync(ct);
            if (parsed.Error != null)
            {
                var failed = await _repo.AddImportAsync(new ShippingImportRun { CreatedAt = nowUtc, Trigger = SourceAuto, Status = ShippingImportStatuses.Failed, Actor = "mise à jour automatique", Message = parsed.Error }, ct);
                Alert(Array.Empty<ShippingPlanLine>(), parsed.Error, "mise à jour hebdomadaire");
                return new ShippingLoadResult(false, parsed.Error, failed, Array.Empty<ShippingPlanLine>(), Array.Empty<string>());
            }
            var plan = ShippingImportPlanner.Plan(current, parsed.Costs, automatic: true);
            var (rates, changes) = ShippingImportPlanner.Apply(current, plan, nowUtc, "mise à jour automatique", SourceAuto);
            if (changes.Count > 0) await _repo.SaveAsync(rates, changes, ct);
            var run = await _repo.AddImportAsync(new ShippingImportRun
            {
                CreatedAt = nowUtc, Trigger = SourceAuto, Status = ShippingImportStatuses.Applied, Actor = "mise à jour automatique",
                Applied = plan.Count(l => l.Kind != ShippingChangeKind.Unchanged && !l.Held), Held = plan.Count(l => l.Held),
                Unchanged = plan.Count(l => l.Kind == ShippingChangeKind.Unchanged), PlanJson = JsonSerializer.Serialize(plan, Json),
            }, ct);
            Alert(plan, null, "mise à jour hebdomadaire");
            return new ShippingLoadResult(true, null, run, plan, parsed.IgnoredDestinations);
        }

        /// <summary>Modification d'une ligne dans l'admin (règle, prix manuel, délai, douane, actif). Erreur = message clair.</summary>
        public async Task<(ShippingRate? Rate, string? Error)> UpdateAsync(string country, string tier, ShippingRateUpdate u, string actor, CancellationToken ct = default)
        {
            var current = await _repo.GetAllAsync(ct);
            var rate = current.FirstOrDefault(r => r.Country == country.ToUpperInvariant() && r.Tier == tier)?.Clone();
            if (rate == null) return (null, "Ligne introuvable.");
            var kind = u.RuleKind ?? rate.RuleKind;
            var value = u.RuleValue ?? rate.RuleValue;
            var round = u.RoundCents ?? rate.RoundCents;
            var minDays = u.MinDays ?? rate.MinDays;
            var maxDays = u.MaxDays ?? rate.MaxDays;
            var error = ShippingPricing.Validate(kind, value, round, minDays, maxDays, u.PriceCents);
            if (error != null) return (null, error);

            var before = rate.Clone();
            if (u.PriceCents is int manual) ShippingPricing.SetManualPrice(rate, manual);
            else { rate.RuleKind = kind; rate.RuleValue = value; rate.RoundCents = round; ShippingPricing.Reprice(rate); }
            rate.MinDays = minDays; rate.MaxDays = maxDays;
            if (u.DutiesNotice is bool d) rate.DutiesNotice = d;
            if (u.Enabled is bool e) rate.Enabled = e;
            rate.UpdatedAt = DateTime.UtcNow; rate.UpdatedBy = actor;

            var changes = new List<ShippingRateChange>();
            void Diff(string field, object? o, object? n) { if (!Equals(o?.ToString(), n?.ToString())) changes.Add(new ShippingRateChange { At = rate.UpdatedAt, Actor = actor, Source = SourceAdmin, Country = rate.Country, Tier = rate.Tier, Field = field, OldValue = o?.ToString(), NewValue = n?.ToString() }); }
            Diff("règle", RuleText(before), RuleText(rate));
            Diff("prix client", ShippingImportPlanner.Euros(before.PriceCents), ShippingImportPlanner.Euros(rate.PriceCents));
            Diff("délai", $"{before.MinDays}-{before.MaxDays} j", $"{rate.MinDays}-{rate.MaxDays} j");
            Diff("mention douane", before.DutiesNotice ? "oui" : "non", rate.DutiesNotice ? "oui" : "non");
            Diff("actif", before.Enabled ? "oui" : "non", rate.Enabled ? "oui" : "non");
            if (changes.Count > 0) await _repo.SaveAsync(new[] { rate }, changes, ct);
            return (rate, null);
        }

        /// <summary>Ligne « à valider » : accepter ou refuser le changement retenu par la mise à jour automatique.</summary>
        public async Task<(ShippingRate? Rate, string? Error)> ResolveAsync(string country, string tier, bool accept, string actor, CancellationToken ct = default)
        {
            var rate = (await _repo.GetAllAsync(ct)).FirstOrDefault(r => r.Country == country.ToUpperInvariant() && r.Tier == tier)?.Clone();
            if (rate == null) return (null, "Ligne introuvable.");
            if (rate.PendingReason == null) return (null, "Rien à valider sur cette ligne.");
            var changes = ShippingImportPlanner.ResolvePending(rate, accept, DateTime.UtcNow, actor);
            await _repo.SaveAsync(new[] { rate }, changes, ct);
            return (rate, null);
        }

        public static string RuleText(ShippingRate r) => r.RuleKind switch
        {
            ShippingRuleKinds.Offerte => "offerte",
            ShippingRuleKinds.MargePourcent => $"coût + {r.RuleValue} %{(r.RoundCents > 0 ? $", arrondi {r.RoundCents / 100m} €" : "")}",
            _ => $"coût + {r.RuleValue} €{(r.RoundCents > 0 ? $", arrondi {r.RoundCents / 100m} €" : "")}",
        };

        /// <summary>Message au canal « Alerts » s'il y a un changement ou une erreur. Un échec d'envoi est journalisé, jamais bloquant.</summary>
        private void Alert(IReadOnlyList<ShippingPlanLine> plan, string? error, string when)
        {
            try
            {
                if (_notify == null) return;
                var text = ShippingAlertText.Build(plan, error, when, _notify.AdminUrl("/admin/livraison"));
                if (text == null) return;
                _notify.Send(TelegramChannels.Alerts, System.Net.WebUtility.HtmlEncode(text), dedupKey: $"livraison|{text.GetHashCode()}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Message Telegram « Alerts » des tarifs de livraison non envoyé.");
            }
        }
    }

    public class ShippingRateUpdate
    {
        public string? RuleKind { get; set; }
        public decimal? RuleValue { get; set; }
        public int? RoundCents { get; set; }
        /// <summary>Prix client saisi à la main (centimes) : devient la règle de la ligne.</summary>
        public int? PriceCents { get; set; }
        public int? MinDays { get; set; }
        public int? MaxDays { get; set; }
        public bool? DutiesNotice { get; set; }
        public bool? Enabled { get; set; }
    }

    /// <summary>Mise à jour hebdomadaire des tarifs de livraison (lundi 06:00, heure de Paris, par défaut).</summary>
    public class ShippingRateScheduler : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IOptionsMonitor<ShippingRateOptions> _options;
        private readonly ILogger<ShippingRateScheduler> _logger;

        public ShippingRateScheduler(IServiceScopeFactory scopes, IOptionsMonitor<ShippingRateOptions> options, ILogger<ShippingRateScheduler> logger)
        {
            _scopes = scopes;
            _options = options;
            _logger = logger;
        }

        public DateTime? NextRunUtc { get; private set; }

        public static DateTime NextOccurrenceUtc(DateTime nowUtc, ShippingRateOptions o)
            => PriceImportScheduler.NextOccurrenceUtc(nowUtc, new PricingOptions { ImportDay = o.Day, ImportHour = o.Hour, TimeZone = o.TimeZone });

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    NextRunUtc = NextOccurrenceUtc(DateTime.UtcNow, _options.CurrentValue);
                    while (DateTime.UtcNow < NextRunUtc && !stoppingToken.IsCancellationRequested)
                    {
                        var wait = NextRunUtc.Value - DateTime.UtcNow;
                        await Task.Delay(wait > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : wait, stoppingToken);
                    }
                    if (!_options.CurrentValue.AutoUpdate) continue;
                    try
                    {
                        using var scope = _scopes.CreateScope();
                        var result = await scope.ServiceProvider.GetRequiredService<ShippingRateService>().RunAutomaticAsync(DateTime.UtcNow, stoppingToken);
                        _logger.LogInformation("Tarifs de livraison (auto) : {Ok} {Error}", result.Success, result.Error);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                    catch (Exception ex) { _logger.LogError(ex, "Erreur pendant la mise à jour automatique des tarifs de livraison."); }
                }
            }
            catch (OperationCanceledException) { /* arrêt */ }
        }
    }
}
