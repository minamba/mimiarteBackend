namespace Mimiarte.Domain.Models
{
    public class Artwork
    {
        public int Id { get; set; }
        public int CollectionId { get; set; }
        public string? CollectionSlug { get; set; }   // lecture seule
        public string? CollectionName { get; set; }   // lecture seule
        public string? Slug { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Technique { get; set; }
        public decimal? Price { get; set; }
        public bool IsPublished { get; set; }
        /// <summary>Lecture seule : la collection de l'œuvre est en ligne. Faux : l'œuvre est cachée du public et invendable.</summary>
        public bool CollectionPublished { get; set; } = true;
        /// <summary>Visible et vendable sur le site public : l'œuvre ET sa collection sont en ligne.</summary>
        public bool IsOnSite => IsPublished && CollectionPublished;
        public int? SortOrder { get; set; }
        public string? ImagePath { get; set; }
        public string? ImageAlt { get; set; }
        public string? ImageFraming { get; set; }
        public int? ImageWidth { get; set; }
        public int? ImageHeight { get; set; }

        // Fichier d'impression HD (stockage privé, jamais publié) : envoyé au fournisseur par lien temporaire.
        public string? PrintFilePath { get; set; }
        public int? PrintWidth { get; set; }
        public int? PrintHeight { get; set; }
        public long? PrintBytes { get; set; }
        public DateTime? CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        /// <summary>Première mise en ligne (page « Nouveautés ») ; jamais remise à zéro si l'œuvre est dépubliée puis republiée.</summary>
        public DateTime? PublishedAt { get; set; }
        /// <summary>« Coup de cœur » choisi par l'équipe : affiché sur la page Best-sellers tant qu'il y a trop peu de ventes.</summary>
        public bool IsFeatured { get; set; }
        /// <summary>« À l'honneur » : l'œuvre mise en avant en haut de la page Coups de cœur (une seule à la fois).</summary>
        public bool IsHonored { get; set; }
    }
}
