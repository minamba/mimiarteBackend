namespace Mimiarte.Domain.Models
{
    public class Collection
    {
        public int Id { get; set; }
        public string? Slug { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public int? SortOrder { get; set; }
        public string? CoverImagePath { get; set; }
        public string? CoverAlt { get; set; }
        public string? CoverFraming { get; set; }
        public DateTime? CreatedAt { get; set; }
        /// <summary>Mise en avant sur l'accueil (« Vitrine ») : une seule collection à la fois.</summary>
        public bool IsShowcase { get; set; }
        /// <summary>En ligne sur le site. Dépubliée : invisible du public, ses œuvres aussi.</summary>
        public bool IsPublished { get; set; } = true;
        public int ThemeCount { get; set; }   // lecture seule, calculé par le repository
        public int ArtworkCount { get; set; } // lecture seule : œuvres publiées
    }
}
