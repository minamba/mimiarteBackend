using System.Globalization;
using System.Xml.Linq;

namespace Mimiarte.Api.Services.Currency
{
    /// <summary>
    /// Taux de change pour l'AFFICHAGE INDICATIF des prix dans la monnaie du visiteur (choix de l'utilisateur, 2026-12-16).
    /// Le paiement reste en euros : rien ici ne touche aux montants des commandes ni à ceux envoyés au fabricant.
    /// Source : taux de référence quotidiens de la Banque centrale européenne (gratuits, publiés vers 16 h, jours ouvrés),
    /// relus au plus toutes les 6 heures. Monnaies du Golfe absentes de la BCE : déduites du dollar (taux fixes officiels).
    /// En cas d'échec, on garde les derniers taux connus ; sans aucun taux, le site n'affiche que l'euro.
    /// </summary>
    public class ExchangeRateService
    {
        public const string EcbUrl = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";
        private static readonly TimeSpan Refresh = TimeSpan.FromHours(6);
        private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(15);

        // Monnaies arrimées au dollar américain : unités de la monnaie pour 1 USD.
        private static readonly Dictionary<string, decimal> UsdPegs = new()
        {
            ["AED"] = 3.6725m, ["SAR"] = 3.75m, ["QAR"] = 3.64m, ["BHD"] = 0.376m, ["OMR"] = 0.3845m, ["JOD"] = 0.709m,
        };

        private readonly HttpClient _http;
        private readonly ILogger<ExchangeRateService> _logger;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private static ExchangeRates? _current;
        private static DateTime _nextRefreshUtc = DateTime.MinValue;

        public ExchangeRateService(HttpClient http, ILogger<ExchangeRateService> logger)
        {
            _http = http;
            _http.Timeout = TimeSpan.FromSeconds(10);
            _logger = logger;
        }

        public async Task<ExchangeRates?> GetAsync(CancellationToken ct)
        {
            if (_current != null && DateTime.UtcNow < _nextRefreshUtc) return _current;
            await _lock.WaitAsync(ct);
            try
            {
                if (_current != null && DateTime.UtcNow < _nextRefreshUtc) return _current;
                try
                {
                    var xml = await _http.GetStringAsync(EcbUrl, ct);
                    _current = Parse(xml);
                    _nextRefreshUtc = DateTime.UtcNow + Refresh;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // Pas d'alerte : l'affichage indicatif disparaît simplement (ou garde les taux d'avant).
                    _logger.LogWarning(ex, "Taux de change de la BCE illisibles : affichage indicatif des devises suspendu.");
                    _nextRefreshUtc = DateTime.UtcNow + RetryAfterFailure;
                }
                return _current;
            }
            finally { _lock.Release(); }
        }

        /// <summary>Lecture du fichier quotidien de la BCE (unités de chaque monnaie pour 1 €).</summary>
        public static ExchangeRates Parse(string xml)
        {
            var doc = XDocument.Parse(xml);
            var cubes = doc.Descendants().Where(e => e.Name.LocalName == "Cube").ToList();
            var dated = cubes.FirstOrDefault(e => e.Attribute("time") != null);
            var rates = new SortedDictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var c in cubes)
            {
                var code = c.Attribute("currency")?.Value;
                var rate = c.Attribute("rate")?.Value;
                if (code is { Length: 3 } && decimal.TryParse(rate, NumberStyles.Number, CultureInfo.InvariantCulture, out var r) && r > 0)
                    rates[code] = r;
            }
            if (rates.Count == 0) throw new FormatException("Aucun taux dans le fichier de la BCE.");
            if (rates.TryGetValue("USD", out var usd))
                foreach (var (code, perUsd) in UsdPegs) rates.TryAdd(code, Math.Round(usd * perUsd, 6));
            return new ExchangeRates(dated?.Attribute("time")?.Value ?? string.Empty, rates);
        }
    }

    public record ExchangeRates(string Date, IReadOnlyDictionary<string, decimal> Rates);
}
