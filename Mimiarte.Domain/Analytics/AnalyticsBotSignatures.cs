using System;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Analytics
{
    /// <summary>
    /// Compléments du filtre robots (Min's, Telegram 25/12/2026 04:40 : « on peut pas eviter de compter les visite de bot ? »).
    /// S'AJOUTE à <see cref="AnalyticsExclusion"/> sans rien y changer : n'est consulté que si la visite n'est pas déjà
    /// écartée (équipe, admin, robot connu). Raison renvoyée : <see cref="AnalyticsExclusion.Robot"/>.
    ///
    /// 1. Robots d'aperçu de liens et agents Meta écrits en toutes lettres (même ceux déjà pris par « bot ») : la liste se
    ///    lit ici sans dépendre d'un motif générique.
    /// 2. Navigateur headless annoncé dans l'en-tête des indices client (Sec-CH-UA « HeadlessChrome ») alors que le
    ///    user-agent se fait passer pour un Chrome ordinaire.
    ///
    /// Les navigateurs intégrés des applications (Instagram, FBAN, FB_IAB, FBAV, Pinterest/, Snapchat, LinkedInApp, Twitter)
    /// ne sont JAMAIS des robots : ce sont les clients des pubs (fiche « stats sans robots ni équipe », 23/12). D'où
    /// « pinterestbot » et non « pinterest », et aucun motif « snapchat ».
    /// </summary>
    public static class AnalyticsBotSignatures
    {
        private static readonly Regex PreviewAgents = new(
            // Meta (aperçus, catalogue, robots d'IA)
            @"facebookexternalhit|facebot|facebookcatalog|meta-externalagent|meta-externalfetcher|meta-webindexer|" +
            // autres aperçus de liens
            @"twitterbot|slackbot|slack-imgproxy|linkedinbot|whatsapp|telegrambot|discordbot|skypeuripreview|" +
            @"pinterestbot|redditbot|bitlybot|iframely|embedly|cardyb|mastodon/|kakaotalk-scrap|vkshare|google-pagerenderer|" +
            // Google hors moteur (inspection, publicité, lecture)
            @"google-inspectiontool|adsbot-google|mediapartners-google|google-adwords|google-read-aloud|googleother|" +
            @"storebot-google|apis-google|feedfetcher-google|google-site-verification|" +
            // navigateurs sans écran et outils de capture
            @"headlesschrome|headless|phantomjs|slimerjs|cypress|scrapy|httrack|libwww|" +
            @"apache-httpclient|guzzle|zgrab|masscan|nuclei",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Robot d'aperçu, agent Meta ou navigateur headless reconnu à son user-agent ou à Sec-CH-UA.</summary>
        public static bool IsBot(string? userAgent, string? clientHintsUa) =>
            (!string.IsNullOrEmpty(userAgent) && PreviewAgents.IsMatch(userAgent))
            || (!string.IsNullOrEmpty(clientHintsUa) && clientHintsUa.Contains("HeadlessChrome", StringComparison.OrdinalIgnoreCase));

        /// <summary><see cref="AnalyticsExclusion.Robot"/> si reconnu, sinon null (la visite reste comptée).</summary>
        public static string? Reason(string? userAgent, string? clientHintsUa) =>
            IsBot(userAgent, clientHintsUa) ? AnalyticsExclusion.Robot : null;
    }
}
