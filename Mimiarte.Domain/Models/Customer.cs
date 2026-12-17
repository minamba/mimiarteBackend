namespace Mimiarte.Domain.Models
{
    /// <summary>
    /// Fiche client du site. Le compte (e-mail, mot de passe) vit dans Mimiarte.IdentityServer ;
    /// la fiche est liée au compte par UserId (claim « sub » du jeton) et créée au premier appel du client.
    /// </summary>
    public class Customer
    {
        public int Id { get; set; }
        public string UserId { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public bool EmailConfirmed { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? Phone { get; set; }

        /// <summary>
        /// Pays du client (code ISO, liste Shared/Countries.cs), choisi à l'inscription ou dans « Mes informations ».
        /// Obligatoire pour commander (comme le téléphone). Distinct de <see cref="Country"/> (pays de la livraison favorite).
        /// </summary>
        public string? ResidenceCountry { get; set; }

        // Les adresses vivent dans le carnet (CustomerAddress) : plusieurs adresses de livraison dont une favorite,
        // et une adresse de facturation. Ville et pays ci-dessous : ceux de la livraison favorite, pour l'affichage
        // (listes de l'admin) ; lecture seule, jamais enregistrés sur la fiche.
        public string? City { get; set; }
        public string? Country { get; set; }   // code ISO à 2 lettres (FR, BE…)

        /// <summary>Facturation « identique à la livraison favorite » (vrai par défaut).</summary>
        public bool BillingSameAsShipping { get; set; } = true;

        /// <summary>Consentement aux e-mails d'offres et de nouveautés (chaque changement est journalisé).</summary>
        public bool OffersEmail { get; set; }
        public DateTime? OffersEmailUpdatedAt { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? LastSeenAt { get; set; }
    }

    /// <summary>Recherche de clients (admin) : une page de résultats, le total trouvé et les chiffres d'ensemble.</summary>
    public record CustomerSearch(string? Query, bool? OffersEmail, string Sort, int Page, int PageSize);

    public record CustomerPage(IReadOnlyList<Customer> Items, int Found, CustomerStats Stats);

    /// <summary>Chiffres d'ensemble affichés en tête de la page Clients.</summary>
    public record CustomerStats(int Total, int OffersEmail, int EmailConfirmed, int NewLast30Days, int ActiveLast30Days);

    /// <summary>Une ligne du journal des consentements (preuve RGPD).</summary>
    public record CustomerConsentEntry(string Type, bool Granted, string Source, DateTime CreatedAt);

    /// <summary>Fiche complète d'un client pour l'admin (avec son carnet d'adresses).</summary>
    public record CustomerDetail(Customer Customer, IReadOnlyList<CustomerConsentEntry> Consents, CustomerAddressBook Addresses);

    /// <summary>Ce que le jeton d'accès dit du client connecté (source de vérité : le serveur d'identité).</summary>
    public record CustomerIdentity(
        string UserId,
        string Email,
        bool EmailVerified,
        string? FirstName,
        string? LastName,
        DateTime? OffersOptInAt,
        string? Country = null);

    /// <summary>Origine d'un changement de consentement (journal).</summary>
    public static class ConsentSources
    {
        public const string Signup = "inscription";          // case cochée à la création du compte
        public const string Account = "espace_client";       // interrupteur de l'espace client
        public const string Unsubscribe = "desinscription";  // lien de désinscription d'un e-mail
        public const string Admin = "admin";                 // modifié par l'équipe à la demande du client
        public const string Purchase = "achat";              // client acheteur : offres sur des œuvres analogues sauf refus au paiement (art. L.34-5 CPCE)
    }

    public static class ConsentTypes
    {
        public const string OffersEmail = "offres_email";
    }
}
