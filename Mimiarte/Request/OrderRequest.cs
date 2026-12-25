namespace Mimiarte.Api.Request
{
    /// <summary>Une ligne du panier : l'œuvre (id, ou slug à défaut) et ses options. Aucun prix : le serveur le calcule.</summary>
    public class CheckoutLineRequest
    {
        public int? ArtworkId { get; set; }
        public string? Slug { get; set; }
        public string Support { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public string Frame { get; set; } = string.Empty;
        public string? Mat { get; set; }
        public int Quantity { get; set; } = 1;
    }

    /// <summary>Recalcul du panier (prix, disponibilité, total).</summary>
    public class CartQuoteRequest
    {
        public List<CheckoutLineRequest> Lines { get; set; } = new();

        /// <summary>Pays de livraison choisi (ISO 2 lettres), facultatif : frais et délai calculés pour ce pays.</summary>
        public string? Country { get; set; }

        /// <summary>Langue du site (mention des offres) ; absente = français.</summary>
        public string? Language { get; set; }

        /// <summary>Code promo saisi (facultatif) : contrôles possibles au panier, contrôle complet à la commande.</summary>
        public string? PromoCode { get; set; }

        /// <summary>E-mail déjà saisi (facultatif) ; il ne sert pas encore aux contrôles « une fois par personne ».</summary>
        public string? Email { get; set; }
    }

    /// <summary>
    /// Passage de commande : panier + coordonnées + adresse de livraison + adresse de facturation.
    /// Livraison : <see cref="ShippingAddressId"/> (adresse du carnet du client CONNECTÉ, vérifiée par le serveur)
    /// ou <see cref="ShippingAddress"/> (saisie : invité ou nouvelle adresse). Facturation : identique à la livraison
    /// (par défaut), celle du compte (<see cref="UseAccountBilling"/>) ou <see cref="BillingAddress"/> (saisie).
    /// </summary>
    public class CheckoutRequest
    {
        public List<CheckoutLineRequest> Lines { get; set; } = new();
        public string Email { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? Phone { get; set; }

        /// <summary>Langue du site (fr, en, de, es, it, ar, zh) : page de paiement, adresses de retour, e-mails.</summary>
        public string? Language { get; set; }

        /// <summary>Adresse de livraison choisie dans le carnet (client connecté uniquement).</summary>
        public int? ShippingAddressId { get; set; }
        /// <summary>Adresse de livraison saisie (sans nom : celui des coordonnées).</summary>
        public AddressRequest? ShippingAddress { get; set; }
        /// <summary>Client connecté : enregistrer l'adresse saisie dans son carnet.</summary>
        public bool SaveShippingAddress { get; set; }

        /// <summary>Facturation identique à la livraison (par défaut).</summary>
        public bool BillingSameAsShipping { get; set; } = true;
        /// <summary>Client connecté : utiliser l'adresse de facturation de son compte.</summary>
        public bool UseAccountBilling { get; set; }
        /// <summary>Adresse de facturation saisie.</summary>
        public AddressRequest? BillingAddress { get; set; }
        /// <summary>Client connecté : enregistrer l'adresse de facturation saisie sur son compte.</summary>
        public bool SaveBillingAddress { get; set; }

        // Ancienne forme (adresse de livraison à plat) : acceptée si ShippingAddress et ShippingAddressId sont absents.
        public string AddressLine1 { get; set; } = string.Empty;
        public string? AddressLine2 { get; set; }
        public string PostalCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = "FR";

        /// <summary>Case « J'accepte les conditions générales de vente » (obligatoire).</summary>
        public bool AcceptTerms { get; set; }

        /// <summary>Case décochée par défaut « Je ne souhaite pas recevoir les offres et nouveautés Mimiarte par e-mail ».</summary>
        public bool RefuseOffers { get; set; }

        /// <summary>Code promo (facultatif) : contrôle complet (client, e-mail, adresse de livraison) puis réservation.</summary>
        public string? PromoCode { get; set; }
    }

    /// <summary>Paiement de test (développement uniquement) : valider ou abandonner le paiement simulé.</summary>
    public class TestPaymentRequest
    {
        public string Number { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty;
        public bool Success { get; set; } = true;
    }

    // ------------------------------------------------------------------ admin

    public class OrderTrackingRequest
    {
        public string? Carrier { get; set; }
        public string? TrackingNumber { get; set; }
        public string? TrackingUrl { get; set; }
    }

    public class OrderAdvanceRequest
    {
        public string Status { get; set; } = string.Empty;
        /// <summary>Prévenir le client par e-mail (expédition, livraison) quand la commande avance.</summary>
        public bool NotifyCustomer { get; set; } = true;
    }

    public class OrderAutoUpdateRequest
    {
        public bool Locked { get; set; }
    }

    public class OrderCancelRequest
    {
        public bool Refund { get; set; } = true;
        public string? Reason { get; set; }
        /// <summary>Prévenir le client par e-mail (annulation sans remboursement ; le remboursement a toujours son e-mail).</summary>
        public bool NotifyCustomer { get; set; } = true;
    }

    /// <summary>Admin : coordonnées et adresses d'une commande (« Modifier la commande »).</summary>
    public class OrderDetailsRequest
    {
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public string? ShippingFirstName { get; set; }
        public string? ShippingLastName { get; set; }
        public string? ShippingCompany { get; set; }
        public string AddressLine1 { get; set; } = string.Empty;
        public string? AddressLine2 { get; set; }
        public string PostalCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = string.Empty;
        public string? BillingFirstName { get; set; }
        public string? BillingLastName { get; set; }
        public string? BillingCompany { get; set; }
        public string? BillingAddressLine1 { get; set; }
        public string? BillingAddressLine2 { get; set; }
        public string? BillingPostalCode { get; set; }
        public string? BillingCity { get; set; }
        public string? BillingCountry { get; set; }
        /// <summary>Prévenir le client par e-mail du changement.</summary>
        public bool NotifyCustomer { get; set; } = true;
    }

    public class OrderNoteRequest
    {
        public string? Note { get; set; }
        /// <summary>Le point d'attention est traité : il disparaît de « À traiter ».</summary>
        public bool ClearAttention { get; set; }
    }
}
