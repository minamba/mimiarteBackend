using System.IO.Compression;
using MaxMind.Db;

namespace Mimiarte.Api.Services.Analytics
{
    /// <summary>
    /// TÉLÉCHARGE ET TIENT À JOUR LA BASE DES PAYS (DB-IP « IP to Country Lite », gratuite, licence CC BY 4.0, publiée
    /// chaque mois), sans rien à faire de la part de l'équipe. Au démarrage puis une fois par jour : si le fichier manque
    /// ou a plus de 35 jours, on prend celui du mois (ou du mois précédent s'il n'est pas encore publié), on vérifie qu'il
    /// se lit, puis on remplace l'ancien et GeoIpService le recharge. Un échec n'empêche rien : on garde l'ancienne base.
    /// </summary>
    public class GeoIpUpdater : BackgroundService
    {
        private static readonly TimeSpan MaxAge = TimeSpan.FromDays(35);
        private readonly GeoIpService _geo;
        private readonly IHttpClientFactory _http;
        private readonly ILogger<GeoIpUpdater> _logger;

        public GeoIpUpdater(GeoIpService geo, IHttpClientFactory http, ILogger<GeoIpUpdater> logger)
        {
            _geo = geo;
            _http = http;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(20), ct); } catch (OperationCanceledException) { return; }
            while (!ct.IsCancellationRequested)
            {
                try { await UpdateIfNeededAsync(ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning("Base des pays (GeoIP) non mise à jour : {Message}. Nouvel essai demain.", ex.Message);
                }
                try { await Task.Delay(TimeSpan.FromDays(1), ct); } catch (OperationCanceledException) { return; }
            }
        }

        private async Task UpdateIfNeededAsync(CancellationToken ct)
        {
            var target = _geo.Path;
            if (File.Exists(target) && DateTime.UtcNow - File.GetLastWriteTimeUtc(target) < MaxAge)
            {
                if (!_geo.Available) _geo.Reload();
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromMinutes(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mimiarte-GeoIP/1.0");

            var now = DateTime.UtcNow;
            foreach (var month in new[] { now, now.AddMonths(-1) })
            {
                var url = $"https://download.db-ip.com/free/dbip-country-lite-{month:yyyy-MM}.mmdb.gz";
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode) continue;

                var temp = target + ".download";
                await using (var gz = new GZipStream(await response.Content.ReadAsStreamAsync(ct), CompressionMode.Decompress))
                await using (var file = File.Create(temp))
                    await gz.CopyToAsync(file, ct);

                // Fichier vérifié avant de remplacer l'ancien.
                using (var check = new Reader(temp, FileAccessMode.Memory))
                    if (!check.Metadata.DatabaseType.Contains("Country", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"type de base inattendu : {check.Metadata.DatabaseType}");

                File.Move(temp, target, overwrite: true);
                _geo.Reload();
                _logger.LogInformation("Base des pays (GeoIP) mise à jour : {Month:yyyy-MM}.", month);
                return;
            }
            throw new HttpRequestException("aucun fichier DB-IP disponible pour ce mois ni le précédent");
        }
    }
}
