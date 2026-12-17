using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    /// <summary>Envoi d'une image (multipart/form-data).</summary>
    public class ImageUploadRequest
    {
        [Required(ErrorMessage = "Aucune image reçue.")]
        public IFormFile? File { get; set; }

        [MaxLength(300, ErrorMessage = "Le texte alternatif ne doit pas dépasser 300 caractères.")]
        public string? Alt { get; set; }

        /// <summary>Cadrage au format JSON : { "desktop": {"x":50,"y":50,"zoom":1}, "mobile": {...} }.</summary>
        [MaxLength(500)]
        public string? Framing { get; set; }
    }
}
