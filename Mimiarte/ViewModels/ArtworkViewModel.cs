namespace Mimiarte.Api.ViewModels
{
    public class ArtworkViewModel
    {
        public int Id { get; set; }
        public int CollectionId { get; set; }
        public string? CollectionSlug { get; set; }
        public string? CollectionName { get; set; }
        public string? Slug { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Technique { get; set; }
        public decimal? Price { get; set; }
        /// <summary>« À partir de » : plus petit prix réellement proposé par l'offre (même calcul que GET …/offer) ; null = pas vendable.</summary>
        public decimal? FromPrice { get; set; }
        public bool IsPublished { get; set; }
        public int? SortOrder { get; set; }
        public string? ImagePath { get; set; }
        public string? ImageAlt { get; set; }
        public FramingViewModel? ImageFraming { get; set; }
        public int? ImageWidth { get; set; }
        public int? ImageHeight { get; set; }
        /// <summary>
        /// Vignettes WebP de l'image (400 / 800 / 1200 px de large, jamais plus que l'original), pour les cartes et grilles.
        /// Vide tant qu'elles ne sont pas générées : le site garde alors ImagePath (inchangé).
        /// </summary>
        public List<ThumbnailViewModel> ImageThumbnails { get; set; } = new();

        /// <summary>Fichier d'impression HD présent (son chemin n'est jamais exposé).</summary>
        public bool HasPrintFile { get; set; }

        /// <summary>Première mise en ligne (tri de la page « Nouveautés »).</summary>
        public DateTime? PublishedAt { get; set; }
        /// <summary>« Coup de cœur » de l'équipe.</summary>
        public bool IsFeatured { get; set; }
        /// <summary>« À l'honneur » (une seule œuvre à la fois).</summary>
        public bool IsHonored { get; set; }
        public int? PrintWidth { get; set; }
        public int? PrintHeight { get; set; }
        public long? PrintBytes { get; set; }
    }
}
