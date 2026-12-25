using Mimiarte.Api.Services.Orders;
using Mimiarte.Domain.Orders;

namespace Mimiarte.Api.ViewModels
{
    /// <summary>
    /// Ce que l'API montre d'une commande : au client (suivi, sans données techniques ni erreurs brutes)
    /// et à l'équipe (tout, y compris le statut brut du fabricant et le journal).
    /// </summary>
    public static class OrderViews
    {
        private static decimal Eur(long cents) => cents / 100m;

        private static object Items(Order o) => o.Items.Select(i => new
        {
            artworkId = i.ArtworkId,
            slug = i.ArtworkSlug,
            title = i.ArtworkTitle,
            image = i.ArtworkImage,
            collection = i.CollectionName,
            support = i.Support,
            size = i.Size,
            frame = i.Frame,
            mat = i.Mat,
            sizeLabel = i.SizeLabel,
            finishLabel = i.FinishLabel,
            quantity = i.Quantity,
            unitPrice = Eur(i.UnitPriceCents),
            lineTotal = Eur(i.LineTotalCents),
            // Offre appliquée à l'achat (null = prix sans remise) ; unitPrice est déjà le prix remisé.
            promo = i.PromoOfferId is null ? null : new
            {
                offerId = i.PromoOfferId,
                name = i.PromoName,
                mention = i.PromoMention,
                discountUnit = Eur(i.PromoDiscountCents ?? 0),
                originalUnitPrice = Eur(i.UnitPriceCents + (i.PromoDiscountCents ?? 0)),
            },
            // Remise du code promo sur UN exemplaire (unitPrice l'inclut déjà) ; null = aucune.
            codeDiscountUnit = i.CodeDiscountCents is > 0 ? Eur(i.CodeDiscountCents.Value) : (decimal?)null,
        }).ToList();

        /// <summary>Adresse de livraison copiée dans la commande (destinataire, société).</summary>
        private static object ShippingAddress(Order o) => new
        {
            name = o.RecipientName, company = o.ShippingCompany, line1 = o.AddressLine1, line2 = o.AddressLine2,
            postalCode = o.PostalCode, city = o.City, country = o.Country,
        };

        /// <summary>Adresse de facturation copiée dans la commande (null : commande ancienne sans facturation).</summary>
        private static object? BillingAddress(Order o) => !o.HasBillingAddress ? null : new
        {
            name = o.BillingName, company = o.BillingCompany, line1 = o.BillingAddressLine1, line2 = o.BillingAddressLine2,
            postalCode = o.BillingPostalCode, city = o.BillingCity, country = o.BillingCountry,
            sameAsShipping = SameAsShipping(o),
        };

        public static bool SameAsShipping(Order o)
            => o.BillingAddressLine1 == o.AddressLine1 && o.BillingAddressLine2 == o.AddressLine2 && o.BillingPostalCode == o.PostalCode
               && o.BillingCity == o.City && o.BillingCountry == o.Country && o.BillingName == o.RecipientName && o.BillingCompany == o.ShippingCompany;

        private static object Tracking(Order o)
        {
            var (title, text) = OrderTracking.CustomerMessage(o.Status);
            // Colis en tournée (lu chez le transporteur) : on le dit au client.
            var outForDelivery = o.Status == OrderStatuses.Shipped && o.CarrierStatus == "En cours de livraison";
            if (outForDelivery) (title, text) = ("Votre œuvre arrive aujourd’hui.", "Le livreur est en tournée avec votre colis : il devrait vous être remis dans la journée.");
            return new
            {
                step = OrderTracking.StepOf(o.Status),
                reachedStep = OrderTracking.ReachedStep(o),
                message = new { title, text },
                steps = OrderTracking.Steps.Select(s => new { number = s.Number, key = s.Key, label = s.Label }),
                parcel = o.TrackingNumber == null && o.TrackingUrl == null ? null : new
                {
                    carrier = o.Carrier, number = o.TrackingNumber, url = o.TrackingUrl,
                    // État public du colis : seulement « En transit » / « En cours de livraison » (un incident est traité par l'équipe).
                    status = o.Status == OrderStatuses.Shipped && o.CarrierStatus is "En transit" or "En cours de livraison" ? o.CarrierStatus : null,
                },
            };
        }

        /// <summary>Vue du client (espace client et lien de suivi sans compte).</summary>
        public static object Customer(Order o, bool withAddress) => new
        {
            number = o.Number,
            status = o.Status,
            statusLabel = OrderStatuses.Label(o.Status),
            createdAt = o.CreatedAt,
            paidAt = o.PaidAt,
            shippedAt = o.ShippedAt,
            deliveredAt = o.DeliveredAt,
            firstName = o.FirstName,
            tracking = Tracking(o),
            items = Items(o),
            // Code promo de la commande (« Code promo BIENVENUE10 : −12,50 € ») ; null = aucun.
            promoCode = o.PromoCode,
            promoCodeDiscount = o.PromoCodeDiscountCents is > 0 ? Eur(o.PromoCodeDiscountCents.Value) : (decimal?)null,
            subtotal = Eur(o.SubtotalCents),
            shipping = Eur(o.ShippingCents),
            total = Eur(o.TotalCents),
            currency = o.Currency,
            vatNotice = o.VatFranchise ? OrderEmails.VatNotice : "Prix TTC",
            testPayment = o.PaymentMode == PaymentModes.Test,
            address = withAddress
                ? ShippingAddress(o)
                : new { name = o.FirstName, company = (string?)null, line1 = (string?)null, line2 = (string?)null, postalCode = (string?)null, city = o.City, country = o.Country },
            billingAddress = withAddress ? BillingAddress(o) : null,
        };

