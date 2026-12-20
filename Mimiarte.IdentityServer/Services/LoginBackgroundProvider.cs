using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace Mimiarte.IdentityServer.Services
{
    /// <summary>Point de focus (en %) et zoom d'une image, pour un type d'écran.</summary>
    public record FrameSetting(double X, double Y, double Zoom)
    {
        public string Css(string prefix) => string.Create(CultureInfo.InvariantCulture,
            $"--{prefix}x:{X:0.##}%;--{prefix}y:{Y:0.##}%;--{prefix}z:{Zoom:0.###};");
    }

    /// <summary>Image de fond de la page de connexion, avec son cadrage ordinateur / téléphone.</summary>
    public record LoginBackground(string Url, string Alt, FrameSetting Desktop, FrameSetting Mobile, bool IsCustom)
    {
        /// <summary>Variables CSS lues par .framed (même calcul que sur le site).</summary>
        public string CssVars => Desktop.Css("f") + Mobile.Css("mf");
    }

    /// <summary>
    /// Récupère l'image de fond choisie dans l'admin (emplacement « login » de l'Api, GET /api/home/images).
    /// Mise en cache 1 minute ; si l'Api ne répond pas, l'image par défaut est utilisée (la connexion n'est jamais bloquée).
    /// </summary>
    public class LoginBackgroundProvider
    {
        public static readonly FrameSetting DefaultDesktop = new(35, 50, 1);   // à garder identique à DEFAULT_FRAMINGS.login du front
        public static readonly FrameSetting DefaultMobile = new(22, 45, 1);

        public static readonly LoginBackground Default = new(
            "/img/login-fond.webp",
            "Galerie d'art baignée de lumière dorée, grand tableau abstrait aux tons orangés et bleu canard, arches en enfilade",
            DefaultDesktop, DefaultMobile, false);

        private const string CacheKey = "login-background";
        // Dernière image obtenue de l'Api : resservie si l'Api ne répond pas (redémarrage…), pour ne jamais remontrer
        // l'ancienne image par défaut à la place de celle choisie dans l'admin (signalement de l'utilisateur, 20/12/2026).
        private static LoginBackground? _lastKnown;
        private readonly IHttpClientFactory _http;
        private readonly IMemoryCache _cache;
        private readonly IConfiguration _config;
        private readonly ILogger<LoginBackgroundProvider> _logger;

        public LoginBackgroundProvider(IHttpClientFactory http, IMemoryCache cache, IConfiguration config, ILogger<LoginBackgroundProvider> logger)
        {
            _http = http;
            _cache = cache;
            _config = config;
            _logger = logger;
        }

        public async Task<LoginBackground> GetAsync(CancellationToken ct = default)
        {
            if (_cache.TryGetValue(CacheKey, out LoginBackground? cached) && cached != null) return cached;

            var result = Default;
            var publicUrl = _config["MimiarteApi:Url"]?.TrimEnd('/');
            var internalUrl = (_config["MimiarteApi:InternalUrl"] ?? publicUrl)?.TrimEnd('/');
            if (!string.IsNullOrEmpty(internalUrl))
            {
                try
                {
                    var client = _http.CreateClient();
                    client.Timeout = TimeSpan.FromSeconds(2);
                    using var stream = await client.GetStreamAsync($"{internalUrl}/api/home/images", ct);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        if (!string.Equals(Str(item, "key"), "login", StringComparison.OrdinalIgnoreCase)) continue;
                        var path = Str(item, "imagePath");
                        if (string.IsNullOrEmpty(path)) break;   // jamais personnalisée : image par défaut
                        var url = path.StartsWith("/media/", StringComparison.Ordinal) ? $"{publicUrl}{path}" : path;
                        item.TryGetProperty("framing", out var framing);
                        result = new LoginBackground(
                            url,
                            Str(item, "altText") ?? Default.Alt,
                            Frame(framing, "desktop", DefaultDesktop),
                            Frame(framing, "mobile", DefaultMobile),
                            true);
                        break;
                    }
                    _lastKnown = result;
                    _cache.Set(CacheKey, result, TimeSpan.FromMinutes(1));
                    return result;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("Fond de connexion indisponible ({Message}) : image par défaut.", ex.Message);
                }
            }
            if (_lastKnown != null) result = _lastKnown;   // Api injoignable : la dernière image connue, pas l'image par défaut
            _cache.Set(CacheKey, result, TimeSpan.FromSeconds(15));   // nouvel essai rapidement
            return result;
        }

        private static string? Str(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static FrameSetting Frame(JsonElement framing, string device, FrameSetting fallback)
        {
            if (framing.ValueKind != JsonValueKind.Object || !framing.TryGetProperty(device, out var f) || f.ValueKind != JsonValueKind.Object)
                return fallback;
            static double Num(JsonElement f, string n, double d, double min, double max)
                => f.TryGetProperty(n, out var v) && v.TryGetDouble(out var x) ? Math.Clamp(x, min, max) : d;
            return new FrameSetting(Num(f, "x", fallback.X, 0, 100), Num(f, "y", fallback.Y, 0, 100), Num(f, "zoom", fallback.Zoom, 1, 4));
        }
    }
}
