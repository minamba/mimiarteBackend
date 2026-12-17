using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Pricing;

namespace Mimiarte.Api.Services.Fulfillment
{
    /// <summary>
    /// Tarifs Printumo (aucun prix dans leur API) :
    /// - fabrication : exports CSV publics de la page /pricing, un par support (PrintumoSupport.PriceCsvUrl) ;
    ///   lignes « 50 x 70 cm (Framed) » / « (Rolled) » / « (Stretched) », prix HT « €48.00 » ;
    /// - livraison : GET /shipping_profiles (clé API), zone qui contient le pays, prix du premier exemplaire.
    /// </summary>
    public partial class PrintumoPriceSource : IFulfillmentPriceSource
    {
        private readonly HttpClient _http;
        private readonly PrintumoOptions _options;
        private readonly ILogger<PrintumoPriceSource> _logger;

        public PrintumoPriceSource(HttpClient http, IOptionsSnapshot<FulfillmentOptions> options, ILogger<PrintumoPriceSource> logger)
        {
            _http = http;
            _http.Timeout = TimeSpan.FromSeconds(30);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mimiarte/1.0 (+https://mimiarte.com)");
            _options = options.Value.Printumo;
            _logger = logger;
        }

        public string Provider => PrintumoFulfillmentProvider.ProviderName;

        public async Task<IReadOnlyList<PrintCost>> FetchCostsAsync(string countryCode, CancellationToken ct = default)
        {
            var country = countryCode.ToUpperInvariant();
            var shipping = await FetchShippingAsync(country, ct);
            var result = new List<PrintCost>();

            foreach (var (support, cfg) in _options.Supports)
            {
                if (string.IsNullOrWhiteSpace(cfg.PriceCsvUrl)) continue;
                var url = cfg.PriceCsvUrl.Replace("{country}", country, StringComparison.OrdinalIgnoreCase);
                var csv = await _http.GetStringAsync(url, ct);
                var rows = ParseCsv(csv);
                if (rows.Count == 0) _logger.LogWarning("Grille Printumo vide pour le support {Support} ({Url}).", support, url);

                foreach (var row in rows)
                {
                    var code = PricingEngine.SizeCode(row.A, row.B);
                    shipping.TryGetValue((cfg.PrintTypeId, cfg.MarketId, code, row.Framed), out var ship);
                    if (ship == 0) _logger.LogWarning("Livraison Printumo inconnue pour {Support} {Size} {Framed} vers {Country}.", support, code, row.Framed ? "encadré" : "nu", country);
                    result.Add(new PrintCost
                    {
                        Provider = Provider,
                        Support = support.ToLowerInvariant(),
                        Size = code,
                        Framed = row.Framed,
                        CostCents = row.Cents,
                        ShippingCents = ship,
                    });
                }
            }

            _logger.LogInformation("{Count} tarifs Printumo récupérés pour {Country}.", result.Count, country);
            return result;
        }

        // ------------------------------------------------------------------ CSV de fabrication
        [GeneratedRegex(@"^[^,]*,\s*([\d.]+)\s*x\s*([\d.]+)\s*cm\s*\((\w+)\)\s*,[^,]*,\s*\D*([\d.,]+)\s*$")]
        private static partial Regex CsvLine();

        public static List<(double A, double B, bool Framed, int Cents)> ParseCsv(string csv)
        {
            var rows = new List<(double, double, bool, int)>();
            foreach (var raw in csv.Split('\n'))
            {
                var m = CsvLine().Match(raw.Trim());
                if (!m.Success) continue;   // en-tête ou ligne inattendue
                var a = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var b = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                var framed = m.Groups[3].Value.Equals("Framed", StringComparison.OrdinalIgnoreCase);
                var amount = decimal.Parse(m.Groups[4].Value.Replace(",", ""), CultureInfo.InvariantCulture);
                rows.Add((a, b, framed, (int)Math.Round(amount * 100)));
            }
            return rows;
        }

        // ------------------------------------------------------------------ livraison (API)
        private async Task<Dictionary<(int PrintType, int Market, string Size, bool Framed), int>> FetchShippingAsync(string country, CancellationToken ct)
        {
            var map = new Dictionary<(int, int, string, bool), int>();
            if (string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                _logger.LogWarning("Clé Printumo absente : frais de livraison non importés (comptés à 0).");
                return map;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, _options.BaseUrl.TrimEnd('/') + "/shipping_profiles");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            using var response = await _http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Profils de livraison Printumo indisponibles ({Status}).", (int)response.StatusCode);
                return map;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement.TryGetProperty("data", out var d) ? d : doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return map;

            foreach (var profile in root.EnumerateArray())
            {
                if (!TryInt(profile, "print_type", out var printType) || !TryInt(profile, "market", out var market)) continue;
                int? cents = null;
                if (profile.TryGetProperty("shipping_costs", out var shippingCosts))
                    foreach (var cost in shippingCosts.EnumerateArray())
                    {
                        var regions = cost.GetProperty("shipping_zone").GetProperty("regions");
                        if (regions.EnumerateArray().Any(r => r.TryGetProperty("country_code", out var cc) && cc.GetString() == country))
                        {
                            cents = cost.GetProperty("price").GetProperty("amount").GetInt32();
                            break;
                        }
                    }
                if (cents == null || !profile.TryGetProperty("sizes", out var sizes)) continue;

                foreach (var size in sizes.EnumerateArray())
                {
                    var name = size.GetProperty("name").GetString() ?? string.Empty;
                    var m = Regex.Match(name, @"([\d.]+)\s*x\s*([\d.]+)\s*cm");
                    if (!m.Success) continue;
                    var code = PricingEngine.SizeCode(
                        double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                        double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
                    var framed = size.TryGetProperty("framed", out var f) && f.ValueKind == JsonValueKind.True;
                    map[(printType, market, code, framed)] = cents.Value;
                }
            }
            return map;
        }

        private static bool TryInt(JsonElement e, string objectName, out int id)
        {
            id = 0;
            return e.TryGetProperty(objectName, out var o) && o.ValueKind == JsonValueKind.Object
                && o.TryGetProperty("id", out var v) && v.TryGetInt32(out id);
        }
    }
}
