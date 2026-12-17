namespace Mimiarte.Dal.Entities
{
    /// <summary>Fiche client (le compte et le mot de passe sont dans le schéma « identity »).</summary>
    public partial class Customer
    {
        public int Id { get; set; }
        public string UserId { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public bool EmailConfirmed { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? Phone { get; set; }
        public string? ResidenceCountry { get; set; }   // pays du client (code ISO), obligatoire pour commander
        /// <summary>Facturation « identique à la livraison favorite » (vrai par défaut).</summary>
        public bool BillingSameAsShipping { get; set; } = true;
        public bool OffersEmail { get; set; }
        public DateTime? OffersEmailUpdatedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? LastSeenAt { get; set; }

        public virtual ICollection<CustomerConsent> Consents { get; set; } = new List<CustomerConsent>();
        public virtual ICollection<CustomerAddress> Addresses { get; set; } = new List<CustomerAddress>();
    }

    /// <summary>
    /// Carnet d'adresses (table customer_addresses) : adresses de livraison (une seule favorite, index unique partiel)
    /// et une adresse de facturation au plus (kind = « facturation », index unique partiel).
    /// </summary>
    public partial class CustomerAddress
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public string? Label { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? Company { get; set; }
        public string Line1 { get; set; } = string.Empty;
        public string? Line2 { get; set; }
        public string PostalCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = "FR";
        public string? Phone { get; set; }
        public bool IsDefault { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        public virtual Customer? Customer { get; set; }
    }

    /// <summary>
    /// Journal des consentements (preuve exigée par le RGPD) : chaque accord ou retrait,
    /// sa date et son origine. Jamais modifié, seulement complété.
    /// </summary>
    public partial class CustomerConsent
    {
        public long Id { get; set; }
        public int CustomerId { get; set; }
        public string Type { get; set; } = string.Empty;
        public bool Granted { get; set; }
        public string Source { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        public virtual Customer? Customer { get; set; }
    }
}
