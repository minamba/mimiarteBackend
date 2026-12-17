using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    /// <summary>Lancement d'une génération d'œuvres par IA depuis l'admin.</summary>
    public class AiGenerationRequest
    {
        [Range(1, int.MaxValue, ErrorMessage = "Choisissez une collection.")]
        public int CollectionId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Choisissez un thème.")]
        /// <summary>Facultatif : sans thème, Claude s'appuie sur la collection et les règles de la galerie.</summary>
        public int? ThemeId { get; set; }

        [Range(1, 10, ErrorMessage = "Nombre d'œuvres invalide.")]
        public int Count { get; set; } = 1;

        /// <summary>Proportions imposées (« 4:3 »…) ou vide pour laisser Claude choisir.</summary>
        [MaxLength(10)]
        public string? AspectRatio { get; set; }

        [MaxLength(60)]
        public string? ImageModel { get; set; }

        /// <summary>Fichier d'impression HD agrandi ×2 (recommandé : vend les grands formats).</summary>
        public bool Upscale { get; set; } = true;

        [MaxLength(2000, ErrorMessage = "La consigne ne doit pas dépasser 2000 caractères.")]
        public string? Instructions { get; set; }
    }
}
