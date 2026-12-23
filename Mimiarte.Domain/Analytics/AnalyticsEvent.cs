namespace Mimiarte.Domain.Analytics
{
    /// <summary>
    /// Une page vue ou un événement (vue d'œuvre, ajout au panier, paiement, achat) de la mesure d'audience maison.
    /// Aucune donnée personnelle : ni cookie, ni adresse IP, ni identifiant durable.
    /// Le visiteur est un empreinte du jour (SHA-256 du sel quotidien + IP + navigateur), impossible à relier d'un jour à l'autre.
    /// </summary>
    public class AnalyticsEvent
    {
        public long Id { get; set; }
        /// <summary>Instant de la visite (UTC).</summary>
        public DateTime OccurredAt { get; set; }
        /// <summary>Jour de la visite à l'heure de Paris (sert aux regroupements par jour).</summary>
        public DateOnly Day { get; set; }
        /// <summary>« page » ou « event ».</summary>
        public string Kind { get; set; } = AnalyticsKinds.Page;
        /// <summary>Nom de l'événement (null pour une page vue). Voir <see cref="AnalyticsEventNames"/>.</summary>
        public string? Name { get; set; }
        public string Path { get; set; } = "/";
        public string? ArtworkSlug { get; set; }
        public string? ExhibitionSlug { get; set; }
        /// <summary>Canal d'arrivée de la visite (voir <see cref="TrafficChannels"/>).</summary>
        public string Channel { get; set; } = TrafficChannels.Direct;
        public string? ReferrerDomain { get; set; }
        public string? UtmSource { get; set; }
        public string? UtmMedium { get; set; }
        public string? UtmCampaign { get; set; }
        /// <summary>Code pays ISO à 2 lettres, « LOCAL » pour un réseau local, null si inconnu.</summary>
        public string? Country { get; set; }
        /// <summary>mobile, tablette ou ordinateur.</summary>
        public string? Device { get; set; }
        /// <summary>Langue du navigateur (ex. « fr »).</summary>
        public string? Language { get; set; }
        /// <summary>Empreinte du visiteur, valable une seule journée.</summary>
        public string VisitorHash { get; set; } = string.Empty;
        /// <summary>Visite approximative : pages vues d'un même visiteur sans pause de plus de 30 minutes.</summary>
        public Guid SessionId { get; set; }
        /// <summary>Montant (achat), en euros.</summary>
        public decimal? Value { get; set; }
    }

    public static class AnalyticsKinds
    {
        public const string Page = "page";
        public const string Event = "event";
        /// <summary>
        /// Page vue NON comptée (robot, équipe, administration) : gardée pour le compteur « exclus » seulement,
        /// raison dans Name (voir <see cref="AnalyticsExclusion"/>). Jamais dans les visiteurs, pages, sources ni l'entonnoir.
        /// </summary>
        public const string Excluded = "exclu";
    }

    /// <summary>Événements reconnus (les autres sont ignorés).</summary>
    public static class AnalyticsEventNames
    {
        public const string ArtworkView = "artwork_view";
        public const string AddToCart = "add_to_cart";
        public const string BeginCheckout = "begin_checkout";
        public const string Purchase = "purchase";

        public static readonly string[] All = { ArtworkView, AddToCart, BeginCheckout, Purchase };

        public static bool IsValid(string? name) => name != null && All.Contains(name);
    }

    public static class AnalyticsDevices
    {
        public const string Mobile = "mobile";
        public const string Tablet = "tablette";
        public const string Desktop = "ordinateur";

        /// <summary>Appareil déduit de la largeur d'écran (en pixels CSS).</summary>
        public static string? FromWidth(int? width) => width switch
        {
            null or <= 0 => null,
            < 768 => Mobile,
            < 1100 => Tablet,
            _ => Desktop,
        };
    }
}
