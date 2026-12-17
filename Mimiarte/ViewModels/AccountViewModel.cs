namespace Mimiarte.Api.ViewModels
{
    /// <summary>Fiche du client connecté (espace client).</summary>
    public class AccountViewModel
    {
        public string? Email { get; set; }
        public bool EmailConfirmed { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? Phone { get; set; }
        /// <summary>Pays du client (code ISO), ou null s'il ne l'a pas encore indiqué (obligatoire pour commander).</summary>
        public string? Country { get; set; }
        public bool OffersEmail { get; set; }
        public DateTime? OffersEmailUpdatedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
