using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    /// <summary>Nouvel ordre : identifiants dans l'ordre voulu.</summary>
    public class ReorderRequest
    {
        /// <summary>Collection concernée (tri des œuvres uniquement).</summary>
        public int? CollectionId { get; set; }

        [Required]
        [MaxLength(1000)]
        public List<int> Ids { get; set; } = new();
    }
}
