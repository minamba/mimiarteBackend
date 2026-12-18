namespace Mimiarte.Dal.Entities
{
    public partial class Collection
    {
        public int Id { get; set; }
        public string? Slug { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public int? SortOrder { get; set; }
        public string? CoverImagePath { get; set; }   // URL publique de l'image de couverture (/media/...)
        public string? CoverAlt { get; set; }         // texte alternatif
        public string? CoverFraming { get; set; }     // cadrage JSON (desktop / mobile)
        public DateTime? CreatedAt { get; set; }
        /// <summary>Collection mise en avant dans la grande section de l'accueil (« Vitrine ») : une seule à la fois.</summary>
        public bool IsShowcase { get; set; }
        /// <summary>En ligne sur le site (comme une œuvre). Dépubliée : la collection et ses œuvres disparaissent du site public.</summary>
        public bool IsPublished { get; set; } = true;

        public virtual ICollection<Theme> Themes { get; set; } = new List<Theme>();
        public virtual ICollection<Artwork> Artworks { get; set; } = new List<Artwork>();
    }
}
