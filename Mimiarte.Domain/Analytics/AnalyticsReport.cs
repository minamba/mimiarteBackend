namespace Mimiarte.Domain.Analytics
{
    /// <summary>Chiffres de fréquentation d'une période (jours à l'heure de Paris, bornes incluses).</summary>
    public class AnalyticsReport
    {
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public AnalyticsTotals Totals { get; set; } = new();
        public IReadOnlyList<AnalyticsDay> Days { get; set; } = Array.Empty<AnalyticsDay>();
        public IReadOnlyList<AnalyticsCount> Channels { get; set; } = Array.Empty<AnalyticsCount>();
        public IReadOnlyList<AnalyticsCount> Referrers { get; set; } = Array.Empty<AnalyticsCount>();
        public IReadOnlyList<AnalyticsCount> Countries { get; set; } = Array.Empty<AnalyticsCount>();
        public IReadOnlyList<AnalyticsCount> Devices { get; set; } = Array.Empty<AnalyticsCount>();
        public IReadOnlyList<AnalyticsCount> Campaigns { get; set; } = Array.Empty<AnalyticsCount>();
        public IReadOnlyList<AnalyticsPage> Pages { get; set; } = Array.Empty<AnalyticsPage>();
        public IReadOnlyList<AnalyticsItem> Artworks { get; set; } = Array.Empty<AnalyticsItem>();
        public IReadOnlyList<AnalyticsItem> Exhibitions { get; set; } = Array.Empty<AnalyticsItem>();
        public AnalyticsFunnel Funnel { get; set; } = new();
        /// <summary>Heures de la journée (0 à 23, heure de Paris) : visites commencées et pages vues à cette heure.</summary>
        public IReadOnlyList<AnalyticsHour> Hours { get; set; } = Array.Empty<AnalyticsHour>();
        /// <summary>Les dernières visites de la période, avec leur heure (anonymes : ni IP ni identité).</summary>
        public IReadOnlyList<AnalyticsVisit> RecentVisits { get; set; } = Array.Empty<AnalyticsVisit>();
        /// <summary>Pages vues NON comptées (robots, équipe, administration), gardées à part.</summary>
        public AnalyticsExcluded Excluded { get; set; } = new();
    }

    /// <summary>Compteur « robots / équipe exclus » : pages vues et visiteurs (empreinte du jour) écartés des chiffres.</summary>
    public class AnalyticsExcluded
    {
        public int Pageviews { get; set; }
        public int Visitors { get; set; }
        /// <summary>Par raison : robot, equipe, admin (Key = raison).</summary>
        public IReadOnlyList<AnalyticsExcludedReason> Reasons { get; set; } = Array.Empty<AnalyticsExcludedReason>();
    }

    public record AnalyticsExcludedReason(string Reason, int Pageviews, int Visitors);

    public record AnalyticsHour(int Hour, int Visits, int Pageviews);

    /// <summary>Une visite : heure d'arrivée (UTC), durée entre la 1re et la dernière page, pages vues, page d'arrivée…</summary>
    public record AnalyticsVisit(DateTime StartedAt, DateTime LastAt, int Pages, string LandingPath, string? Country, string? Device,
        string Channel, string? ReferrerDomain);

    public class AnalyticsTotals
    {
        /// <summary>Visiteurs uniques (un même visiteur revenu deux jours différents compte deux fois).</summary>
        public int Visitors { get; set; }
        public int Pageviews { get; set; }
        /// <summary>Visites (sessions approximatives).</summary>
        public int Visits { get; set; }
        /// <summary>Visites d'une seule page.</summary>
        public int Bounces { get; set; }
    }

    public record AnalyticsDay(DateOnly Day, int Visitors, int Pageviews);

    /// <summary>Une ligne de répartition : visiteurs et visites pour une clé (canal, pays, appareil, domaine…).</summary>
    public record AnalyticsCount(string? Key, int Visitors, int Visits);

    public record AnalyticsPage(string Path, int Pageviews, int Visitors);

    public record AnalyticsItem(string Slug, string? Title, int Views, int Visitors);

    /// <summary>Entonnoir : nombre de visites ayant atteint chaque étape.</summary>
    public class AnalyticsFunnel
    {
        public int ArtworkViews { get; set; }
        public int AddToCart { get; set; }
        public int BeginCheckout { get; set; }
        public int Purchases { get; set; }
        /// <summary>Somme des montants d'achat transmis (euros).</summary>
        public decimal Revenue { get; set; }
    }
}
