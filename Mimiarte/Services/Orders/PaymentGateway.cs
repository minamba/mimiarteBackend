using Microsoft.Extensions.Options;
using Mimiarte.Domain.Orders;
using Stripe;
using Stripe.Checkout;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>Session de paiement créée chez le prestataire : son identifiant, la page où envoyer le client et sa fin.</summary>
    public record PaymentSession(string Id, string Url, DateTime? ExpiresAtUtc = null);

    /// <summary>Notification de paiement vérifiée (signature correcte) et traduite.</summary>
    public record PaymentNotification(string EventId, string Type, string? SessionId, bool Paid, string? PaymentIntentId, string? OrderNumber);

    /// <summary>État d'une session de paiement relu chez le prestataire (secours si la notification n'est pas arrivée).</summary>
    public record PaymentSessionState(string SessionId, bool Paid, bool Expired, string? PaymentIntentId);

    /// <summary>Erreur du prestataire de paiement, avec un message lisible.</summary>
    public class PaymentException : Exception
    {
        public PaymentException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>Paiement en ligne. Seule implémentation : Stripe Checkout (page de paiement hébergée par Stripe).</summary>
    public interface IPaymentGateway
    {
        /// <summary>Clé secrète présente : le vrai paiement est possible.</summary>
        bool IsConfigured { get; }

        /// <param name="titles">Titres des œuvres dans la langue de la commande (identifiant de l'œuvre → titre) ; à défaut, le français.</param>
        Task<PaymentSession> CreateSessionAsync(Order order, string successUrl, string cancelUrl, string? publicMediaBaseUrl,
            IReadOnlyDictionary<int, string>? titles = null, CancellationToken ct = default);

        /// <summary>Vérifie la signature puis traduit la notification. Null si elle n'est pas authentique.</summary>
        PaymentNotification? ReadWebhook(string rawBody, string? signatureHeader);

        Task<PaymentSessionState?> GetSessionAsync(string sessionId, CancellationToken ct = default);

        /// <summary>Rembourse intégralement un paiement. Renvoie l'identifiant du remboursement.</summary>
        Task<string> RefundAsync(string paymentIntentId, CancellationToken ct = default);

        /// <summary>Clé Stripe de TEST (sk_test_…) : les paiements ne sont pas réels.</summary>
        bool IsTestMode => false;

        /// <summary>
        /// Empreinte de la carte d'un paiement (PaymentIntent → LatestCharge → PaymentMethodDetails.Card.Fingerprint) :
        /// même carte = même empreinte (anti-abus des codes promo). Null si inconnue (autre moyen de paiement, erreur).
        /// </summary>
        Task<string?> GetCardFingerprintAsync(string paymentIntentId, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    public class StripePaymentGateway : IPaymentGateway
    {
        private readonly StripeOptions _options;
        private readonly ILogger<StripePaymentGateway> _logger;

        public StripePaymentGateway(IOptionsSnapshot<StripeOptions> options, ILogger<StripePaymentGateway> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.SecretKey);
        public bool IsTestMode => _options.SecretKey?.Trim() is { } k && (k.StartsWith("sk_test_") || k.StartsWith("rk_test_"));

        private StripeClient Client()
        {
            if (!IsConfigured) throw new PaymentException("Paiement indisponible : la clé Stripe n'est pas configurée.");
            return new StripeClient(_options.SecretKey);
        }

        public async Task<PaymentSession> CreateSessionAsync(Order order, string successUrl, string cancelUrl, string? publicMediaBaseUrl,
            IReadOnlyDictionary<int, string>? titles = null, CancellationToken ct = default)
        {
            var lang = Mimiarte.I18n.Texts.Normalize(order.Language);
            var expiresAt = DateTime.UtcNow.AddHours(2);
            var options = new SessionCreateOptions
            {
                Mode = "payment",
                // Page de paiement dans la langue de la commande (l'arabe : choix automatique de Stripe).
                Locale = order.Language is "en" or "de" or "es" or "it" or "zh" or "fr" ? order.Language : "auto",
                SuccessUrl = successUrl,
                CancelUrl = cancelUrl,
                CustomerEmail = order.Email,
                ClientReferenceId = order.Number,
                Metadata = new Dictionary<string, string> { ["order_number"] = order.Number },
                PaymentIntentData = new SessionPaymentIntentDataOptions
                {
                    Description = $"Commande {order.Number} — Mimiarte",
                    Metadata = new Dictionary<string, string> { ["order_number"] = order.Number },
                },
                // La session expire au bout de 2 h : la commande non payée est alors abandonnée.
                ExpiresAt = expiresAt,
                LineItems = order.Items.Select(i => new SessionLineItemOptions
                {
                    Quantity = i.Quantity,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = order.Currency.ToLowerInvariant(),
                        UnitAmount = i.UnitPriceCents,
                        ProductData = new SessionLineItemPriceDataProductDataOptions
                        {
                            // Nom et finition dans la langue de la commande (la commande, elle, garde le français).
                            Name = titles?.GetValueOrDefault(i.ArtworkId) ?? i.ArtworkTitle,
                            // Prix unitaire déjà remisé (promotion et code promo) ; la ligne rappelle le code appliqué.
                            Description = $"{Mimiarte.I18n.Texts.Label(lang, i.FinishLabel)} · {i.SizeLabel}"
                                + (i.CodeDiscountCents is > 0 && !string.IsNullOrEmpty(order.PromoCode) ? $" · {Mimiarte.I18n.Texts.T(lang, "Code promo {code}", ("code", order.PromoCode))}" : ""),
                            Images = PublicImage(i.ArtworkImage, publicMediaBaseUrl) is { } img ? new List<string> { img } : null,
                        },
                    },
                }).ToList(),
            };
            if (order.ShippingCents > 0)
                options.LineItems.Add(new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = order.Currency.ToLowerInvariant(),
                        UnitAmount = order.ShippingCents,
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = Mimiarte.I18n.Texts.T(lang, "Livraison") },
                    },
                });

            try
            {
                var session = await new SessionService(Client()).CreateAsync(options, cancellationToken: ct);
                return new PaymentSession(session.Id, session.Url, session.ExpiresAt == default ? expiresAt : DateTime.SpecifyKind(session.ExpiresAt, DateTimeKind.Utc));
            }
            catch (StripeException ex)
            {
                _logger.LogWarning(ex, "Stripe refuse la session de paiement de {Number} : {Message}", order.Number, ex.Message);
                throw new PaymentException("Le paiement n'a pas pu être préparé. Réessayez dans un instant.", ex);
            }
        }

        /// <summary>Stripe n'accepte que des images publiques en https (pas localhost).</summary>
        private static string? PublicImage(string? path, string? baseUrl)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var url = path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : $"{baseUrl?.TrimEnd('/')}{path}";
            return url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.Contains("localhost", StringComparison.OrdinalIgnoreCase) ? url : null;
        }

        public PaymentNotification? ReadWebhook(string rawBody, string? signatureHeader)
        {
            if (string.IsNullOrWhiteSpace(_options.WebhookSecret))
            {
                _logger.LogWarning("Notification Stripe ignorée : Stripe:WebhookSecret n'est pas configuré.");
                return null;
            }
            if (string.IsNullOrWhiteSpace(signatureHeader)) return null;

            Event ev;
            try
            {
                ev = EventUtility.ConstructEvent(rawBody, signatureHeader, _options.WebhookSecret, throwOnApiVersionMismatch: false);
            }
            catch (StripeException ex)
            {
                _logger.LogWarning("Notification Stripe rejetée : {Message}", ex.Message);
                return null;
            }

            if (ev.Data?.Object is Session s)
            {
                s.Metadata ??= new Dictionary<string, string>();
                var number = s.ClientReferenceId ?? s.Metadata.GetValueOrDefault("order_number");
                return new PaymentNotification(ev.Id, ev.Type, s.Id, s.PaymentStatus == "paid", s.PaymentIntentId, number);
            }
            return new PaymentNotification(ev.Id, ev.Type, null, false, null, null);
        }

        public async Task<PaymentSessionState?> GetSessionAsync(string sessionId, CancellationToken ct = default)
        {
            try
            {
                var s = await new SessionService(Client()).GetAsync(sessionId, cancellationToken: ct);
                return new PaymentSessionState(s.Id, s.PaymentStatus == "paid", s.Status == "expired", s.PaymentIntentId);
            }
            catch (StripeException ex)
            {
                _logger.LogWarning("Lecture de la session Stripe {Session} impossible : {Message}", sessionId, ex.Message);
                return null;
            }
        }

        public async Task<string?> GetCardFingerprintAsync(string paymentIntentId, CancellationToken ct = default)
        {
            var intent = await new PaymentIntentService(Client()).GetAsync(paymentIntentId,
                new PaymentIntentGetOptions { Expand = new List<string> { "latest_charge" } }, cancellationToken: ct);
            return intent.LatestCharge?.PaymentMethodDetails?.Card?.Fingerprint;
        }

        public async Task<string> RefundAsync(string paymentIntentId, CancellationToken ct = default)
        {
            try
            {
                var refund = await new RefundService(Client()).CreateAsync(new RefundCreateOptions { PaymentIntent = paymentIntentId }, cancellationToken: ct);
                return refund.Id;
            }
            catch (StripeException ex)
            {
                _logger.LogWarning("Remboursement Stripe refusé ({Intent}) : {Message}", paymentIntentId, ex.Message);
                throw new PaymentException($"Stripe refuse le remboursement : {ex.StripeError?.Message ?? ex.Message}", ex);
            }
        }
    }
}
