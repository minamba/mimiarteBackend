namespace Mimiarte.Dal.Entities
{
    /// <summary>Commande (table « orders »). Voir Mimiarte.Domain.Orders.Order pour le sens de chaque champ.</summary>
    public partial class Order
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public int? CustomerId { get; set; }
        public string? UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public string Language { get; set; } = "fr";
        public string AddressLine1 { get; set; } = string.Empty;
        public string? AddressLine2 { get; set; }
        public string PostalCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Country { get; set; } = "FR";
        public string? ShippingFirstName { get; set; }
        public string? ShippingLastName { get; set; }
        public string? ShippingCompany { get; set; }
        public string? BillingFirstName { get; set; }
        public string? BillingLastName { get; set; }
        public string? BillingCompany { get; set; }
        public string? BillingAddressLine1 { get; set; }
        public string? BillingAddressLine2 { get; set; }
        public string? BillingPostalCode { get; set; }
        public string? BillingCity { get; set; }
        public string? BillingCountry { get; set; }
        public long SubtotalCents { get; set; }
        public long ShippingCents { get; set; }
        public long TotalCents { get; set; }
        public string Currency { get; set; } = "EUR";
        public bool VatFranchise { get; set; }
        public bool OffersOptOut { get; set; }
        public string Status { get; set; } = string.Empty;
        public string TrackingToken { get; set; } = string.Empty;
        public string PaymentMode { get; set; } = string.Empty;
        public string? StripeSessionId { get; set; }
        public string? StripePaymentIntentId { get; set; }
        public string? Provider { get; set; }
        public string? ProviderOrderId { get; set; }
        public string? ProviderStatus { get; set; }
        public string? Carrier { get; set; }
        public string? TrackingNumber { get; set; }
        public string? TrackingUrl { get; set; }
        public string? CarrierStatus { get; set; }
        public DateTime? CarrierCheckedAt { get; set; }
        public bool AutoUpdateLocked { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? PaidAt { get; set; }
        public DateTime? SubmittedAt { get; set; }
        public DateTime? ShippedAt { get; set; }
        public DateTime? DeliveredAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public DateTime? RefundedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? LastSyncAt { get; set; }
        public string? InternalNote { get; set; }
        public string? Attention { get; set; }
        public int? PromoCodeId { get; set; }
        public string? PromoCode { get; set; }
        public long? PromoCodeDiscountCents { get; set; }
        public string? EmailKey { get; set; }

        public virtual Customer? Customer { get; set; }
        public virtual ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
        public virtual ICollection<OrderEvent> Events { get; set; } = new List<OrderEvent>();
    }

    /// <summary>Ligne de commande (table « order_items ») : l'œuvre et ses options, figées à l'achat.</summary>
    public partial class OrderItem
    {
        public int Id { get; set; }
        public int OrderId { get; set; }
        public int ArtworkId { get; set; }
        public string ArtworkSlug { get; set; } = string.Empty;
        public string ArtworkTitle { get; set; } = string.Empty;
        public string? ArtworkImage { get; set; }
        public string? CollectionName { get; set; }
        public string Support { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public string Frame { get; set; } = string.Empty;
        public string? Mat { get; set; }
        public string SizeLabel { get; set; } = string.Empty;
        public string FinishLabel { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public long UnitPriceCents { get; set; }
        public long EstimatedCostCents { get; set; }
        public int? PromoOfferId { get; set; }
        public string? PromoName { get; set; }
        public string? PromoMention { get; set; }
        public long? PromoDiscountCents { get; set; }
        public long? CodeDiscountCents { get; set; }

        public virtual Order? Order { get; set; }
    }

    /// <summary>Journal d'une commande (table « order_events ») : jamais modifié, seulement complété.</summary>
    public partial class OrderEvent
    {
        public long Id { get; set; }
        public int OrderId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? Status { get; set; }
        public string Message { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;

        public virtual Order? Order { get; set; }
    }

    /// <summary>Notifications déjà traitées (Stripe, fabricant) : un même événement n'est jamais traité deux fois.</summary>
    public partial class OrderWebhookEvent
    {
        public long Id { get; set; }
        public string Source { get; set; } = string.Empty;
        public string EventId { get; set; } = string.Empty;
        public string? Type { get; set; }
        public DateTime ReceivedAt { get; set; }
    }
}
