namespace Mimiarte.Dal.Entities
{
    /// <summary>
    /// Mesure d'audience maison : une page vue ou un événement. Sans cookie ni adresse IP :
    /// le visiteur est une empreinte valable un jour. Lignes purgées au-delà de 25 mois.
    /// </summary>
    public partial class AnalyticsHit
    {
        public long Id { get; set; }
        public DateTime OccurredAt { get; set; }
        public DateOnly Day { get; set; }
        public string Kind { get; set; } = "page";
        public string? Name { get; set; }
        public string Path { get; set; } = "/";
        public string? ArtworkSlug { get; set; }
        public string? ExhibitionSlug { get; set; }
        public string Channel { get; set; } = string.Empty;
        public string? ReferrerDomain { get; set; }
        public string? UtmSource { get; set; }
        public string? UtmMedium { get; set; }
        public string? UtmCampaign { get; set; }
        public string? Country { get; set; }
        public string? Device { get; set; }
        public string? Language { get; set; }
        public string VisitorHash { get; set; } = string.Empty;
        public Guid SessionId { get; set; }
        public decimal? Value { get; set; }
    }

    /// <summary>Sel secret du jour pour l'empreinte des visiteurs (une seule ligne : celle du jour en cours).</summary>
    public partial class AnalyticsSalt
    {
        public DateOnly Day { get; set; }
        public byte[] Salt { get; set; } = Array.Empty<byte>();
    }
}
