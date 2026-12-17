using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    /// <summary>Correction manuelle d'une ligne de la grille de coûts (montants HT en euros).</summary>
    public class PrintCostRequest
    {
        [Range(0, 10000, ErrorMessage = "Coût de fabrication invalide.")]
        public decimal Cost { get; set; }

        [Range(0, 10000, ErrorMessage = "Coût de livraison invalide.")]
        public decimal Shipping { get; set; }

        [Range(0, 1000, ErrorMessage = "Supplément passe-partout invalide.")]
        public decimal Mat { get; set; }
    }
}
