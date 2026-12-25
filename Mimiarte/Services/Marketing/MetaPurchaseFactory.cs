using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Mimiarte.Domain.Marketing;
using Mimiarte.Domain.Orders;

namespace Mimiarte.Services.Marketing
{
    /// <summary>
    /// Commande payée → Purchase de l'API Conversions, avec EXACTEMENT les valeurs du Purchase du pixel (front :
    /// CheckoutResultPages.js, trackPurchaseOnce, puis pixel.js) : eventID = numéro de commande, value = total payé
    /// (port compris), content_ids = slugs des œuvres en minuscules, sans doublon.
    /// </summary>
    public static class MetaPurchaseFactory
    {
        // Même filtre que SLUG dans pixel.js.
        private static readonly Regex Slug = new(@"^[a-z0-9][a-z0-9-]{0,149}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Clé du contexte visiteur : la même à la création du paiement et à sa confirmation.</summary>
        public static string KeyOf(Order order) => order.Id.ToString(CultureInfo.InvariantCulture);

        public static MetaPurchase From(Order order)
        {
            var billing = order.HasBillingAddress;
            return new MetaPurchase
            {
                OrderKey = KeyOf(order),
                EventId = order.Number,
                OrderId = order.Number,
                Value = order.TotalCents / 100m,
                Currency = order.Currency,
                ContentIds = ContentIds(order.Items),
                NumItems = order.Items.Sum(i => i.Quantity),
                PaidAt = order.PaidAt is { } paid ? new DateTimeOffset(DateTime.SpecifyKind(paid, DateTimeKind.Utc)) : default,
                IsTestPayment = order.PaymentMode == PaymentModes.Test,
                Customer = new MetaCustomer
                {
                    Email = order.Email,
                    Phone = order.Phone,
                    FirstName = order.FirstName,
                    LastName = order.LastName,
                    City = billing ? order.BillingCity : order.City,
                    Zip = billing ? order.BillingPostalCode : order.PostalCode,
                    CountryIso2 = billing ? order.BillingCountry : order.Country,
                    ExternalId = string.IsNullOrWhiteSpace(order.UserId) ? order.Email : order.UserId,
                },
            };
        }

        private static IReadOnlyList<string> ContentIds(IEnumerable<OrderItem> items)
            => items.Select(i => i.ArtworkSlug).Where(s => s != null && Slug.IsMatch(s))
                .Select(s => s.ToLowerInvariant()).Distinct().Take(50).ToList();
    }
}
