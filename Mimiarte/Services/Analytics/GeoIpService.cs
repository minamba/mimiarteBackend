using System.Net;
using System.Net.Sockets;
using MaxMind.Db;
using Microsoft.Extensions.Options;

namespace Mimiarte.Api.Services.Analytics
{
    /// <summary>
    /// Pays d'une adresse IP, d'après une base locale au format MMDB (DB-IP « IP to Country Lite », licence CC BY 4.0).
    /// L'adresse IP n'est jamais conservée : seul le code pays est gardé.
    /// Si la base est absente ou illisible, le pays reste inconnu (aucune erreur).
    /// </summary>
    public sealed class GeoIpService : IDisposable
    {
        public const string Local = "LOCAL";
        public const string Attribution = "Géolocalisation : DB-IP, CC BY 4.0";

        private volatile Reader? _reader;
        private readonly object _gate = new();
        private readonly ILogger<GeoIpService> _logger;

        /// <summary>
        /// Emplacement de la base : Analytics:GeoIpPath, sinon (par défaut) un dossier « _geoip » à côté des fichiers privés
        /// (Storage:PrivatePath, persistant sur le serveur), où GeoIpUpdater la télécharge et la tient à jour chaque mois.
        /// </summary>
        public string Path { get; private set; }

        /// <summary>Dernier problème rencontré (téléchargement, écriture, lecture) : affiché dans l'admin. Null si tout va bien.</summary>
        public string? LastProblem { get; set; }

        /// <summary>Date de la dernière tentative de téléchargement (UTC), pour l'admin.</summary>
        public DateTime? LastAttemptAt { get; set; }

        /// <summary>Dossier de secours quand l'emplacement prévu n'est pas accessible en écriture (le fichier y est retéléchargé).</summary>
        public void UseFallbackPath(string path) => Path = path;

        public GeoIpService(IOptions<AnalyticsOptions> options, IConfiguration config, IWebHostEnvironment env, ILogger<GeoIpService> logger)
        {
            _logger = logger;
            var configured = options.Value.GeoIpPath;
            var root = config["Storage:PrivatePath"];
            Path = !string.IsNullOrWhiteSpace(configured) ? configured
                : System.IO.Path.Combine(string.IsNullOrWhiteSpace(root) ? System.IO.Path.Combine(env.ContentRootPath, "App_Data") : root,
                    "_geoip", "dbip-country-lite.mmdb");
            if (File.Exists(Path)) Reload();
            else _logger.LogInformation("Fréquentation : base GeoIP pas encore téléchargée ({Path}) ; pays inconnus en attendant.", Path);
        }

        /// <summary>(Re)charge la base depuis Path (après un téléchargement). False si illisible.</summary>
        public bool Reload()
        {
            try
            {
                var fresh = new Reader(Path, FileAccessMode.Memory);
                Reader? old;
                lock (_gate) { old = _reader; _reader = fresh; }
                old?.Dispose();
                _logger.LogInformation("Fréquentation : base GeoIP chargée ({Type}, {Date:d}).", fresh.Metadata.DatabaseType, fresh.Metadata.BuildDate);
                LastProblem = null;
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Fréquentation : base GeoIP illisible ({Path}), pays inconnus.", Path);
                LastProblem = $"fichier illisible ({ex.Message})";
                return false;
            }
        }

        /// <summary>
        /// Pays du visiteur d'une requête : en-tête posé par le proxy (Cloudflare…) s'il existe, sinon la base, avec la
        /// VRAIE adresse du visiteur (derrière Traefik / nginx, celle transmise par le proxy).
        /// </summary>
        public string? CountryOf(HttpContext http)
        {
            foreach (var header in new[] { "CF-IPCountry", "X-Country-Code" })
            {
                var value = http.Request.Headers[header].ToString().Trim().ToUpperInvariant();
                if (value.Length == 2 && char.IsLetter(value[0]) && char.IsLetter(value[1]) && value is not ("XX" or "T1")) return value;
            }
            return CountryOf(AnalyticsCollector.ClientIp(http));
        }

        public bool Available => _reader != null;

        /// <summary>Code ISO à 2 lettres, « LOCAL » pour un réseau local, null si inconnu.</summary>
        public string? CountryOf(IPAddress? ip)
        {
            if (ip == null) return null;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IsLocal(ip)) return Local;
            var reader = _reader;
            if (reader == null) return null;
            try
            {
                var data = reader.Find<Dictionary<string, object>>(ip);
                if (data != null && data.TryGetValue("country", out var country) && country is Dictionary<string, object> c
                    && c.TryGetValue("iso_code", out var iso) && iso is string code && code.Length == 2)
                    return code.ToUpperInvariant();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Fréquentation : recherche GeoIP impossible.");
            }
            return null;
        }

        /// <summary>Adresse de boucle locale, réseau privé ou lien local.</summary>
        public static bool IsLocal(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                return b[0] == 10
                    || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                    || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 169 && b[1] == 254)
                    || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // CGNAT
                    || b[0] == 0;
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return true;
                var b = ip.GetAddressBytes();
                return (b[0] & 0xFE) == 0xFC;   // fc00::/7, adresses locales uniques
            }
            return false;
        }

        public void Dispose() => _reader?.Dispose();
    }
}