        /// <summary>Ligne de la liste « Mes commandes ».</summary>
        public static object CustomerRow(Order o) => new
        {
            number = o.Number,
            status = o.Status,
            statusLabel = OrderStatuses.Label(o.Status),
            createdAt = o.CreatedAt,
            total = Eur(o.TotalCents),
            currency = o.Currency,
            itemCount = o.Items.Sum(i => i.Quantity),
            thumb = o.Items.FirstOrDefault()?.ArtworkImage,
            title = o.Items.FirstOrDefault()?.ArtworkTitle,
            slug = o.Items.FirstOrDefault()?.ArtworkSlug,
            step = OrderTracking.StepOf(o.Status),
        };

        /// <summary>Ligne de la liste admin.</summary>
        public static object AdminRow(Order o) => new
        {
            id = o.Id,
            number = o.Number,
            createdAt = o.CreatedAt,
            paidAt = o.PaidAt,
            status = o.Status,
            statusLabel = OrderStatuses.Label(o.Status),
            customerId = o.CustomerId,
            name = o.FullName,
            email = o.Email,
            city = o.City,
            country = o.Country,
            total = Eur(o.TotalCents),
            itemCount = o.Items.Sum(i => i.Quantity),
            thumb = o.Items.FirstOrDefault()?.ArtworkImage,
            title = o.Items.FirstOrDefault()?.ArtworkTitle,
            slug = o.Items.FirstOrDefault()?.ArtworkSlug,
            attention = o.Attention,
            paymentMode = o.PaymentMode,
            provider = o.Provider,
            providerStatus = o.ProviderStatus,
        };

        /// <summary>Fiche complète pour l'admin.</summary>
        /// <param name="trackedBy">Transporteur suivi automatiquement (« DHL »), ou null : suivi par le lien seulement.</param>
        /// <param name="deletable">Commande jamais réellement payée : suppression définitive possible.</param>
        /// <param name="shippingCountries">Pays livrés (liste du formulaire « Modifier la commande »).</param>
        public static object Admin(Order o, string? providerName, string? trackedBy = null, bool deletable = false,
            IReadOnlyList<string>? shippingCountries = null) => new
        {
            id = o.Id,
            deletable,
            shippingCountries = shippingCountries ?? Array.Empty<string>(),
            // Valeurs brutes pour le formulaire « Modifier la commande ».
            edit = new
            {
                firstName = o.FirstName, lastName = o.LastName, email = o.Email, phone = o.Phone,
                shippingFirstName = o.ShippingFirstName, shippingLastName = o.ShippingLastName, shippingCompany = o.ShippingCompany,
                addressLine1 = o.AddressLine1, addressLine2 = o.AddressLine2, postalCode = o.PostalCode, city = o.City, country = o.Country,
                billingFirstName = o.BillingFirstName, billingLastName = o.BillingLastName, billingCompany = o.BillingCompany,
                billingAddressLine1 = o.BillingAddressLine1, billingAddressLine2 = o.BillingAddressLine2,
                billingPostalCode = o.BillingPostalCode, billingCity = o.BillingCity, billingCountry = o.BillingCountry,
            },
            number = o.Number,
            status = o.Status,
            statusLabel = OrderStatuses.Label(o.Status),
            trackingToken = o.TrackingToken,
            customer = new { id = o.CustomerId, userId = o.UserId, email = o.Email, firstName = o.FirstName, lastName = o.LastName, name = o.FullName, phone = o.Phone, guest = o.UserId == null },
            address = ShippingAddress(o),
            billingAddress = BillingAddress(o),
            items = Items(o),
            // Code promo de la commande (« Code promo BIENVENUE10 : −12,50 € ») ; null = aucun.
            promoCode = o.PromoCode,
            promoCodeDiscount = o.PromoCodeDiscountCents is > 0 ? Eur(o.PromoCodeDiscountCents.Value) : (decimal?)null,
            estimatedCost = Eur(o.Items.Sum(i => i.EstimatedCostCents * i.Quantity)),
            subtotal = Eur(o.SubtotalCents),
            shipping = Eur(o.ShippingCents),
            total = Eur(o.TotalCents),
            currency = o.Currency,
            vatNotice = o.VatFranchise ? OrderEmails.VatNotice : "Prix TTC",
            payment = new { mode = o.PaymentMode, sessionId = o.StripeSessionId, paymentIntentId = o.StripePaymentIntentId, paidAt = o.PaidAt, refundedAt = o.RefundedAt },
            fulfillment = new { provider = o.Provider, providerName, providerOrderId = o.ProviderOrderId, rawStatus = o.ProviderStatus, submittedAt = o.SubmittedAt, lastSyncAt = o.LastSyncAt },
            parcel = new { carrier = o.Carrier, number = o.TrackingNumber, url = o.TrackingUrl, shippedAt = o.ShippedAt, deliveredAt = o.DeliveredAt,
                carrierStatus = o.CarrierStatus, carrierCheckedAt = o.CarrierCheckedAt, trackedBy },
            autoUpdateLocked = o.AutoUpdateLocked,
            dates = new { createdAt = o.CreatedAt, paidAt = o.PaidAt, submittedAt = o.SubmittedAt, shippedAt = o.ShippedAt, deliveredAt = o.DeliveredAt, cancelledAt = o.CancelledAt, refundedAt = o.RefundedAt, updatedAt = o.UpdatedAt },
            tracking = Tracking(o),
            note = o.InternalNote,
            attention = o.Attention,
            events = o.Events.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
                .Select(e => new { id = e.Id, createdAt = e.CreatedAt, status = e.Status, statusLabel = e.Status == null ? null : OrderStatuses.Label(e.Status), message = e.Message, author = e.Author }),
            simulable = OrderWorkflow.SimulableStatuses.Select(s => new { value = s, label = OrderStatuses.Label(s) }),
        };
    }
}
