namespace Mimiarte.Dal.Entities
{
    /// <summary>Publication du planning des réseaux (voir Mimiarte.Domain.Social.SocialPost).</summary>
    public partial class SocialPostRow
    {
        public int Id { get; set; }
        public string Network { get; set; } = "instagram";
        public string Kind { get; set; } = "Post";
        public string Title { get; set; } = string.Empty;
        public DateTime ScheduledAtUtc { get; set; }
        public int? ArtworkId { get; set; }
        public string MediaUrlsJson { get; set; } = "[]";
        public string Caption { get; set; } = string.Empty;
        public string Hashtags { get; set; } = string.Empty;
        public string? Label { get; set; }
        public string? Owner { get; set; }
        public string? Reference { get; set; }
        public string? Notes { get; set; }
        public string Status { get; set; } = "Brouillon";
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAtUtc { get; set; }
        public string? ApprovedHash { get; set; }
        public string? ContainerId { get; set; }
        public string? IgMediaId { get; set; }
        public string? Permalink { get; set; }
        public string? LastError { get; set; }
        public string? PreviousError { get; set; }
        public int Attempts { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public DateTime? PublishingStartedAtUtc { get; set; }
    }

    /// <summary>Journal d'une publication (transitions, appels Meta, erreurs exactes).</summary>
    public partial class SocialPostEventRow
    {
        public long Id { get; set; }
        public int PostId { get; set; }
        public DateTime AtUtc { get; set; }
        public string By { get; set; } = string.Empty;
        public string? FromStatus { get; set; }
        public string? ToStatus { get; set; }
        public string Detail { get; set; } = string.Empty;
    }

    /// <summary>Étiquette du planning (Exclu, Nouvelle collection, Coulisses, Œuvre du jour…).</summary>
    public partial class SocialLabelRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Color { get; set; } = "#888888";
    }

    /// <summary>Relevé quotidien des abonnés (un par réseau et par jour).</summary>
    public partial class SocialFollowerSnapshotRow
    {
        public string Network { get; set; } = "instagram";
        public DateOnly Day { get; set; }
        public long Followers { get; set; }
        public DateTime TakenAtUtc { get; set; }
    }

    /// <summary>Dernières stats relevées d'une publication du réseau (stories gardées après 24 h).</summary>
    public partial class SocialMediaSnapshotRow
    {
        public string Network { get; set; } = "instagram";
        public string MediaId { get; set; } = string.Empty;
        public string? ProductType { get; set; }
        public string? MediaType { get; set; }
        public string? Caption { get; set; }
        public string? Permalink { get; set; }
        public DateTime? PublishedAtUtc { get; set; }
        public string MetricsJson { get; set; } = "{}";
        public byte[]? Thumbnail { get; set; }
        public string? ThumbnailType { get; set; }
        public DateTime TakenAtUtc { get; set; }
    }
}
