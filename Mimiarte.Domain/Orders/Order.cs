namespace Mimiarte.Domain.Orders
{
    /// <summary>
    /// Une commande du site. Elle peut être passée SANS compte : CustomerId / UserId sont alors vides
    /// et le client suit sa commande grâce au jeton reçu par e-mail (TrackingToken).
    /// Les montants sont en centimes (aucun arrondi), toujours recalculés par le serveur.
    /// </summary>
    public class Order
    {
        public int Id { get; set; }

        /// <summary>Numéro lisible et unique : MA-AAAA-NNNN (ex. MA-2026-0042).</summary>
        public string Number { get; set; } = string.Empty;

        // Client (facultatif)
        public int? CustomerId { get; set; }
        public string? UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? Phone { get; set; }
        /// <summary>Langue du site au moment de la commande (fr, en, de, es, it, ar, zh) : page de paiement, e-mails, liens.</summary>
        public string Language { get; set; } = "fr";

        // Adresse de livraison (copiée : elle ne change plus si le client modifie sa fiche)
        public string AddressLine1 { get; set; } = string.Empty;
        public string? AddressLine2 { get; set; }
        public string PostalCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = "FR";

        // Destinataire de la livraison, quand il diffère du client (adresse du carnet au nom d'un proche, société…).
        public string? ShippingFirstName { get; set; }
        public string? ShippingLastName { get; set; }
        public string? ShippingCompany { get; set; }

        // Adresse de facturation (copiée elle aussi ; sert à la facture). Vide sur les commandes d'avant le carnet d'adresses
        // (la migration AddCustomerAddresses y a recopié l'adresse de livraison).
        public string? BillingFirstName { get; set; }
        public string? BillingLastName { get; set; }
        public string? BillingCompany { get; set; }
        public string? BillingAddressLine1 { get; set; }
        public string? BillingAddressLine2 { get; set; }
        public string? BillingPostalCode { get; set; }
        public string? BillingCity { get; set; }
        public string? BillingCountry { get; set; }

        // Montants (centimes, TTC)
        public long SubtotalCents { get; set; }
        public long ShippingCents { get; set; }
        public long TotalCents { get; set; }
        public string Currency { get; set; } = "EUR";

        /// <summary>Franchise de TVA au moment de la commande (mention « TVA non applicable, art. 293 B du CGI »).</summary>
        public bool VatFranchise { get; set; }

        /// <summary>Case « Je ne souhaite pas recevoir les offres et nouveautés » cochée au paiement (refus des offres).</summary>
        public bool OffersOptOut { get; set; }

        public string Status { get; set; } = OrderStatuses.PendingPayment;

        /// <summary>Jeton aléatoire (non devinable) du lien de suivi sans compte.</summary>
        public string TrackingToken { get; set; } = string.Empty;

        // Paiement
        /// <summary>« stripe » ou « test » (paiement simulé, développement uniquement).</summary>
        public string PaymentMode { get; set; } = PaymentModes.Stripe;
        public string? StripeSessionId { get; set; }
        public string? StripePaymentIntentId { get; set; }

        // Fabrication
        public string? Provider { get; set; }
        public string? ProviderOrderId { get; set; }
        public string? ProviderStatus { get; set; }

        // Colis
        public string? Carrier { get; set; }
        public string? TrackingNumber { get; set; }
        public string? TrackingUrl { get; set; }

        // Dates (UTC)
        public DateTime CreatedAt { get; set; }
        public DateTime? PaidAt { get; set; }
        public DateTime? SubmittedAt { get; set; }
        public DateTime? ShippedAt { get; set; }
        public DateTime? DeliveredAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public DateTime? RefundedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? LastSyncAt { get; set; }

        /// <summary>Dernier état du colis lu chez le transporteur (« En cours de livraison », « Incident : … »), ou null.</summary>
        public string? CarrierStatus { get; set; }
        public DateTime? CarrierCheckedAt { get; set; }
        /// <summary>L'équipe gère cette commande à la main : ni le fabricant ni le transporteur ne changent plus son statut.</summary>
        public bool AutoUpdateLocked { get; set; }

        /// <summary>Note interne de l'équipe (jamais montrée au client).</summary>
        public string? InternalNote { get; set; }

        /// <summary>
        /// Point à traiter par l'équipe (fichier HD manquant, envoi au fabricant refusé, remboursement à faire…).
        /// Visible dans l'admin uniquement ; null quand tout va bien.
        /// </summary>
        public string? Attention { get; set; }

        // Code promo (Admin · Codes promo, migration AddPromoCodes) ; null = aucun code.
        public int? PromoCodeId { get; set; }
        /// <summary>Texte du code tel qu'appliqué (MAJUSCULES), gardé même si le code est supprimé ensuite.</summary>
        public string? PromoCode { get; set; }
        /// <summary>Remise totale du code, en centimes (les prix unitaires des lignes sont déjà remisés).</summary>
        public long? PromoCodeDiscountCents { get; set; }
        /// <summary>E-mail normalisé (PromoIdentity.EmailKey) : « une fois par personne », « première commande ».</summary>
        public string? EmailKey { get; set; }

        public List<OrderItem> Items { get; set; } = new();
        public List<OrderEvent> Events { get; set; } = new();

        public string FullName => $"{FirstName} {LastName}".Trim();

        /// <summary>Nom sur le colis : le destinataire de l'adresse de livraison, sinon le client.</summary>
        public string RecipientFirstName => string.IsNullOrWhiteSpace(ShippingLastName) ? FirstName : ShippingFirstName ?? string.Empty;
        public string RecipientLastName => string.IsNullOrWhiteSpace(ShippingLastName) ? LastName : ShippingLastName!;
        public string RecipientName => $"{RecipientFirstName} {RecipientLastName}".Trim();

        public bool HasBillingAddress => !string.IsNullOrWhiteSpace(BillingAddressLine1);
        public string BillingName => $"{BillingFirstName} {BillingLastName}".Trim();
    }

    /// <summary>Une ligne de commande : l'œuvre et ses options, figées au moment de l'achat.</summary>
    public class OrderItem
    {
        public int Id { get; set; }
        public int OrderId { get; set; }

        public int ArtworkId { get; set; }
        public string ArtworkSlug { get; set; } = string.Empty;
        public string ArtworkTitle { get; set; } = string.Empty;
        public string? ArtworkImage { get; set; }
        public string? CollectionName { get; set; }

        // Nos codes produits (ceux de PrintSpec)
        public string Support { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public string Frame { get; set; } = string.Empty;
        public string? Mat { get; set; }

        /// <summary>« 60 × 90 cm » (largeur × hauteur dans le sens de l'œuvre).</summary>
        public string SizeLabel { get; set; } = string.Empty;
        /// <summary>« Tirage d’art encadré · Noir · Passe-partout blanc ».</summary>
        public string FinishLabel { get; set; } = string.Empty;

        public int Quantity { get; set; }
        public long UnitPriceCents { get; set; }
        /// <summary>Coût fournisseur estimé (HT, livraison comprise) d'un exemplaire : usage interne (marge).</summary>
        public long EstimatedCostCents { get; set; }

        // Offre appliquée (Admin · Promotions), figée à l'achat ; null = prix sans remise.
        public int? PromoOfferId { get; set; }
        /// <summary>Nom interne de l'offre (admin).</summary>
        public string? PromoName { get; set; }
        /// <summary>Mention affichée au client, dans la langue de la commande (e-mail).</summary>
        public string? PromoMention { get; set; }
        /// <summary>Remise d'UN exemplaire, en centimes (prix avant remise = UnitPriceCents + PromoDiscountCents).</summary>
        public long? PromoDiscountCents { get; set; }

        /// <summary>Remise du code promo sur UN exemplaire, en centimes (déjà retirée de UnitPriceCents) ; null = aucune.</summary>
        public long? CodeDiscountCents { get; set; }

        public long LineTotalCents => UnitPriceCents * Quantity;
    }

    /// <summary>Journal de la commande : chaque changement de statut, action de l'équipe ou message du fabricant.</summary>
    public class OrderEvent
    {
        public long Id { get; set; }
        public int OrderId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? Status { get; set; }
        public string Message { get; set; } = string.Empty;
        /// <summary>« système », « stripe », « fabricant » ou l'e-mail de l'admin.</summary>
        public string Author { get; set; } = OrderAuthors.System;
    }

    public static class PaymentModes
    {
        public const string Stripe = "stripe";
        public const string Test = "test";
    }

    public static class OrderAuthors
    {
        public const string System = "système";
        public const string Stripe = "stripe";
        public const string Provider = "fabricant";
        public const string Customer = "client";
    }

    // ------------------------------------------------------------------ recherche (admin)

    /// <summary>Recherche admin : texte (n°, nom, e-mail), statut, client, tri, pagination.</summary>
    public record OrderSearch(string? Query, string? Status, int? CustomerId, string Sort, int Page, int PageSize);

    public record OrderPage(IReadOnlyList<Order> Items, int Found, OrderStats Stats);

    /// <summary>Chiffres affichés en tête de la page Commandes (commandes payées uniquement pour le chiffre d'affaires).</summary>
    public record OrderStats(
        long RevenueMonthCents,
        int OrdersMonth,
        long AverageBasketCents,
        int ToProcess,
        int Incidents,
        int Total);
}
