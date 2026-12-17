using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Tracking;

namespace Mimiarte.Api.Services.Tracking
{
    /// <summary>Outils communs aux adaptateurs : lecture JSON tolérante (champ absent = null, jamais d'exception).</summary>
    internal static class Json
    {
        public static JsonElement? Path(JsonElement e, params object[] path)
        {
            var cur = e;
            foreach (var step in path)
            {
                if (step is string name)
                {
                    if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(name, out var next)) return null;
                    cur = next;
                }
                else if (step is int i)
                {
                    if (cur.ValueKind != JsonValueKind.Array || cur.GetArrayLength() <= i) return null;
                    cur = cur[i];
                }
            }
            return cur;
        }

        public static string? Str(JsonElement e, params object[] path)
            => Path(e, path) is { } v ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
                _ => null,
            } : null;

        public static DateTime? Date(string? s)
            => DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }

    // ============================================================================================== DHL
    /// <summary>
    /// DHL « Shipment Tracking – Unified » : GET /track/shipments?trackingNumber=…, en-tête DHL-API-Key.
    /// shipments[0].status.statusCode : pre-transit | transit | delivered | failure | unknown.
    /// </summary>
    public class DhlTracker : ICarrierTracker
    {
        private readonly HttpClient _http;
        private readonly IOptionsMonitor<TrackingOptions> _options;
        private readonly ILogger<DhlTracker> _logger;

        public DhlTracker(HttpClient http, IOptionsMonitor<TrackingOptions> options, ILogger<DhlTracker> logger)
        {
            _http = http;
            _http.Timeout = TimeSpan.FromSeconds(20);
            _options = options;
            _logger = logger;
        }

        private DhlTrackingOptions O => _options.CurrentValue.Dhl;
        public string Name => "dhl";
        public string DisplayName => "DHL";
        public bool IsConfigured => !string.IsNullOrWhiteSpace(O.ApiKey);
        public bool Handles(string carrier) => CarrierNames.StartsWithAny(carrier, "dhl");

        public async Task<ParcelState?> TrackAsync(string trackingNumber, CancellationToken ct = default)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{O.BaseUrl.TrimEnd('/')}/track/shipments?trackingNumber={Uri.EscapeDataString(trackingNumber)}");
            req.Headers.Add("DHL-API-Key", O.ApiKey);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.NotFound) return null;
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Suivi DHL {Number} : HTTP {Code}.", trackingNumber, (int)res.StatusCode);
                return null;
            }
            using var doc = JsonDocument.Parse(text);
            return Read(doc.RootElement);
        }

        /// <summary>Traduction d'une réponse DHL (publique pour les tests).</summary>
        public static ParcelState? Read(JsonElement root)
        {
            if (Json.Path(root, "shipments", 0) is not { } s) return null;
            var code = Json.Str(s, "status", "statusCode")?.ToLowerInvariant();
            var text = Json.Str(s, "status", "description") ?? Json.Str(s, "status", "status");
            var at = Json.Date(Json.Str(s, "status", "timestamp"));
            var status = code switch
            {
                "delivered" => ParcelStatus.Delivered,
                "failure" => ParcelStatus.Exception,
                "pre-transit" => ParcelStatus.PreTransit,
                "transit" => IsOutForDelivery(text) ? ParcelStatus.OutForDelivery : ParcelStatus.InTransit,
                _ => ParcelStatus.Unknown,
            };
            return new ParcelState(status, text, at, code);
        }

        internal static bool IsOutForDelivery(string? text)
        {
            var t = (text ?? string.Empty).ToLowerInvariant();
            return t.Contains("out for delivery") || t.Contains("en cours de livraison") || t.Contains("in zustellung") || t.Contains("zustellfahrzeug");
        }
    }

    // ============================================================================================== OAuth (UPS, FedEx)
    /// <summary>Jeton OAuth « client credentials » gardé en mémoire jusqu'à 1 min avant son expiration.</summary>
    public abstract class OAuthTracker
    {
        private static readonly ConcurrentDictionary<string, (string Token, DateTime Until)> Tokens = new();
        protected readonly HttpClient Http;

        protected OAuthTracker(HttpClient http)
        {
            Http = http;
            Http.Timeout = TimeSpan.FromSeconds(20);
        }

        protected abstract OAuthTrackingOptions O { get; }
        protected abstract HttpRequestMessage TokenRequest();

        protected async Task<string?> TokenAsync(CancellationToken ct)
        {
            var cacheKey = $"{GetType().Name}|{O.ClientId}";
            if (Tokens.TryGetValue(cacheKey, out var t) && t.Until > DateTime.UtcNow) return t.Token;
            using var req = TokenRequest();
            using var res = await Http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var token = Json.Str(doc.RootElement, "access_token");
            if (token == null) return null;
            var seconds = int.TryParse(Json.Str(doc.RootElement, "expires_in"), out var s) ? s : 3600;
            Tokens[cacheKey] = (token, DateTime.UtcNow.AddSeconds(Math.Max(60, seconds) - 60));
            return token;
        }
    }

    // ============================================================================================== UPS
    /// <summary>
    /// UPS Track API (spécification officielle UPS-API/api-documentation) : jeton POST /security/v1/oauth/token (Basic
    /// ClientId:Secret, grant_type=client_credentials), puis GET /api/track/v1/details/{numéro} (en-têtes transId,
    /// transactionSrc). État : trackResponse.shipment[0].package[0] (currentStatus, deliveryDate[type DEL]).
    /// </summary>
    public class UpsTracker : OAuthTracker, ICarrierTracker
    {
        private readonly IOptionsMonitor<TrackingOptions> _options;
        private readonly ILogger<UpsTracker> _logger;

        public UpsTracker(HttpClient http, IOptionsMonitor<TrackingOptions> options, ILogger<UpsTracker> logger) : base(http)
        {
            _options = options;
            _logger = logger;
        }

        protected override OAuthTrackingOptions O => _options.CurrentValue.Ups;
        public string Name => "ups";
        public string DisplayName => "UPS";
        public bool IsConfigured => O.IsConfigured;
        public bool Handles(string carrier) => CarrierNames.StartsWithAny(carrier, "ups", "unitedparcel");

        protected override HttpRequestMessage TokenRequest()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{O.BaseUrl.TrimEnd('/')}/security/v1/oauth/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" }),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{O.ClientId}:{O.ClientSecret}")));
            return req;
        }

        public async Task<ParcelState?> TrackAsync(string trackingNumber, CancellationToken ct = default)
        {
            var token = await TokenAsync(ct);
            if (token == null) { _logger.LogWarning("Suivi UPS : jeton refusé (Client ID / Secret)."); return null; }
            using var req = new HttpRequestMessage(HttpMethod.Get,
                $"{O.BaseUrl.TrimEnd('/')}/api/track/v1/details/{Uri.EscapeDataString(trackingNumber)}?locale=en_US");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("transId", Guid.NewGuid().ToString("N")[..32]);
            req.Headers.Add("transactionSrc", "mimiarte");
            using var res = await Http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.NotFound) return null;
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Suivi UPS {Number} : HTTP {Code}.", trackingNumber, (int)res.StatusCode);
                return null;
            }
            using var doc = JsonDocument.Parse(text);
            return Read(doc.RootElement);
        }

        /// <summary>
        /// Traduction d'une réponse UPS (publique pour les tests). Livré : une date de type « DEL » ou des informations
        /// de livraison ; type X = incident ; « Out for delivery » dans le libellé = en cours de livraison.
        /// </summary>
        public static ParcelState? Read(JsonElement root)
        {
            if (Json.Path(root, "trackResponse", "shipment", 0, "package", 0) is not { } p) return null;
            var type = Json.Str(p, "currentStatus", "type")?.ToUpperInvariant();
            var text = Json.Str(p, "currentStatus", "description") ?? Json.Str(p, "currentStatus", "simplifiedTextDescription");
            var simple = Json.Str(p, "currentStatus", "simplifiedTextDescription");

            DateTime? deliveredOn = null;
            if (Json.Path(p, "deliveryDate") is { ValueKind: JsonValueKind.Array } dates)
                foreach (var d in dates.EnumerateArray())
                    if (string.Equals(Json.Str(d, "type"), "DEL", StringComparison.OrdinalIgnoreCase)
                        && DateTime.TryParseExact(Json.Str(d, "date"), "yyyyMMdd", null, System.Globalization.DateTimeStyles.AssumeUniversal, out var day))
                        deliveredOn = day.ToUniversalTime();
            var hasDeliveryInfo = Json.Path(p, "deliveryInformation") is { ValueKind: JsonValueKind.Object } info && info.EnumerateObject().Any();

            var status = deliveredOn != null || hasDeliveryInfo || type == "D" || IsWord(simple, "delivered")
                ? ParcelStatus.Delivered
                : type == "X" ? ParcelStatus.Exception
                : DhlTracker.IsOutForDelivery(text) || DhlTracker.IsOutForDelivery(simple) ? ParcelStatus.OutForDelivery
                : type == "M" ? ParcelStatus.PreTransit
                : type is "I" or "P" ? ParcelStatus.InTransit
                : type == null ? ParcelStatus.Unknown : ParcelStatus.InTransit;
            return new ParcelState(status, text ?? simple, deliveredOn, type);
        }

        private static bool IsWord(string? text, string word) => string.Equals(text?.Trim(), word, StringComparison.OrdinalIgnoreCase);
    }

    // ============================================================================================== FedEx
    /// <summary>
    /// FedEx Track API : jeton POST /oauth/token (formulaire grant_type, client_id, client_secret, confirmé), puis
    /// POST /track/v1/trackingnumbers. Le format de réponse n'a pas pu être relu dans la documentation (2026-12-16) :
    /// lecture prudente de output.completeTrackResults[0].trackResults[0].latestStatusDetail (code / derivedCode) ;
    /// toute réponse non reconnue donne « Unknown » et ne change rien. À VALIDER avec la première vraie clé.
    /// </summary>
    public class FedExTracker : OAuthTracker, ICarrierTracker
    {
        private readonly IOptionsMonitor<TrackingOptions> _options;
        private readonly ILogger<FedExTracker> _logger;

        public FedExTracker(HttpClient http, IOptionsMonitor<TrackingOptions> options, ILogger<FedExTracker> logger) : base(http)
        {
            _options = options;
            _logger = logger;
        }

        protected override OAuthTrackingOptions O => _options.CurrentValue.FedEx;
        public string Name => "fedex";
        public string DisplayName => "FedEx";
        public bool IsConfigured => O.IsConfigured;
        public bool Handles(string carrier) => CarrierNames.StartsWithAny(carrier, "fedex", "federalexpress");

        protected override HttpRequestMessage TokenRequest() => new(HttpMethod.Post, $"{O.BaseUrl.TrimEnd('/')}/oauth/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials", ["client_id"] = O.ClientId!, ["client_secret"] = O.ClientSecret!,
            }),
        };

        public async Task<ParcelState?> TrackAsync(string trackingNumber, CancellationToken ct = default)
        {
            var token = await TokenAsync(ct);
            if (token == null) { _logger.LogWarning("Suivi FedEx : jeton refusé (Client ID / Secret)."); return null; }
            var body = JsonSerializer.Serialize(new
            {
                includeDetailedScans = false,
                trackingInfo = new[] { new { trackingNumberInfo = new { trackingNumber } } },
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{O.BaseUrl.TrimEnd('/')}/track/v1/trackingnumbers")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("X-locale", "en_US");
            using var res = await Http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Suivi FedEx {Number} : HTTP {Code}.", trackingNumber, (int)res.StatusCode);
                return null;
            }
            using var doc = JsonDocument.Parse(text);
            var state = Read(doc.RootElement);
            if (state is { Status: ParcelStatus.Unknown }) _logger.LogInformation("Suivi FedEx {Number} : réponse non reconnue ({Raw}).", trackingNumber, state.Raw);
            return state;
        }

        public static ParcelState? Read(JsonElement root)
        {
            if (Json.Path(root, "output", "completeTrackResults", 0, "trackResults", 0) is not { } r) return null;
            if (Json.Path(r, "error") is { ValueKind: JsonValueKind.Object }) return null;   // numéro inconnu
            var code = (Json.Str(r, "latestStatusDetail", "derivedCode") ?? Json.Str(r, "latestStatusDetail", "code"))?.ToUpperInvariant();
            var text = Json.Str(r, "latestStatusDetail", "description") ?? Json.Str(r, "latestStatusDetail", "statusByLocale");
            DateTime? at = null;
            if (Json.Path(r, "dateAndTimes") is { ValueKind: JsonValueKind.Array } dates)
                foreach (var d in dates.EnumerateArray())
                    if (string.Equals(Json.Str(d, "type"), "ACTUAL_DELIVERY", StringComparison.OrdinalIgnoreCase)) at = Json.Date(Json.Str(d, "dateTime"));
            var status = code switch
            {
                "DL" => ParcelStatus.Delivered,
                "OD" => ParcelStatus.OutForDelivery,
                "IT" or "PU" or "AR" or "DP" or "AF" or "IX" or "CC" => ParcelStatus.InTransit,
                "OC" or "IN" => ParcelStatus.PreTransit,
                "DE" or "SE" or "CA" or "RS" or "DY" => ParcelStatus.Exception,
                _ => at != null ? ParcelStatus.Delivered : ParcelStatus.Unknown,
            };
            return new ParcelState(status, text, at, code);
        }
    }

    // ============================================================================================== choix du transporteur
    public interface ICarrierTrackingService
    {
        /// <summary>Le suivi qui gère ce transporteur, configuré ou non (null : aucun suivi automatique possible).</summary>
        ICarrierTracker? Find(string? carrier);
        /// <summary>Transporteur connu sans API (lien de suivi seulement), ex. GLS, DPD, Dachser.</summary>
        bool IsKnownLinkOnly(string? carrier);
    }

    public class CarrierTrackingService : ICarrierTrackingService
    {
        private readonly IEnumerable<ICarrierTracker> _trackers;
        private readonly IOptionsMonitor<TrackingOptions> _options;

        public CarrierTrackingService(IEnumerable<ICarrierTracker> trackers, IOptionsMonitor<TrackingOptions> options)
        {
            _trackers = trackers;
            _options = options;
        }

        public ICarrierTracker? Find(string? carrier)
            => string.IsNullOrWhiteSpace(carrier) ? null : _trackers.FirstOrDefault(t => t.Handles(carrier));

        public bool IsKnownLinkOnly(string? carrier)
            => _options.CurrentValue.LinkOnlyCarriers.Any(c => CarrierNames.StartsWithAny(carrier, CarrierNames.Normalize(c)));
    }
}
