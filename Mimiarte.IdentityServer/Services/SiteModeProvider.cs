using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Security;

namespace Mimiarte.IdentityServer.Services
{
    /// <summary>
    /// Mode du site (ouvert, maintenance, vacances, avant-première) lu auprès de l'Api : GET /api/site/mode,
    /// comme LoginBackgroundProvider. Cache de 15 s. Si l'Api ne répond pas, la dernière valeur lue reste valable ;
    /// sans aucune valeur connue, le résultat est « inconnu » (voir MaintenanceRules : l'équipe passe toujours).
    /// </summary>
    public class SiteModeProvider
    {
        private const string CacheKey = "site-mode";
        private static SiteModeRead _lastKnown = SiteModeRead.Unknown;

        private readonly IHttpClientFactory _http;
        private readonly IMemoryCache _cache;
        private readonly IConfiguration _config;
        private readonly ILogger<SiteModeProvider> _logger;

        public SiteModeProvider(IHttpClientFactory http, IMemoryCache cache, IConfiguration config, ILogger<SiteModeProvider> logger)
        {
            _http = http;
            _cache = cache;
            _config = config;
            _logger = logger;
        }

        public async Task<SiteModeRead> GetAsync(CancellationToken ct = default)
        {
            if (_cache.TryGetValue(CacheKey, out SiteModeRead? cached) && cached != null) return cached;

            var baseUrl = (_config["MimiarteApi:InternalUrl"] ?? _config["MimiarteApi:Url"])?.TrimEnd('/');
            if (!string.IsNullOrEmpty(baseUrl))
            {
                try
                {
                    var client = _http.CreateClient();
                    client.Timeout = TimeSpan.FromSeconds(2);
                    using var stream = await client.GetStreamAsync($"{baseUrl}/api/site/mode", ct);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                    var mode = doc.RootElement.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                    var read = new SiteModeRead(mode ?? "ouvert", true);
                    _lastKnown = read;
                    _cache.Set(CacheKey, read, TimeSpan.FromSeconds(15));
                    return read;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _logger.LogWarning("Mode du site illisible ({Message}) : dernière valeur connue utilisée.", ex.Message);
                }
            }
            else
            {
                _logger.LogWarning("MimiarteApi:Url absent : mode du site inconnu.");
            }

            _cache.Set(CacheKey, _lastKnown, TimeSpan.FromSeconds(5));   // nouvel essai rapidement
            return _lastKnown;
        }
    }
}
