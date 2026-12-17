namespace Mimiarte.Api.Services.Analytics
{
    /// <summary>Réglages de la fréquentation (section « Analytics » d'appsettings).</summary>
    public class AnalyticsOptions
    {
        public const string Section = "Analytics";

        /// <summary>Base GeoIP au format MMDB (DB-IP « IP to Country Lite »), HORS du dépôt. Vide ou absente : pays inconnu.</summary>
        public string? GeoIpPath { get; set; }

        /// <summary>Identifiant de mesure Google Analytics 4 (G-XXXXXXX). Vide : Google Analytics n'est jamais chargé.</summary>
        public string? GoogleMeasurementId { get; set; }

        /// <summary>
        /// Identifiant du projet Microsoft Clarity (enregistrements de sessions, cartes de chaleur ; choix de l'utilisateur,
        /// 2026-12-17). Chargé comme Google Analytics : seulement après « Accepter », jamais pour l'équipe. Vide : jamais chargé.
        /// </summary>
        public string? ClarityProjectId { get; set; }

        /// <summary>Domaine du site (ex. mimiarte.com) : ses liens internes ne comptent pas comme référent. Vide : domaine de la requête.</summary>
        public string? SiteHost { get; set; }

        /// <summary>Durée de conservation des mesures, en mois (CNIL : 25 mois au plus).</summary>
        public int RetentionMonths { get; set; } = 25;

        /// <summary>Fuseau des journées (regroupement par jour, empreinte quotidienne).</summary>
        public string TimeZone { get; set; } = "Europe/Paris";
    }
}
