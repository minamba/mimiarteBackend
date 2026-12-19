namespace Mimiarte.Dal.Entities
{
    /// <summary>Œuvre (tableau) vendue sur le site, rattachée à une collection.</summary>
    public partial class Artwork
    {
        public int Id { get; set; }
        public int CollectionId { get; set; }
        public string? Slug { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Technique { get; set; }
        public decimal? Price { get; set; }            // prix de départ (plus petit format), en euros
        public bool IsPublished { get; set; }          // brouillon tant que false : invisible sur le site
        public int? SortOrder { get; set; }
        public string? ImagePath { get; set; }         // URL publique de l'image (/media/...)
        public string? ImageAlt { get; set; }
        public string? ImageFraming { get; set; }      // cadrage JSON (desktop / mobile)
        public int? ImageWidth { get; set; }           // dimensions de l'image (proportions du tableau)
        public int? ImageHeight { get; set; }
        public string? PrintFilePath { get; set; }     // fichier d'impression HD, chemin RELATIF dans le stockage privé
        public int? PrintWidth { get; set; }           // dimensions réelles du fichier HD (limitent les formats vendus)
        public int? PrintHeight { get; set; }
        public long? PrintBytes { get; set; }
        public DateTime? CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? PublishedAt { get; set; }     // première mise en ligne (page « Nouveautés »)
        public bool IsFeatured { get; set; }           // « coup de cœur » de l'équipe
        public bool IsHonored { get; set; }            // « à l'honneur » : une seule œuvre à la fois (page Coups de cœur)

        public virtual Collection Collection { get; set; } = null!;
    }
}
