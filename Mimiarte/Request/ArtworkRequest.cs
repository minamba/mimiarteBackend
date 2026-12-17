using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    public class ArtworkRequest
    {
        public int Id { get; set; }   // utilisé pour les PUT

        [Range(1, int.MaxValue, ErrorMessage = "La collection est obligatoire.")]
        public int CollectionId { get; set; }

        [Required(ErrorMessage = "Le titre est obligatoire.")]
        [MaxLength(150, ErrorMessage = "Le titre ne doit pas dépasser 150 caractères.")]
        public string? Title { get; set; }

        [MaxLength(2000, ErrorMessage = "La description ne doit pas dépasser 2000 caractères.")]
        public string? Description { get; set; }

        [MaxLength(200)]
        public string? Technique { get; set; }

        [Range(0, 100000, ErrorMessage = "Le prix doit être compris entre 0 et 100 000 €.")]
        public decimal? Price { get; set; }

        public bool IsPublished { get; set; }

        /// <summary>« Coup de cœur » de l'équipe (page Best-sellers tant qu'il y a trop peu de ventes).</summary>
        public bool IsFeatured { get; set; }

        public int? SortOrder { get; set; }
    }

    /// <summary>Image d'une œuvre : en plus du fichier, ses dimensions (proportions réelles du tableau).</summary>
    public class ArtworkImageUploadRequest : ImageUploadRequest
    {
        [Range(1, 20000)]
        public int? Width { get; set; }

        [Range(1, 20000)]
        public int? Height { get; set; }
    }
}
