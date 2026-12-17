namespace Mimiarte.Dal.Entities
{
    /// <summary>Avis client (table « reviews »). Voir Mimiarte.Domain.Reviews.Review pour le sens de chaque champ.</summary>
    public partial class Review
    {
        public int Id { get; set; }
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int? CustomerId { get; set; }
        public string? UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public int ArtworkId { get; set; }
        public string ArtworkSlug { get; set; } = string.Empty;
        public string ArtworkTitle { get; set; } = string.Empty;
        public string? ArtworkImage { get; set; }
        public string? FinishLabel { get; set; }
        public string? SizeLabel { get; set; }
        public int Rating { get; set; }
        public string? Title { get; set; }
        public string Body { get; set; } = string.Empty;
        public string AuthorFirstName { get; set; } = string.Empty;
        public string? AuthorLastInitial { get; set; }
        public string? City { get; set; }
        public bool PublicationConsent { get; set; }
        public DateTime? ConsentAt { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? RejectReason { get; set; }
        public string? RejectNote { get; set; }
        public DateTime? ModeratedAt { get; set; }
        public string? ModeratedBy { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? Reply { get; set; }
        public DateTime? ReplyAt { get; set; }
        public string? ReplyBy { get; set; }
        public DateTime? ExperienceAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        public virtual Order? Order { get; set; }
        public virtual ICollection<ReviewPhoto> Photos { get; set; } = new List<ReviewPhoto>();
        public virtual ICollection<ReviewReport> Reports { get; set; } = new List<ReviewReport>();
        public virtual ICollection<ReviewEvent> Events { get; set; } = new List<ReviewEvent>();
    }

    /// <summary>Photo d'un avis (table « review_photos »).</summary>
    public partial class ReviewPhoto
    {
        public int Id { get; set; }
        public int ReviewId { get; set; }
        public string Url { get; set; } = string.Empty;
        public bool Hidden { get; set; }
        public int SortOrder { get; set; }
        public DateTime CreatedAt { get; set; }

        public virtual Review? Review { get; set; }
    }

    /// <summary>Signalement d'un avis (table « review_reports »).</summary>
    public partial class ReviewReport
    {
        public int Id { get; set; }
        public int ReviewId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? Details { get; set; }
        public string? Email { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? HandledAt { get; set; }
        public string? HandledBy { get; set; }
        public string? Resolution { get; set; }

        public virtual Review? Review { get; set; }
    }

    /// <summary>Historique d'un avis (table « review_events ») : jamais modifié, seulement complété.</summary>
    public partial class ReviewEvent
    {
        public long Id { get; set; }
        public int ReviewId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Action { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;

        public virtual Review? Review { get; set; }
    }
}
