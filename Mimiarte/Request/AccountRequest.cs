using System.ComponentModel.DataAnnotations;

namespace Mimiarte.Api.Request
{
    /// <summary>Informations modifiables par le client dans son espace (les adresses ont leur carnet : api/account/addresses).</summary>
    public class AccountProfileRequest
    {
        [Required(ErrorMessage = "Le prénom est obligatoire.")]
        [MaxLength(100, ErrorMessage = "Le prénom est trop long.")]
        public string? FirstName { get; set; }

        [Required(ErrorMessage = "Le nom est obligatoire.")]
        [MaxLength(100, ErrorMessage = "Le nom est trop long.")]
        public string? LastName { get; set; }

        [MaxLength(30, ErrorMessage = "Le numéro de téléphone est trop long.")]
        [RegularExpression(@"^\s*\+?[0-9 ().-]{6,30}\s*$", ErrorMessage = "Le numéro de téléphone n'est pas valide.")]
        public string? Phone { get; set; }

        /// <summary>Pays du client (code ISO de la liste commune).</summary>
        [Required(ErrorMessage = "Choisissez votre pays.")]
        [StringLength(2)]
        public string? Country { get; set; }
    }

    /// <summary>Préférences de communication.</summary>
    public class AccountPreferencesRequest
    {
        [Required(ErrorMessage = "Indiquez si vous souhaitez recevoir les offres.")]
        public bool? OffersEmail { get; set; }
    }
}
