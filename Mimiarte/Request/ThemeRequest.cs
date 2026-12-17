using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    public class ThemeRequest
    {
        public int Id { get; set; }   // utilisé pour les PUT

        [Required(ErrorMessage = "La collection est obligatoire.")]
        [Range(1, int.MaxValue, ErrorMessage = "La collection est obligatoire.")]
        public int? CollectionId { get; set; }

        [Required(ErrorMessage = "Le nom du thème est obligatoire.")]
        [MaxLength(150)]
        public string? Name { get; set; }

        [MaxLength(2000)]
        public string? Description { get; set; }

        [MaxLength(4000)]
        public string? StylePrompt { get; set; }

        [MaxLength(500)]
        public string? Palette { get; set; }

        [MaxLength(200)]
        public string? Technique { get; set; }

        [MaxLength(2000)]
        public string? AvoidPrompt { get; set; }

        [MaxLength(4000)]
        public string? Directives { get; set; }

        [Range(1, 50, ErrorMessage = "Le nombre de tableaux doit être compris entre 1 et 50.")]
        public int? ArtworkCount { get; set; }
    }
}
