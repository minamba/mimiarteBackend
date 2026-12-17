using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    /// <summary>Changement de statut fiscal depuis l'admin.</summary>
    public class FiscalProfileRequest
    {
        /// <summary>« micro », « micro-tva » ou « societe ».</summary>
        [Required(ErrorMessage = "Choisissez un statut.")]
        public string Status { get; set; } = string.Empty;

        /// <summary>Cotisations sociales en % du chiffre d'affaires (micro-entreprise), ex. 12.3. Ignoré pour une société.</summary>
        [Range(0, 50, ErrorMessage = "Taux de cotisations invalide (0 à 50 %).")]
        public decimal SocialRatePercent { get; set; }
    }
}
