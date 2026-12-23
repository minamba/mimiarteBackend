using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Analytics
{
    /// <summary>
    /// Visites NON comptées dans la fréquentation (robots, équipe, administration), gardées à part dans un compteur
    /// « exclus » (demande de Min's, 23/12/2026 : les stats comptaient les robots et l'équipe).
    ///
    /// Règle (dans cet ordre, la première qui s'applique donne la raison) :
    /// 1. équipe : membre connecté (Admin/SuperAdmin) ou appareil marqué « mimiarte.appareil-equipe » (drapeau du site) ;
    /// 2. admin : page /admin, /auth ou /api (jamais une visite de client) ;
    /// 3. robot, d'après le navigateur annoncé (user-agent) : vide ou de moins de 20 caractères, ou robot connu
    ///    (facebookexternalhit, Googlebot, bingbot, aperçus de liens, navigateurs headless ou pilotés, outils en ligne de commande…) ;
    /// 4. robot, heuristique simple :
    ///    a. navigateur piloté par un programme (navigator.webdriver = true, signalé par le site : Puppeteer, Playwright,
    ///       Selenium, Chrome headless… même quand ils se présentent comme un Chrome ordinaire) ;
    ///    b. aucune langue préférée envoyée (en-tête Accept-Language absent : tous les vrais navigateurs l'envoient) ;
    ///    c. page vue sans largeur d'écran NI langue du navigateur (le site les envoie toujours depuis un vrai navigateur).
    /// </summary>
    public static class AnalyticsExclusion
    {
        public const string Robot = "robot";
        public const string Team = "equipe";
        public const string Admin = "admin";

        public static readonly string[] All = { Robot, Team, Admin };

        private static readonly Regex BotPattern = new(
            @"bot|crawl|spider|slurp|preview|scrap|fetch|monitor|uptime|headless|lighthouse|pagespeed|gtmetrix|" +
            @"facebookexternalhit|facebookcatalog|meta-external|whatsapp|telegram|discord|skype|embedly|quora|vkshare|" +
            @"curl|wget|python|java/|go-http|okhttp|axios|node-fetch|httpclient|postman|insomnia|" +
            @"phantom|selenium|puppeteer|playwright|ahrefs|semrush|mj12|petal|yandex|baidu|validator|feed|" +
            @"google-inspectiontool|googleother|bytespider|ccbot|chatgpt|gptbot|claude|perplexity|amazonbot|applebot|" +
            @"pingdom|statuscake|site24x7|datadog|newrelic|prerender|rendertron",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Robot reconnu à son user-agent seul (vide, trop court ou nom de robot connu).</summary>
        public static bool IsBotUserAgent(string? userAgent) =>
            string.IsNullOrWhiteSpace(userAgent) || userAgent.Length < 20 || BotPattern.IsMatch(userAgent);

        /// <summary>Pages de l'équipe et de connexion : jamais comptées.</summary>
        public static bool IsExcludedPath(string path) =>
            path == "/admin" || path.StartsWith("/admin/") || path.StartsWith("/auth/") || path == "/auth" || path.StartsWith("/api/");

        /// <summary>Ce que l'on sait d'une requête de mesure, pour décider si elle est comptée.</summary>
        public sealed record Signals(
            string? UserAgent,
            bool HasAcceptLanguage,
            bool StaffUser,
            bool StaffDevice,
            bool Automated,
            bool IsPage,
            int? ScreenWidth,
            string? Language,
            string? Path);

        /// <summary>Raison de l'exclusion (<see cref="Team"/>, <see cref="Admin"/>, <see cref="Robot"/>), ou null : visite comptée.</summary>
        public static string? Reason(Signals s)
        {
            if (s.StaffUser || s.StaffDevice) return Team;
            if (s.Path != null && IsExcludedPath(s.Path)) return Admin;
            if (IsBotUserAgent(s.UserAgent)) return Robot;
            if (s.Automated) return Robot;
            if (!s.HasAcceptLanguage) return Robot;
            if (s.IsPage && (s.ScreenWidth is null or <= 0) && string.IsNullOrWhiteSpace(s.Language)) return Robot;
            return null;
        }
    }
}
