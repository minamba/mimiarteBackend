using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    /// <summary>Repères de prix de marché : prix d'un 30 × 20 cm, au niveau « Conseillé », par support (€, payé par le client).</summary>
    public class MarketProfileRequest
    {
        [Range(19, 2000, ErrorMessage = "Prix du tirage encadré 30 × 20 cm invalide (19 à 2000 €).")]
        public decimal PaperAnchor { get; set; }

        [Range(19, 2000, ErrorMessage = "Prix de la toile 30 × 20 cm invalide (19 à 2000 €).")]
        public decimal CanvasAnchor { get; set; }
    }
}
