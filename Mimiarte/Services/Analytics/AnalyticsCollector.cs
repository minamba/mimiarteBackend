using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Analytics;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Services.Analytics
{
    /// <summary>Données envoyées par le site à chaque page vue ou événement.</summary>
    public class AnalyticsHitRequest
    {
        /// <summary>« page » (défaut) ou « event ».</summary>
        public string? Type { get; set; }
        /// <summary>Nom de l'événement : artwork_view, add_to_cart, begin_checkout, purchase.</summary>
        public string? Name { get; set; }
        public string? Path { get; set; }
        /// <summary>document.referrer, envoyé seulement à l'arrivée sur le site.</summary>
        public string? Referrer { get; set; }
        public string? UtmSource { get; set; }
        public string? UtmMedium { get; set; }
        public string? UtmCampaign { get; set; }
        public int? ScreenWidth { get; set; }
        public string? Language { get; set; }
        /// <summary>Première page vue depuis l'arrivée sur le site.</summary>
        public bool Landing { get; set; }
        /// <summary>Œuvre concernée par l'événement (ajout au panier…).</summary>
        public string? Slug { get; set; }
        /// <summary>Montant (achat), en euros.</summary>
        public decimal? Value { get; set; }
        /// <summary>Appareil de l'équipe (drapeau « mimiarte.appareil-equipe » du site) : page gardée à part, jamais comptée.</summary>
        public bool Staff { get; set; }
        /// <summary>Navigateur piloté par un programme (navigator.webdriver) : robot, gardé à part.</summary>
        public bool Automated { get; set; }
    }

    /// <summary>
    /// Transforme une requête du site en ligne de mesure : filtre les robots et l'équipe, calcule l'empreinte du jour,
    /// la visite, le canal, le pays et l'appareil. L'adresse IP et le navigateur ne sont jamais enregistrés.
    /// </summary>
    public class AnalyticsCollector
    {
        private static readonly Regex SlugPattern = new(@"^[a-z0-9][a-z0-9\-]{0,159}$", RegexOptions.Compiled);
        private static readonly Regex LanguagePattern = new(@"^[a-z]{2,3}(-[a-z0-9]{2,4})?$", RegexOptions.Compiled);
        private static readonly Regex TokenPattern = new(@"^[A-Za-z0-9_]{20,}$", RegexOptions.Compiled);

        private readonly IAnalyticsRepository _repository;
        private readonly VisitorTracker _tracker;
        private readonly GeoIpService _geo;
        private readonly AnalyticsOptions _options;
        private readonly ILogger<AnalyticsCollector> _logger;

        public AnalyticsCollector(IAnalyticsRepository repository, VisitorTracker tracker, GeoIpService geo,
            IOptions<AnalyticsOptions> options, ILogger<AnalyticsCollector> logger)
        {
            _repository = repository;
            _tracker = tracker;
            _geo = geo;
            _options = options.Value;
            _logger = logger;
        }

        /// <summary>
        /// Enregistre la page vue ou l'événement. Renvoie false si la requête n'est pas comptée : robot, équipe ou
        /// administration (page vue gardée à part, Kind « exclu », voir <see cref="AnalyticsExclusion"/>), ou requête invalide.
        /// </summary>
        public async Task<bool> RecordAsync(AnalyticsHitRequest hit, HttpContext http, CancellationToken ct)
        {
            var userAgent = http.Request.Headers.UserAgent.ToString();
            var isEvent = string.Equals(hit.Type, AnalyticsKinds.Event, StringComparison.OrdinalIgnoreCase);
            if (isEvent && !AnalyticsEventNames.IsValid(hit.Name)) return false;

            var path = CleanPath(hit.Path);
            if (path == null) return false;

            var reason = AnalyticsExclusion.Reason(new AnalyticsExclusion.Signals(
                UserAgent: userAgent,
                HasAcceptLanguage: !string.IsNullOrWhiteSpace(http.Request.Headers.AcceptLanguage.ToString()),
                StaffUser: http.User.IsInRole(Utils.Roles.Admin) || http.User.IsInRole(Utils.Roles.SuperAdmin),
                StaffDevice: hit.Staff,
                Automated: hit.Automated,
                IsPage: !isEvent,
                ScreenWidth: hit.ScreenWidth,
                Language: hit.Language,
                Path: path));

            var nowUtc = DateTime.UtcNow;
            var day = DayOf(nowUtc, _options.TimeZone);
            var ip = ClientIp(http);
            var visitor = await _tracker.VisitorHashAsync(day, ip?.ToString() ?? "?", userAgent, ct);
            // Compléments robots (Min's, 25/12/2026) : agents Meta et aperçus de liens, headless (Sec-CH-UA),
            // rafale de visites d'un même lien utm. Consultés seulement si la visite n'est pas déjà écartée.
            reason ??= AnalyticsBotSignatures.Reason(userAgent, http.Request.Headers["Sec-CH-UA"].ToString());
            reason ??= AnalyticsBurstGuard.Shared.Check(!isEvent,
                AnalyticsBurstGuard.Key(hit.UtmSource, hit.UtmMedium, hit.UtmCampaign), $"{visitor}", nowUtc);

            if (reason != null)
            {
                // Pas compté, pas effacé : la page vue va dans le compteur à part (les événements exclus sont ignorés).
                // Aucune visite n'est ouverte ni prolongée (la visite d'un client n'est jamais mêlée à un robot).
                if (!isEvent) await AddSafelyAsync(new AnalyticsEvent
                {
                    OccurredAt = nowUtc,
                    Day = day,
                    Kind = AnalyticsKinds.Excluded,
                    Name = reason,
                    Path = path,
                    Channel = TrafficChannels.Direct,
                    Country = CountryOf(http, ip),
                    Device = AnalyticsDevices.FromWidth(hit.ScreenWidth),
                    Language = CleanLanguage(hit.Language),
                    VisitorHash = visitor,
                    SessionId = Guid.Empty,
                }, ct);
                return false;
            }

            var siteHost = string.IsNullOrWhiteSpace(_options.SiteHost) ? http.Request.Host.Host : _options.SiteHost;
            var utmSource = Clip(hit.UtmSource, 100);
            var utmMedium = Clip(hit.UtmMedium, 100);
            var utmCampaign = Clip(hit.UtmCampaign, 150);
            var source = TrafficChannels.Classify(hit.Landing ? hit.Referrer : null, utmSource, utmMedium, siteHost);
            var session = _tracker.Touch(visitor, hit.Landing && !isEvent, source, utmSource, utmMedium, utmCampaign, nowUtc);

            var (artwork, exhibition) = SlugsOf(path);
            if (isEvent)
            {
                var slug = hit.Slug?.Trim().ToLowerInvariant();
                artwork = slug != null && SlugPattern.IsMatch(slug) ? slug : null;
                exhibition = null;
            }

            return await AddSafelyAsync(new AnalyticsEvent
            {
                OccurredAt = nowUtc,
                Day = day,
                Kind = isEvent ? AnalyticsKinds.Event : AnalyticsKinds.Page,
                Name = isEvent ? hit.Name : null,
                Path = path,
                ArtworkSlug = artwork,
                ExhibitionSlug = exhibition,
                Channel = session.Source.Channel,
                ReferrerDomain = Clip(session.Source.Domain, 120),
                UtmSource = session.UtmSource,
                UtmMedium = session.UtmMedium,
                UtmCampaign = session.UtmCampaign,
                Country = CountryOf(http, ip),
                Device = AnalyticsDevices.FromWidth(hit.ScreenWidth),
                Language = CleanLanguage(hit.Language),
                VisitorHash = visitor,
                SessionId = session.Id,
                Value = isEvent && hit.Value is > 0 and < 1_000_000 ? Math.Round(hit.Value.Value, 2) : null,
            }, ct);
        }

        private async Task<bool> AddSafelyAsync(AnalyticsEvent e, CancellationToken ct)
        {
            try
            {
                await _repository.AddAsync(e, ct);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // La mesure ne doit jamais gêner la visite : on journalise et on continue.
                _logger.LogWarning(ex, "Fréquentation : enregistrement impossible.");
                return false;
            }
        }

        public static bool IsBot(string? userAgent) => AnalyticsExclusion.IsBotUserAgent(userAgent);

        /// <summary>Pages de l'équipe et de connexion : jamais comptées.</summary>
        public static bool IsExcluded(string path) => AnalyticsExclusion.IsExcludedPath(path);

        /// <summary>
        /// Chemin sans paramètres ni ancre (ils peuvent contenir des jetons ou des adresses e-mail),
        /// et sans segment ressemblant à un jeton (lien de suivi de commande…).
        /// </summary>
        public static string? CleanPath(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var path = raw.Trim();
            var cut = path.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) path = path[..cut];
            if (!path.StartsWith('/')) return null;
            if (path.Contains('@')) return null;
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => Guid.TryParse(s, out _) || (TokenPattern.IsMatch(s) && s.Any(char.IsDigit)) ? ":jeton" : s);
            path = "/" + string.Join('/', segments);
            if (path.Length > 1 && path.EndsWith('/')) path = path.TrimEnd('/');
            path = path.ToLowerInvariant();
            return path.Length > 300 ? path[..300] : path;
        }

        private static readonly HashSet<string> LanguagePrefixes = new() { "en", "de", "es", "it", "ar", "zh" };

        public static (string? Artwork, string? Exhibition) SlugsOf(string path)
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            // Préfixe de langue (/en/artworks/x) : même œuvre que /artworks/x.
            if (parts.Length == 3 && LanguagePrefixes.Contains(parts[0])) parts = parts[1..];
            if (parts.Length == 2 && SlugPattern.IsMatch(parts[1]))
            {
                if (parts[0] == "artworks") return (parts[1], null);
                if (parts[0] == "expositions") return (null, parts[1]);
            }
            return (null, null);
        }

        public static DateOnly DayOf(DateTime utc, string? timeZone)
        {
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timeZone) ? "Europe/Paris" : timeZone);
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, tz));
            }
            catch (Exception)
            {
                return DateOnly.FromDateTime(utc);
            }
        }

        private string? CountryOf(HttpContext http, IPAddress? ip)
        {
            // En-tête posé par le proxy (Cloudflare, Traefik…) s'il existe.
            foreach (var header in new[] { "CF-IPCountry", "X-Country-Code" })
            {
                var value = http.Request.Headers[header].ToString().Trim().ToUpperInvariant();
                if (value.Length == 2 && char.IsLetter(value[0]) && char.IsLetter(value[1]) && value is not ("XX" or "T1")) return value;
            }
            return _geo.CountryOf(ip);
        }

        /// <summary>
        /// Adresse du visiteur. Derrière un proxy local (Traefik, nginx…), l'adresse transmise par celui-ci ;
        /// les en-têtes ne sont crus que si la connexion vient d'un réseau local (le proxy lui-même).
        /// </summary>
        public static IPAddress? ClientIp(HttpContext http)
        {
            var remote = http.Connection.RemoteIpAddress;
            if (remote != null && !GeoIpService.IsLocal(remote)) return remote;
            foreach (var header in new[] { "CF-Connecting-IP", "X-Real-IP", "X-Forwarded-For" })
            {
                var first = http.Request.Headers[header].ToString().Split(',')[0].Trim();
                if (IPAddress.TryParse(first, out var parsed)) return parsed;
            }
            return remote;
        }

        private static string? CleanLanguage(string? raw)
        {
            var lang = raw?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(lang)) return null;
            if (lang.Length > 10) lang = lang[..10];
            return LanguagePattern.IsMatch(lang) ? lang : null;
        }

        private static string? Clip(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var v = value.Trim();
            return (v.Length > max ? v[..max] : v).ToString(CultureInfo.InvariantCulture);
        }
    }
}
