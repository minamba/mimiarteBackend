using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// AUTOCOMPLÉTION DES ADRESSES (choix de l'utilisateur, 2026-12-17 : services GRATUITS).
    /// France (et outre-mer) : Géoplateforme de l'IGN (base officielle des adresses, sans clé). Autres pays : Geoapify
    /// (offre gratuite, clé AddressAutocomplete:GeoapifyApiKey ; mention « Powered by Geoapify » affichée sous les
    /// suggestions). Le site passe toujours par ici : la clé reste sur le serveur, et chaque visiteur est limité.
    /// Sans clé ou en cas d'erreur : liste vide, le client tape son adresse à la main (rien n'est bloqué).
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/addresses/suggest")]
    public class AddressSuggestController : ControllerBase
    {
        public record Suggestion(string Label, string Line1, string PostalCode, string City, string Country);

        /// <summary>Codes de la Géoplateforme (France métropolitaine et outre-mer).</summary>
        private static readonly HashSet<string> IgnCountries = new() { "FR", "GP", "MQ", "GF", "RE", "YT", "PM", "BL", "MF" };
        private static readonly ConcurrentDictionary<string, (DateTime Start, int Count)> Calls = new();
        private const int MaxPerWindow = 150;   // ≈ 20 adresses tapées en 10 minutes par visiteur
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

        private readonly IHttpClientFactory _http;
        private readonly IConfiguration _config;
        private readonly IMemoryCache _cache;
        private readonly ILogger<AddressSuggestController> _logger;

        public AddressSuggestController(IHttpClientFactory http, IConfiguration config, IMemoryCache cache, ILogger<AddressSuggestController> logger)
        {
            _http = http;
            _config = config;
            _cache = cache;
            _logger = logger;
        }

        /// <summary>Jusqu'à 5 adresses commençant par le texte tapé, dans le pays choisi.</summary>
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string? q, [FromQuery] string? country, [FromQuery] string? lang, CancellationToken ct)
        {
            var text = (q ?? string.Empty).Trim();
            var cc = (country ?? "FR").Trim().ToUpperInvariant();
            if (text.Length < 3 || text.Length > 200 || cc.Length != 2) return Ok(new { items = Array.Empty<Suggestion>(), provider = (string?)null });
            var ign = IgnCountries.Contains(cc);
            var key = _config["AddressAutocomplete:GeoapifyApiKey"];
            if (!ign && string.IsNullOrWhiteSpace(key)) return Ok(new { items = Array.Empty<Suggestion>(), provider = (string?)null });
            if (!Allow(Mimiarte.Api.Services.Analytics.AnalyticsCollector.ClientIp(HttpContext)?.ToString() ?? "?")) return StatusCode(429, new { items = Array.Empty<Suggestion>() });

            var language = lang is { Length: 2 } ? lang.ToLowerInvariant() : "fr";
            var cacheKey = $"addr:{cc}:{language}:{text.ToLowerInvariant()}";
            if (_cache.TryGetValue(cacheKey, out IReadOnlyList<Suggestion>? cached))
                return Ok(new { items = cached, provider = ign ? "ign" : "geoapify" });

            IReadOnlyList<Suggestion> items;
            try
            {
                var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(4);
                items = ign ? await IgnAsync(client, text, cc, ct) : await GeoapifyAsync(client, text, cc, language, key!, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Pas d'alerte à chaque frappe : un avertissement suffit, le client saisit à la main.
                _logger.LogWarning("Autocomplétion d'adresse indisponible ({Provider}) : {Message}", ign ? "IGN" : "Geoapify", ex.Message);
                items = Array.Empty<Suggestion>();
            }
            _cache.Set(cacheKey, items, TimeSpan.FromHours(1));
            return Ok(new { items, provider = ign ? "ign" : "geoapify" });
        }

        private static async Task<IReadOnlyList<Suggestion>> IgnAsync(HttpClient client, string text, string cc, CancellationToken ct)
        {
            var url = $"https://data.geopf.fr/geocodage/search?q={Uri.EscapeDataString(text)}&autocomplete=1&limit=5&index=address";
            using var doc = JsonDocument.Parse(await client.GetStringAsync(url, ct));
            var list = new List<Suggestion>();
            foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
            {
                var p = f.GetProperty("properties");
                var type = Str(p, "type");
                if (type is "municipality") continue;   // une ville seule n'est pas une adresse de livraison
                var line1 = Str(p, "name");
                var postcode = Str(p, "postcode");
                var city = Str(p, "city");
                if (line1 == null || postcode == null || city == null) continue;
                list.Add(new Suggestion(Str(p, "label") ?? $"{line1} {postcode} {city}", line1, postcode, city, cc));
            }
            return list;
        }

        private static async Task<IReadOnlyList<Suggestion>> GeoapifyAsync(HttpClient client, string text, string cc, string lang, string key, CancellationToken ct)
        {
            var url = "https://api.geoapify.com/v1/geocode/autocomplete"
                + $"?text={Uri.EscapeDataString(text)}&filter=countrycode:{cc.ToLowerInvariant()}&lang={lang}&limit=5&format=json"
                + $"&apiKey={Uri.EscapeDataString(key)}";
            using var response = await client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Geoapify a répondu {(int)response.StatusCode}.");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var list = new List<Suggestion>();
            if (!doc.RootElement.TryGetProperty("results", out var results)) return list;
            foreach (var r in results.EnumerateArray())
            {
                var street = Str(r, "street");
                var number = Str(r, "housenumber");
                var postcode = Str(r, "postcode");
                var city = Str(r, "city") ?? Str(r, "town") ?? Str(r, "village");
                if (street == null || postcode == null || city == null) continue;
                // Ordre local : numéro AVANT la rue (France, Monaco, Luxembourg, pays anglophones…), APRÈS la rue
                // dans la plupart des autres pays d'Europe (Belgique « Rue Neuve 12 », Allemagne, Italie, Espagne…).
                var numberFirst = cc is "FR" or "MC" or "LU" or "GB" or "IE" or "US" or "CA" or "AU" or "NZ";
                var line1 = number == null ? street : numberFirst ? $"{number} {street}" : $"{street} {number}";
                list.Add(new Suggestion(Str(r, "formatted") ?? $"{line1}, {postcode} {city}", line1, postcode, city, cc));
            }
            return list;
        }

        private static string? Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

        private static bool Allow(string ip)
        {
            var now = DateTime.UtcNow;
            var entry = Calls.AddOrUpdate(ip, _ => (now, 1), (_, e) => now - e.Start > Window ? (now, 1) : (e.Start, e.Count + 1));
            if (Calls.Count > 20_000) Calls.Clear();   // garde-fou mémoire
            return entry.Count <= MaxPerWindow;
        }
    }
}
