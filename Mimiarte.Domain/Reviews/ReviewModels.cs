namespace Mimiarte.Domain.Reviews
{
    /// <summary>
    /// UN AVIS CLIENT (art. L111-7-2 et D111-16 s. du Code de la consommation). Il est TOUJOURS rattaché à une commande
    /// LIVRÉE et à une œuvre de cette commande : seul un vrai acheteur peut en écrire un (« Achat vérifié »), et il n'y a
    /// qu'un avis par œuvre et par commande (index unique en base). L'œuvre, sa finition et le format sont copiés au dépôt.
    /// </summary>
    public class Review
    {
        public int Id { get; set; }

        // Commande et client (vérification d'achat)
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int? CustomerId { get; set; }
        public string? UserId { get; set; }
        /// <summary>Adresse de la commande : jamais publiée, sert à l'équipe.</summary>
        public string Email { get; set; } = string.Empty;

        // Œuvre achetée (copiée au dépôt)
        public int ArtworkId { get; set; }
        public string ArtworkSlug { get; set; } = string.Empty;
        public string ArtworkTitle { get; set; } = string.Empty;
        public string? ArtworkImage { get; set; }
        public string? FinishLabel { get; set; }
        public string? SizeLabel { get; set; }

        // Contenu
        public int Rating { get; set; }
        public string? Title { get; set; }
        public string Body { get; set; } = string.Empty;
        /// <summary>Prénom tel que publié.</summary>
        public string AuthorFirstName { get; set; } = string.Empty;
        /// <summary>Initiale du nom (une lettre, sans point).</summary>
        public string? AuthorLastInitial { get; set; }
        public string? City { get; set; }
        /// <summary>Consentement à la publication du prénom, de l'initiale et des photos (obligatoire au dépôt).</summary>
        public bool PublicationConsent { get; set; }
        public DateTime? ConsentAt { get; set; }

        // Modération
        public string Status { get; set; } = ReviewStatuses.Pending;
        /// <summary>Code du motif de refus (<see cref="ReviewRejectReasons"/>), communiqué à l'auteur.</summary>
        public string? RejectReason { get; set; }
        /// <summary>Précision facultative de l'équipe, montrée à l'auteur avec le motif.</summary>
        public string? RejectNote { get; set; }
        public DateTime? ModeratedAt { get; set; }
        public string? ModeratedBy { get; set; }
        public DateTime? PublishedAt { get; set; }

        // Réponse publique de Mimiarte
        public string? Reply { get; set; }
        public DateTime? ReplyAt { get; set; }
        public string? ReplyBy { get; set; }

        // Dates (UTC)
        /// <summary>Date de l'expérience : la livraison de la commande.</summary>
        public DateTime? ExperienceAt { get; set; }
        /// <summary>Date de l'avis (premier dépôt).</summary>
        public DateTime CreatedAt { get; set; }
        /// <summary>Dernière modification par l'auteur (null s'il n'a jamais modifié).</summary>
        public DateTime? UpdatedAt { get; set; }

        public List<ReviewPhoto> Photos { get; set; } = new();
        public List<ReviewReport> Reports { get; set; } = new();
        public List<ReviewEvent> Events { get; set; } = new();

        /// <summary>« Camille E. » : ce qui est publié.</summary>
        public string AuthorDisplay => ReviewRules.DisplayName(AuthorFirstName, AuthorLastInitial);

        public int OpenReports => Reports.Count(r => r.HandledAt == null);
    }

    /// <summary>Une photo de l'œuvre chez le client (WebP compressé par le navigateur, format réel vérifié par le serveur).</summary>
    public class ReviewPhoto
    {
        public int Id { get; set; }
        public int ReviewId { get; set; }
        public string Url { get; set; } = string.Empty;
        /// <summary>Masquée par l'équipe (données personnelles, visage…) : jamais montrée au public.</summary>
        public bool Hidden { get; set; }
        public int SortOrder { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Un signalement d'avis par un visiteur (bouton « Signaler cet avis »).</summary>
    public class ReviewReport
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
    }

    /// <summary>Historique d'un avis : dépôt, modifications, décisions de modération, réponse, photos, signalements.</summary>
    public class ReviewEvent
    {
        public long Id { get; set; }
        public int ReviewId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Action { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
    }

    /// <summary>Ce que l'auteur envoie (formulaire « Donner votre avis »).</summary>
    public record ReviewInput(int Rating, string? Title, string? Body, string? City, bool Consent);

    /// <summary>Note moyenne, nombre d'avis et répartition 5 → 1 étoiles (avis publiés).</summary>
    public record ReviewSummary(double Average, int Count, IReadOnlyDictionary<int, int> Distribution)
    {
        public static readonly ReviewSummary Empty = new(0, 0, ReviewRules.EmptyDistribution());
    }

    /// <summary>Recherche publique : filtre de note, avec photos, œuvre, tri (recent, best, worst), pagination.</summary>
    public record PublicReviewSearch(int? Rating, bool WithPhotos, int? ArtworkId, string Sort, int Page, int PageSize);

    public record PublicReviewPage(IReadOnlyList<Review> Items, int Found, ReviewSummary Summary);

    /// <summary>Recherche admin : statut (en_attente, publie, refuse, signale), note, texte, pagination.</summary>
    public record AdminReviewSearch(string? Status, int? Rating, string? Query, int Page, int PageSize);

    public record AdminReviewStats(double Average, int Published, int Pending, int Reported, int Rejected);

    public record AdminReviewPage(IReadOnlyList<Review> Items, int Found, AdminReviewStats Stats);

    /// <summary>Œuvre actuelle (le titre et l'adresse de la page peuvent avoir changé depuis l'achat).</summary>
    public record ReviewArtworkRef(int Id, string Slug, string Title, string? Image, bool Published);
}
