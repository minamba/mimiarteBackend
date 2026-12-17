using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    public class CollectionRequest
    {
        public int Id { get; set; }   // utilisé pour les PUT

        [Required(ErrorMessage = "Le nom est obligatoire.")]
        [MaxLength(120)]
        public string? Name { get; set; }

        [MaxLength(1000)]
        public string? Description { get; set; }

        public int? SortOrder { get; set; }
    }
}
