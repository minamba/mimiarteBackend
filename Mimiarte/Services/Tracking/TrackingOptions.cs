namespace Mimiarte.Api.Services.Tracking
{
    /// <summary>
    /// Section « Tracking » : clés des API de suivi des transporteurs (gratuites). Une clé vide = ce transporteur n'est
    /// pas suivi automatiquement (le client a le lien de suivi, l'admin garde la main). SECRETS : hors des fichiers en production.
    /// </summary>
    public class TrackingOptions
    {
        public const string SectionName = "Tracking";

        /// <summary>Relecture des colis expédiés, en heures.</summary>
        public int IntervalHours { get; set; } = 3;

        /// <summary>Colis expédié sans nouvelle depuis ce nombre de jours : « À vérifier » dans l'admin.</summary>
        public int StaleAfterDays { get; set; } = 10;

        /// <summary>
        /// Transporteurs connus suivis par simple lien (sans API accessible). Un nom absent de cette liste ET sans suivi
        /// automatique déclenche une alerte « nouveau transporteur » (conseil du support Printumo).
        /// </summary>
        public List<string> LinkOnlyCarriers { get; set; } = new() { "GLS", "DPD", "Dachser" };

        public DhlTrackingOptions Dhl { get; set; } = new();
        public OAuthTrackingOptions Ups { get; set; } = new() { BaseUrl = "https://onlinetools.ups.com" };
        public OAuthTrackingOptions FedEx { get; set; } = new() { BaseUrl = "https://apis.fedex.com" };
    }

    /// <summary>DHL « Shipment Tracking – Unified » (developer.dhl.com) : une seule clé (API Key).</summary>
    public class DhlTrackingOptions
    {
        public string BaseUrl { get; set; } = "https://api-eu.dhl.com";
        public string? ApiKey { get; set; }
    }

    /// <summary>UPS (developer.ups.com) et FedEx (developer.fedex.com) : application OAuth (Client ID + Client Secret).</summary>
    public class OAuthTrackingOptions
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string? ClientId { get; set; }
        public string? ClientSecret { get; set; }
        public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
    }
}
