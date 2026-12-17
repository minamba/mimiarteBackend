using System.ComponentModel.DataAnnotations;
using Mimiarte.Api.ViewModels;

namespace Mimiarte.Api.Request
{
    /// <summary>Modification du cadrage et de la description d'une image déjà en place (sans renvoyer le fichier).</summary>
    public class ImageSettingsRequest
    {
        [MaxLength(300, ErrorMessage = "Le texte alternatif ne doit pas dépasser 300 caractères.")]
        public string? Alt { get; set; }

        public FramingViewModel? Framing { get; set; }
    }
}
