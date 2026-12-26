using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Services.Marketing;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>
    /// Vie d'une commande après sa création : paiement validé → e-mail de confirmation → envoi automatique au fabricant
    /// → suivi de fabrication (notifications + relecture périodique) → expédition → livraison ; et les actions de l'admin
    /// (renvoi au fabricant, suivi du colis, avancement simulé, annulation / remboursement, note interne).
    /// Chaque changement est inscrit au journal de la commande.
    /// </summary>
    public class OrderWorkflow
    {
        public const string StripeSource = "stripe";

        private readonly IOrderRepository _orders;
        private readonly IFulfillmentProviderResolver _providers;
        private readonly IPrintFileLinkService _links;
        private readonly IArtworkService _artworks;
        private readonly IEmailService _email;
        private readonly IPaymentGateway _payments;
        private readonly IPaymentGate _gate;
        private readonly SiteUrls _urls;
        private readonly IOptionsSnapshot<OrderOptions> _options;
        private readonly ILogger<OrderWorkflow> _logger;
        private readonly Mimiarte.Api.Services.Emails.IEmailRecipientFilter? _recipients;
        private readonly Mimiarte.Domain.Services.ICustomerService? _customers;
        private readonly Mimiarte.Api.Services.Emails.IOrderEmailTemplates? _orderTemplates;
        private readonly Mimiarte.Api.Services.Tracking.ICarrierTrackingService? _tracking;
        private readonly IOptionsMonitor<Mimiarte.Api.Services.Tracking.TrackingOptions>? _trackingOptions;

        private readonly Mimiarte.Api.Services.Translations.TranslationService? _translations;
        private readonly ISignedPrintFileStore? _signedFiles;
        private readonly IPrintFileStorage? _printFiles;
        private readonly Mimiarte.Domain.Promotions.IPromoCodeStore? _promoCodes;
        private readonly IMetaCapiTracker? _metaCapi;

        /// <summary>Code renvoyé quand l'envoi attend un fichier signé (manquant ou altéré).</summary>
        public const string SignedFileCode = "FICHIER_SIGNE";

        public OrderWorkflow(IOrderRepository orders, IFulfillmentProviderResolver providers, IPrintFileLinkService links,
            IArtworkService artworks, IEmailService email, IPaymentGateway payments, IPaymentGate gate, SiteUrls urls,
            IOptionsSnapshot<OrderOptions> options, ILogger<OrderWorkflow> logger,
            Mimiarte.Api.Services.Emails.IEmailRecipientFilter? recipients = null,
            Mimiarte.Domain.Services.ICustomerService? customers = null,
            Mimiarte.Api.Services.Emails.IOrderEmailTemplates? orderTemplates = null,
            Mimiarte.Api.Services.Tracking.ICarrierTrackingService? tracking = null,
            IOptionsMonitor<Mimiarte.Api.Services.Tracking.TrackingOptions>? trackingOptions = null,
            Mimiarte.Api.Services.Translations.TranslationService? translations = null,
            ISignedPrintFileStore? signedFiles = null,
            IPrintFileStorage? printFiles = null,
            Mimiarte.Domain.Promotions.IPromoCodeStore? promoCodes = null,
            Mimiarte.Domain.Repositories.IEmailRepository? emailLog = null)
        {
            _emailLog = emailLog;   // historique des e-mails (Admin › E-mails › Historique) ; facultatif pour les tests
            _promoCodes = promoCodes;   // codes promo : utilisation au paiement, libération à l'abandon (facultatif pour les tests)
            _printFiles = printFiles;   // HD actuel : son sha256 doit être la source des fichiers signés (sans lui : rien ne part)
            _signedFiles = signedFiles;   // sans magasin : aucun fichier signé, donc rien ne part (jamais de repli sur le HD)
            _translations = translations;   // titres des œuvres dans la langue de la commande (facultatif pour les tests)
            _tracking = tracking;   // suivi des colis chez le transporteur (facultatif pour les tests)
            _trackingOptions = trackingOptions;
            _orderTemplates = orderTemplates;   // e-mails de commande modifiés dans l'admin (facultatif : sinon l'e-mail d'origine)
            _customers = customers;   // consentement aux offres après achat (facultatif pour les tests)
            _recipients = recipients;   // adresses bannies : aucun e-mail ne leur part (facultatif pour les tests)
            _orders = orders;
            _providers = providers;
            _links = links;
            _artworks = artworks;
            _email = email;
            _payments = payments;
            _gate = gate;
            _urls = urls;
            _options = options;
            _logger = logger;
        }

        /// <summary>
        /// Constructeur choisi par l'injection de dépendances (le plus long) : le même, avec l'API Conversions de Meta.
        /// </summary>
        public OrderWorkflow(IMetaCapiTracker metaCapi, IOrderRepository orders, IFulfillmentProviderResolver providers, IPrintFileLinkService links,
            IArtworkService artworks, IEmailService email, IPaymentGateway payments, IPaymentGate gate, SiteUrls urls,
            IOptionsSnapshot<OrderOptions> options, ILogger<OrderWorkflow> logger,
            Mimiarte.Api.Services.Emails.IEmailRecipientFilter? recipients = null,
            Mimiarte.Domain.Services.ICustomerService? customers = null,
            Mimiarte.Api.Services.Emails.IOrderEmailTemplates? orderTemplates = null,
            Mimiarte.Api.Services.Tracking.ICarrierTrackingService? tracking = null,
            IOptionsMonitor<Mimiarte.Api.Services.Tracking.TrackingOptions>? trackingOptions = null,
            Mimiarte.Api.Services.Translations.TranslationService? translations = null,
            ISignedPrintFileStore? signedFiles = null,
            IPrintFileStorage? printFiles = null,
            Mimiarte.Domain.Promotions.IPromoCodeStore? promoCodes = null,
            Mimiarte.Domain.Repositories.IEmailRepository? emailLog = null)
            : this(orders, providers, links, artworks, email, payments, gate, urls, options, logger, recipients, customers, orderTemplates,
                tracking, trackingOptions, translations, signedFiles, printFiles, promoCodes, emailLog)
        {
            _metaCapi = metaCapi;
        }

        // ================================================================== paiement

        /// <summary>Titres des œuvres dans la langue de la commande ; en cas de souci, null (le français de la commande).</summary>
        private async Task<IReadOnlyDictionary<int, string>?> TranslatedTitlesAsync(Order order)
        {
            if (_translations == null) return null;
            try { return await _translations.ArtworkTitlesAsync(order.Items.Select(i => i.ArtworkId), order.Language); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Titres traduits indisponibles pour la commande {Number} : e-mail avec les titres français.", order.Number);
                return null;
            }
        }

        /// <summary>
        /// Client acheteur avec compte : offres sur des œuvres analogues sauf refus coché au paiement (« soft opt-in »,
        /// art. L.34-5 CPCE). Une ancienne désinscription est toujours respectée. Un échec ne bloque jamais la commande.
        /// </summary>
        private async Task ApplyOffersConsentAsync(Order order, string author)
        {
            if (_customers == null || string.IsNullOrEmpty(order.UserId)) return;
            try
            {
                if (await _customers.ApplyPurchaseConsentAsync(order.UserId, order.OffersOptOut))
                    Log(order, null, order.OffersOptOut
                        ? "Client désinscrit des e-mails d’offres (refus coché au paiement)."
                        : "Client inscrit aux e-mails d’offres à la suite de son achat (aucun refus au paiement).", author);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Consentement aux offres de la commande {Number} non enregistré.", order.Number);
            }
        }

        /// <summary>
        /// Paiement validé. Idempotent : si la commande n'est plus « en attente de paiement », rien n'est refait
        /// (ni e-mail, ni second envoi au fabricant). Renvoie true si le paiement vient d'être enregistré.
        /// </summary>
        public async Task<bool> ConfirmPaymentAsync(Order order, string? paymentIntentId, string author, string? note = null, bool free = false)
        {
            var now = DateTime.UtcNow;
            if (!await _orders.TryMarkPaidAsync(order.Id, paymentIntentId, now))
            {
                _logger.LogInformation("Paiement de {Number} déjà enregistré : rien à refaire.", order.Number);
                return false;
            }

            var fresh = await _orders.GetByIdAsync(order.Id) ?? order;
            fresh.Status = OrderStatuses.Confirmed;
            fresh.PaidAt ??= now;
            Log(fresh, OrderStatuses.Confirmed,
                (free ? "Commande gratuite (rien à payer) : validée sans paiement."
                    : fresh.PaymentMode == PaymentModes.Test ? "Paiement de test validé (simulation, aucun débit)." : "Paiement validé par Stripe.") + (note != null ? $" {note}" : ""),
                author);
            await ApplyOffersConsentAsync(fresh, author);
            var promoFlag = await MarkPromoCodeUsedAsync(fresh, paymentIntentId ?? fresh.StripePaymentIntentId, author);
            await _orders.UpdateAsync(fresh);
            _logger.LogInformation("Commande {Number} payée ({Total} centimes).", fresh.Number, fresh.TotalCents);
            // Meta : Purchase, seulement si la confirmation vient de Stripe (webhook ou relecture de la session), jamais pour un
            // paiement de test ni un statut changé dans l'admin. Dépôt en mémoire, envoi en arrière-plan : jamais bloquant.
            if (author == OrderAuthors.Stripe)
            {
                try { _metaCapi?.PaymentConfirmed(MetaPurchaseFactory.From(fresh)); }
                catch (Exception ex) { _logger.LogWarning("API Conversions : Purchase de {Number} non déposé ({Type}).", fresh.Number, ex.GetType().Name); }
            }

            var titles = await TranslatedTitlesAsync(fresh);
            await SendAsync(fresh, OrderEmails.Confirmation(fresh, _urls, titles), fresh.Email, "confirmation", template: Mimiarte.Domain.Emails.OrderEmailCodes.Confirmation);
            await SendAsync(fresh, OrderEmails.NewOrderInternal(fresh, _urls), null, "notification à l’équipe", logFailure: false);

            await SubmitAsync(fresh, OrderAuthors.System);
            if (promoFlag != null) await FlagAsync(fresh, promoFlag);
            return true;
        }

        /// <summary>
        /// Signalement posé APRÈS l'envoi au fabricant (un envoi réussi remet le point d'attention à zéro) : il reste dans
        /// « À traiter » et part vers Telegram « Alerts » (NotifyingOrderRepository) à l'enregistrement.
        /// </summary>
        private async Task FlagAsync(Order order, string text)
        {
            try
            {
                var latest = await _orders.GetByIdAsync(order.Id) ?? order;
                if (latest.Attention?.Contains(text, StringComparison.Ordinal) == true) return;
                latest.Attention = string.IsNullOrWhiteSpace(latest.Attention) ? text : $"{latest.Attention} {text}";
                await _orders.UpdateAsync(latest);
            }
            catch (Exception ex) { _logger.LogError(ex, "Signalement de la commande {Number} non enregistré : {Text}", order.Number, text); }
        }

        /// <summary>
        /// Notification Stripe vérifiée. Idempotente : un même événement (même identifiant) n'est jamais traité deux fois,
        /// et une commande déjà payée ne l'est jamais une seconde fois (TryMarkPaidAsync atomique).
        /// </summary>
        public async Task<string> HandlePaymentNotificationAsync(PaymentNotification n)
        {
            if (await _orders.WebhookEventExistsAsync(StripeSource, n.EventId)) return "déjà traité";

            string outcome;
            switch (n.Type)
            {
                case "checkout.session.completed":
                case "checkout.session.async_payment_succeeded":
                {
                    var order = await FindAsync(n);
                    if (order == null) { outcome = "commande inconnue"; break; }
                    if (!n.Paid) { outcome = "paiement pas encore validé"; break; }
                    outcome = await ConfirmPaymentAsync(order, n.PaymentIntentId, OrderAuthors.Stripe) ? "commande confirmée" : "déjà payée";
                    break;
                }
                case "checkout.session.expired":
                case "checkout.session.async_payment_failed":
                {
                    var order = await FindAsync(n);
                    if (order is { Status: OrderStatuses.PendingPayment })
                    {
                        order.Status = OrderStatuses.Cancelled;
                        order.CancelledAt = DateTime.UtcNow;
                        Log(order, OrderStatuses.Cancelled, "Paiement non finalisé (session Stripe expirée ou refusée).", OrderAuthors.Stripe);
                        await ReleasePromoCodeAsync(order, n.Type == "checkout.session.expired" ? "session Stripe expirée" : "paiement refusé");
                        await _orders.UpdateAsync(order);
                        outcome = "commande abandonnée";
                    }
                    else outcome = "rien à faire";
                    break;
                }
                default:
                    outcome = "événement ignoré";
                    break;
            }

            await _orders.RecordWebhookEventAsync(StripeSource, n.EventId, n.Type);
            return outcome;
        }

        private async Task<Order?> FindAsync(PaymentNotification n)
            => (n.SessionId != null ? await _orders.GetByStripeSessionAsync(n.SessionId) : null)
               ?? (n.OrderNumber != null ? await _orders.GetByNumberAsync(n.OrderNumber) : null);

        /// <summary>
        /// Secours quand la notification Stripe n'est pas (encore) arrivée : relit la session chez Stripe.
        /// Appelé à l'affichage du suivi d'une commande en attente de paiement.
        /// </summary>
        public async Task<Order> ReconcileAsync(Order order)
        {
            if (order.Status != OrderStatuses.PendingPayment || order.PaymentMode != PaymentModes.Stripe
                || order.StripeSessionId == null || !_payments.IsConfigured || order.CreatedAt < DateTime.UtcNow.AddDays(-2))
                return order;

            var state = await _payments.GetSessionAsync(order.StripeSessionId);
            if (state is { Paid: true })
                await ConfirmPaymentAsync(order, state.PaymentIntentId, OrderAuthors.Stripe, "(constaté à la relecture de la session)");
            return await _orders.GetByIdAsync(order.Id) ?? order;
        }

        // ================================================================== codes promo

        /// <summary>
        /// Paiement confirmé : l'utilisation du code passe à « used » avec l'empreinte de la carte (lue chez Stripe). Si cette
        /// carte a déjà servi pour CE code sur une autre commande payée, la commande est SIGNALÉE (journal ici, point d'attention
        /// et alerte Telegram « Alerts » après l'envoi au fabricant) ; pas de remboursement automatique. Erreur journalisée, jamais bloquante.
        /// </summary>
        /// <returns>Texte du signalement à poser sur la commande (carte déjà utilisée pour ce code), ou null.</returns>
        private async Task<string?> MarkPromoCodeUsedAsync(Order order, string? paymentIntentId, string author)
        {
            if (_promoCodes == null || order.PromoCodeId == null) return null;
            string? fingerprint = null;
            if (!string.IsNullOrEmpty(paymentIntentId) && order.PaymentMode == PaymentModes.Stripe && _payments.IsConfigured)
            {
                try { fingerprint = await _payments.GetCardFingerprintAsync(paymentIntentId); }
                catch (Exception ex) { _logger.LogWarning(ex, "Empreinte de carte illisible pour {Number} (code promo {Code}).", order.Number, order.PromoCode); }
            }
            try
            {
                var redemption = await _promoCodes.MarkUsedAsync(order.Id, fingerprint, DateTime.UtcNow);
                if (redemption == null)
                {
                    _logger.LogWarning("Commande {Number} payée avec le code {Code} sans réservation enregistrée.", order.Number, order.PromoCode);
                    return null;
                }
                Log(order, null, $"Code promo {order.PromoCode} utilisé{(fingerprint == null ? " (empreinte de carte inconnue)" : "")}.", author);
                if (redemption.Flagged)
                {
                    var text = $"Code promo {order.PromoCode} : cette carte a déjà servi pour ce code sur une autre commande payée (une fois par personne). Vérifiez la commande ; aucun remboursement automatique.";
                    Log(order, null, text, OrderAuthors.System);
                    return text;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Utilisation du code promo {Code} de {Number} non enregistrée.", order.PromoCode, order.Number);
            }
            return null;
        }

        /// <summary>
        /// Session expirée, paiement refusé ou abandonné, commande annulée : l'utilisation du code est libérée (le client peut
        /// le réutiliser). À appeler AVANT l'enregistrement de la commande (la ligne du journal en fait partie). Jamais bloquant.
        /// </summary>
        public async Task ReleasePromoCodeAsync(Order order, string why)
        {
            if (_promoCodes == null || order.PromoCodeId == null) return;
            try
            {
                if (await _promoCodes.ReleaseAsync(order.Id))
                    Log(order, null, $"Code promo {order.PromoCode} libéré ({why}).", OrderAuthors.System);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Code promo {Code} de {Number} non libéré.", order.PromoCode, order.Number);
            }
        }

        // ================================================================== fabrication

        /// <summary>
        /// Envoie la commande au fabricant actif (Fulfillment:Provider, repli manuel si non configuré).
        /// Chaque ligne part avec le fichier SIGNÉ de sa tranche (P, M ou G, <see cref="SignatureTranche"/>), par lien signé
        /// temporaire. Fichier de la tranche absent ou altéré : rien ne part, la commande reste « confirmée » avec un point
        /// d'attention (jamais de repli sur le HD non signé ni sur l'image du site).
        /// </summary>
        public async Task<OperationResult<Order>> SubmitAsync(Order order, string author, bool confirmUncertain = false)
        {
            if (order.Status is not (OrderStatuses.Confirmed or OrderStatuses.Incident))
                return OperationResult<Order>.Invalid("Seule une commande payée, pas encore partie en fabrication (ou en incident), peut être envoyée au fabricant.");

            // Maintenance : rien ne part chez le fabricant (envoi automatique après paiement ET bouton « Renvoyer »).
            // La commande payée reste « confirmée », avec un point d'attention : l'équipe la renvoie après la réouverture.
            if (await _gate.IsSuspendedAsync())
            {
                if (order.Attention != PaymentGateRules.SubmitSuspended)
                {
                    order.Attention = PaymentGateRules.SubmitSuspended;
                    Log(order, null, PaymentGateRules.SubmitSuspended, author);
                    await _orders.UpdateAsync(order);
                }
                _logger.LogWarning("Commande {Number} : envoi au fabricant suspendu (maintenance).", order.Number);
                return OperationResult<Order>.Conflict(PaymentGateRules.SubmitSuspended, PaymentGateRules.Code);
            }

            // Le fabricant n'a pas d'anti-doublon (pas de clé d'idempotence chez Printumo) : après un envoi resté sans
            // réponse, la commande a peut-être été créée. On ne renvoie qu'après vérification confirmée par l'équipe.
            if (IsUncertainSubmit(order) && !confirmUncertain)
                return OperationResult<Order>.Conflict(
                    "Le précédent envoi est resté sans réponse : la commande existe peut-être déjà chez le fabricant. "
                    + "Vérifiez dans son espace qu’elle n’y est pas, puis confirmez le renvoi.");

            var provider = _providers.Current;
            var lifetime = TimeSpan.FromDays(Math.Max(1, _options.Value.PrintFileLinkDays));
            var items = new List<FulfillmentItem>();
            var sentFiles = new List<string>();
            var hdShas = new Dictionary<int, string?>();
            foreach (var item in order.Items)
            {
                var artwork = await _artworks.GetArtworkByIdAsync(item.ArtworkId);
                if (artwork == null)
                    return await FailSubmitAsync(order, author, $"œuvre « {item.ArtworkTitle} » introuvable.");
                var tranche = TrancheOf(artwork, item);
                if (tranche == null)
                    return await FailSubmitAsync(order, author, $"taille réelle inconnue pour « {item.ArtworkTitle} » ({item.Support} {item.Size}) : tranche du fichier signé impossible à choisir.");

                if (!hdShas.TryGetValue(item.ArtworkId, out var hdSha))
                    hdShas[item.ArtworkId] = hdSha = _printFiles?.Sha256Of(artwork.PrintFilePath);
                var (state, entry) = _signedFiles?.Verify(item.ArtworkId, tranche, hdSha) ?? (SignedFileState.Missing, null);
                if (state != SignedFileState.Ok || entry == null)
                    return await SuspendForSignedFileAsync(order, author, state switch
                    {
                        SignedFileState.Altered => $"Fichier signé {tranche} altéré pour « {item.ArtworkTitle} » (empreinte différente du manifeste) : redéposez-le, puis Renvoyer au fabricant.",
                        SignedFileState.Obsolete => $"Fichier signé {tranche} tiré d’un ancien HD pour « {item.ArtworkTitle} » (HD remplacé, absent ou illisible) : redéposez-le, puis Renvoyer au fabricant.",
                        _ => $"Fichier signé {tranche} manquant pour « {item.ArtworkTitle} » : déposez-le, puis Renvoyer au fabricant.",
                    });

                var url = _links.CreateSignedUrl(item.ArtworkId, tranche, lifetime);
                items.Add(new FulfillmentItem(new PrintSpec(item.Support, item.Size, item.Frame, item.Mat), url, item.Quantity, order.Number));
                sentFiles.Add($"« {item.ArtworkTitle} » {item.Support} {item.Size} : fichier signé {tranche}, sha256 {entry.Sha256}");
            }

            // Destinataire : celui de l'adresse de livraison (carnet), sinon le client.
            var address = new FulfillmentAddress(order.RecipientFirstName, order.RecipientLastName, order.Email, order.AddressLine1, order.AddressLine2,
                order.PostalCode, order.City, order.Country, order.Phone, order.ShippingCompany);
            var webhook = _urls.Api.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? $"{_urls.Api}/api/webhooks/fulfillment/{provider.Name}" : null;

            FulfillmentSubmitResult result;
            try
            {
                result = await provider.SubmitAsync(new FulfillmentOrderRequest(order.Number, address, items, webhook));
            }
            catch (FulfillmentException ex)
            {
                return await FailSubmitAsync(order, author, ex.Message);
            }
            catch (HttpRequestException ex) when (ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                                                      or HttpRequestError.SecureConnectionError)
            {
                // Connexion jamais établie : la demande n'est pas partie, un renvoi est sans risque.
                return await FailSubmitAsync(order, author, $"{provider.DisplayName} injoignable ({ex.Message}).");
            }
            catch (HttpRequestException ex)
            {
                return await FailUncertainSubmitAsync(order, author, provider.DisplayName, $"connexion coupée ({ex.Message})");
            }
            catch (TaskCanceledException)
            {
                return await FailUncertainSubmitAsync(order, author, provider.DisplayName, "délai de réponse dépassé");
            }

            var now = DateTime.UtcNow;
            order.Provider = result.Provider;
            order.ProviderOrderId = result.ProviderOrderId;
            order.ProviderStatus = result.Status.ToString();
            order.SubmittedAt = now;
            order.LastSyncAt = now;
            var status = OrderTracking.FromFulfillment(result.Status);
            order.Status = OrderStatuses.Rank(status) >= OrderStatuses.Rank(OrderStatuses.Preparation) ? status : OrderStatuses.Preparation;
            Log(order, order.Status, $"Envoyée à {provider.DisplayName} (référence {result.ProviderOrderId}).", author);
            foreach (var line in sentFiles) Log(order, null, $"Fichier envoyé : {line}.", OrderAuthors.System);
            foreach (var w in result.Warnings) Log(order, null, $"{provider.DisplayName} : {w}", OrderAuthors.Provider);

            var attention = new List<string>();
            if (provider.Name == ManualFulfillmentProvider.ProviderName)
                attention.Add("Fabrication manuelle : aucun fabricant automatique n’est configuré. Faites fabriquer et expédier cette commande, puis saisissez le suivi.");
            order.Attention = attention.Count > 0 ? string.Join(" ", attention) : null;

            await _orders.UpdateAsync(order);
            return OperationResult<Order>.Ok(order);
        }

        /// <summary>
        /// Tranche du fichier signé d'une ligne : largeur horizontale réellement imprimée (orientation lue sur le fichier HD,
        /// sinon sur l'image du site). Null si la taille réelle est inconnue.
        /// </summary>
        public static string? TrancheOf(Mimiarte.Domain.Models.Artwork artwork, OrderItem item)
        {
            var (w, h) = (artwork.PrintWidth ?? artwork.ImageWidth ?? 0, artwork.PrintHeight ?? artwork.ImageHeight ?? 0);
            if (w <= 0 || h <= 0) return null;
            return SignatureTranche.For(item.Support, item.Size, SignatureTranche.IsLandscape(w, h), item.Mat);
        }

        /// <summary>Fichier signé manquant ou altéré : rien ne part, la commande reste au même statut, point d'attention posé.</summary>
        private async Task<OperationResult<Order>> SuspendForSignedFileAsync(Order order, string author, string message)
        {
            _logger.LogWarning("Commande {Number} : envoi au fabricant suspendu : {Message}", order.Number, message);
            if (order.Attention != message)
            {
                order.Attention = message;
                Log(order, null, message, author);
                await _orders.UpdateAsync(order);
            }
            return OperationResult<Order>.Conflict(message, SignedFileCode);
        }

        /// <summary>Début du point d'attention posé après un envoi resté sans réponse (lu par <see cref="IsUncertainSubmit"/> et par l'admin).</summary>
        public const string UncertainSubmitPrefix = "Envoi incertain";

        public static bool IsUncertainSubmit(Order order) =>
            order.ProviderOrderId == null && order.Attention?.StartsWith(UncertainSubmitPrefix, StringComparison.Ordinal) == true;

        private async Task<OperationResult<Order>> FailUncertainSubmitAsync(Order order, string author, string provider, string reason)
        {
            var who = $"{order.RecipientFirstName ?? order.FirstName} {order.RecipientLastName ?? order.LastName}".Trim();
            var message = $"{UncertainSubmitPrefix} : {provider} n’a pas répondu ({reason}). La commande a peut-être été créée chez lui. "
                + $"Vérifiez dans votre espace {provider} s’il existe une commande pour {who}, {order.PostalCode} {order.City}, passée vers "
                + $"{DateTime.UtcNow:dd/MM/yyyy HH:mm} UTC, avant de renvoyer : un doublon serait fabriqué et facturé deux fois.";
            _logger.LogWarning("Commande {Number} : {Message}", order.Number, message);
            order.Attention = message;
            Log(order, null, message, author);
            await _orders.UpdateAsync(order);
            return OperationResult<Order>.Invalid(message);
        }

        private async Task<OperationResult<Order>> FailSubmitAsync(Order order, string author, string reason)
        {
            var message = $"Envoi au fabricant impossible : {reason}";
            _logger.LogWarning("Commande {Number} : {Message}", order.Number, message);
            order.Attention = message + " Corrigez puis utilisez « Renvoyer au fabricant ».";
            Log(order, null, message, author);
            await _orders.UpdateAsync(order);
            return OperationResult<Order>.Invalid(message);
        }

        /// <summary>
        /// Applique l'état lu chez le fabricant (notification ou relecture). Ne fait jamais reculer une commande ;
        /// e-mail au client à l'expédition et à la livraison. Renvoie true si quelque chose a changé.
        /// </summary>
        public async Task<bool> ApplyProviderStateAsync(Order order, FulfillmentOrderState state, string author)
        {
            var changed = false;
            order.LastSyncAt = DateTime.UtcNow;

            var raw = state.RawStatus ?? state.Status.ToString();
            if (!string.Equals(raw, order.ProviderStatus, StringComparison.Ordinal))
            {
                Log(order, null, $"Statut fabricant : {raw}{(state.Error != null ? $" ({state.Error})" : "")}.", author);
                order.ProviderStatus = raw;
                changed = true;
            }

            var shipment = state.Shipments.LastOrDefault(s => !string.IsNullOrWhiteSpace(s.TrackingNumber) || !string.IsNullOrWhiteSpace(s.TrackingUrl))
                ?? state.Shipments.LastOrDefault();
            if (shipment != null && (shipment.TrackingNumber != order.TrackingNumber || shipment.TrackingUrl != order.TrackingUrl || shipment.Carrier != order.Carrier)
                && (shipment.TrackingNumber ?? shipment.TrackingUrl ?? shipment.Carrier) != null)
            {
                order.Carrier = shipment.Carrier ?? order.Carrier;
                order.TrackingNumber = shipment.TrackingNumber ?? order.TrackingNumber;
                order.TrackingUrl = shipment.TrackingUrl ?? order.TrackingUrl;
                Log(order, null, $"Colis : {order.Carrier ?? "transporteur"} {order.TrackingNumber}".Trim() + ".", author);
                CheckCarrierIsKnown(order, author);
                changed = true;
            }

            var target = OrderTracking.FromFulfillment(state.Status, state.Shipments.Count > 0);
            string? email = null;
            if (order.Status is OrderStatuses.Cancelled or OrderStatuses.Refunded or OrderStatuses.PendingPayment)
            {
                // Commande close (ou pas payée) : on note seulement l'information du fabricant.
            }
            else if (order.AutoUpdateLocked)
            {
                // Gérée à la main par l'équipe : l'information du fabricant est notée, le statut ne bouge pas.
            }
            else if (target == OrderStatuses.Incident)
            {
                if (order.Status != OrderStatuses.Incident)
                {
                    order.Status = OrderStatuses.Incident;
                    order.Attention = $"Incident chez le fabricant : {state.Error ?? raw}. Contactez-le ou renvoyez la commande.";
                    Log(order, OrderStatuses.Incident, order.Attention, author);
                    changed = true;
                }
            }
            else if (target == OrderStatuses.Cancelled)
            {
                order.Status = OrderStatuses.Cancelled;
                order.CancelledAt ??= DateTime.UtcNow;
                order.Attention = "Annulée par le fabricant : vérifiez avec lui et remboursez le client si besoin.";
                Log(order, OrderStatuses.Cancelled, order.Attention, author);
                await ReleasePromoCodeAsync(order, "commande annulée par le fabricant");
                changed = true;
            }
            else if (OrderStatuses.Rank(target) > OrderStatuses.Rank(order.Status)
                     || (order.Status == OrderStatuses.Incident && OrderStatuses.Rank(target) >= OrderStatuses.Rank(OrderStatuses.Preparation)))
            {
                email = SetStatus(order, target);
                Log(order, target, $"Étape : {OrderStatuses.Label(target)}.", author);
                changed = true;
            }

            await _orders.UpdateAsync(order);
            if (email != null) await SendStepEmailAsync(order, email);
            return changed;
        }

        /// <summary>Relit l'état d'une commande chez son fabricant (bouton de l'admin et tâche périodique).</summary>
        public async Task<OperationResult<Order>> SyncAsync(Order order, string author)
        {
            // Colis expédié sans fabricant automatique (saisie manuelle du suivi) : seul le transporteur est relu.
            if ((order.Provider == null || order.ProviderOrderId == null) && order.Status == OrderStatuses.Shipped && order.TrackingNumber != null)
            {
                await TrackParcelAsync(order, author, force: author != OrderAuthors.Provider);
                return OperationResult<Order>.Ok(order);
            }
            if (order.Provider == null || order.ProviderOrderId == null)
                return OperationResult<Order>.Invalid("Cette commande n’a pas encore été envoyée au fabricant.");
            var provider = _providers.Get(order.Provider);
            if (provider == null || !provider.IsConfigured)
                return OperationResult<Order>.Invalid($"Le fabricant « {order.Provider} » n’est pas configuré.");

            FulfillmentOrderState? state;
            try { state = await provider.GetOrderAsync(order.ProviderOrderId); }
            catch (Exception ex) when (ex is FulfillmentException or HttpRequestException or TaskCanceledException)
            {
                return OperationResult<Order>.Invalid($"Lecture chez {provider.DisplayName} impossible : {ex.Message}");
            }
            if (state == null)
            {
                // Fabrication manuelle (pas d'état distant) ou commande inconnue : on note seulement la relecture.
                order.LastSyncAt = DateTime.UtcNow;
                await _orders.UpdateAsync(order);
                return OperationResult<Order>.Ok(order);
            }
            await ApplyProviderStateAsync(order, state, author);
            if (order.Status == OrderStatuses.Shipped) await TrackParcelAsync(order, author, force: author != OrderAuthors.Provider);
            return OperationResult<Order>.Ok(order);
        }

        // ================================================================== suivi du colis chez le transporteur

        /// <summary>
        /// Alerte « nouveau transporteur » (conseil du support Printumo) : un nom ni suivi automatiquement ni connu comme
        /// « lien seulement » (GLS, DPD, Dachser…) est signalé à l'équipe. Le client a toujours le lien de suivi.
        /// </summary>
        private void CheckCarrierIsKnown(Order order, string author)
        {
            if (_tracking == null || string.IsNullOrWhiteSpace(order.Carrier)) return;
            if (_tracking.Find(order.Carrier) != null || _tracking.IsKnownLinkOnly(order.Carrier)) return;
            var text = $"Nouveau transporteur « {order.Carrier} » : il n’est pas suivi automatiquement. Le client a le lien de suivi ; "
                + "ajoutez-le à Tracking:LinkOnlyCarriers (ou demandez son suivi automatique), et surveillez la livraison.";
            order.Attention = order.Attention == null ? text : $"{order.Attention} {text}";
            Log(order, null, text, author);
        }

        /// <summary>
        /// Relit le colis chez son transporteur (DHL, UPS, FedEx : API officielles). Livré → « Livrée » + e-mail ;
        /// en cours de livraison → noté (visible par le client) ; incident → point « À traiter ». Sans suivi possible et sans
        /// nouvelle depuis Tracking:StaleAfterDays jours → « À vérifier ». Ne fait jamais reculer une commande ; ne touche
        /// pas à une commande gérée à la main.
        /// </summary>
        public async Task<bool> TrackParcelAsync(Order order, string author, bool force = false)
        {
            if (_tracking == null || order.Status != OrderStatuses.Shipped || order.AutoUpdateLocked) return false;
            var opts = _trackingOptions?.CurrentValue ?? new Mimiarte.Api.Services.Tracking.TrackingOptions();
            var tracker = _tracking.Find(order.Carrier);
            var changed = false;

            if (tracker is { IsConfigured: true } && !string.IsNullOrWhiteSpace(order.TrackingNumber)
                && (force || order.CarrierCheckedAt == null || order.CarrierCheckedAt < DateTime.UtcNow.AddHours(-Math.Max(1, opts.IntervalHours))))
            {
                Mimiarte.Domain.Tracking.ParcelState? state = null;
                try { state = await tracker.TrackAsync(order.TrackingNumber!); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    _logger.LogWarning("Suivi {Carrier} de la commande {Number} impossible : {Message}", tracker.DisplayName, order.Number, ex.Message);
                }
                order.CarrierCheckedAt = DateTime.UtcNow;
                changed = true;
                if (state != null) await ApplyParcelStateAsync(order, tracker.DisplayName, state, author);
            }

            // Pas de nouvelle de livraison depuis trop longtemps (transporteur sans suivi automatique, ou suivi muet).
            var staleSince = DateTime.UtcNow.AddDays(-Math.Max(1, opts.StaleAfterDays));
            if (order.Status == OrderStatuses.Shipped && order.ShippedAt < staleSince && order.Attention == null)
            {
                order.Attention = $"À vérifier : expédiée depuis plus de {opts.StaleAfterDays} jours sans confirmation de livraison. "
                    + "Ouvrez le lien de suivi du transporteur, puis changez le statut si le colis est livré.";
                Log(order, null, order.Attention, OrderAuthors.System);
                changed = true;
            }
            if (changed) await _orders.UpdateAsync(order);
            return changed;
        }

        private async Task ApplyParcelStateAsync(Order order, string carrier, Mimiarte.Domain.Tracking.ParcelState state, string author)
        {
            string? label = state.Status switch
            {
                Mimiarte.Domain.Tracking.ParcelStatus.OutForDelivery => "En cours de livraison",
                Mimiarte.Domain.Tracking.ParcelStatus.InTransit => "En transit",
                Mimiarte.Domain.Tracking.ParcelStatus.PreTransit => "Pris en charge prochainement",
                Mimiarte.Domain.Tracking.ParcelStatus.Exception => $"Incident : {state.Description ?? "à vérifier"}",
                Mimiarte.Domain.Tracking.ParcelStatus.Delivered => "Livré",
                _ => null,
            };
            if (label == null) return;   // réponse non reconnue : on ne change rien
            if (label.Length > 200) label = label[..200];

            if (!string.Equals(label, order.CarrierStatus, StringComparison.Ordinal))
            {
                order.CarrierStatus = label;
                Log(order, null, $"{carrier} : {label}{(state.Description != null && state.Status != Mimiarte.Domain.Tracking.ParcelStatus.Exception ? $" ({state.Description})" : "")}.", author);
            }

            if (state.Status == Mimiarte.Domain.Tracking.ParcelStatus.Exception)
            {
                var text = $"Incident {carrier} sur le colis : {state.Description ?? "voir le suivi"}. Vérifiez le suivi et contactez le client si besoin.";
                if (order.Attention?.Contains(text, StringComparison.Ordinal) != true)
                    order.Attention = order.Attention == null ? text : $"{order.Attention} {text}";
            }
            else if (state.Status == Mimiarte.Domain.Tracking.ParcelStatus.Delivered && order.Status == OrderStatuses.Shipped)
            {
                var email = SetStatus(order, OrderStatuses.Delivered);
                if (state.At is { } at && at <= DateTime.UtcNow) order.DeliveredAt = at;
                if (order.Attention?.StartsWith("À vérifier : expédiée", StringComparison.Ordinal) == true) order.Attention = null;
                Log(order, OrderStatuses.Delivered, $"Étape : Livrée (confirmé par {carrier}).", author);
                await _orders.UpdateAsync(order);
                if (email != null) await SendStepEmailAsync(order, email);
            }
        }

        // ================================================================== actions de l'admin

        /// <summary>Statuts que l'outil « Simuler l'avancement » peut atteindre.</summary>
        /// <summary>Verrou « gérée à la main » : ni le fabricant ni le transporteur ne changent plus le statut.</summary>
        public async Task<OperationResult<Order>> SetAutoUpdateLockedAsync(Order order, bool locked, string author)
        {
            if (order.AutoUpdateLocked == locked) return OperationResult<Order>.Ok(order);
            order.AutoUpdateLocked = locked;
            Log(order, null, locked ? "Mise à jour automatique bloquée : statut géré à la main." : "Mise à jour automatique réactivée.", author);
            await _orders.UpdateAsync(order);
            return OperationResult<Order>.Ok(order);
        }

        public static readonly string[] SimulableStatuses =
        {
            OrderStatuses.Confirmed, OrderStatuses.Preparation, OrderStatuses.Printing, OrderStatuses.Shipped, OrderStatuses.Delivered, OrderStatuses.Incident,
        };

        /// <summary>Fait avancer la commande à la main (outil de test tant que le fabricant est en sandbox, ou fabrication manuelle).</summary>
        public Task<OperationResult<Order>> AdvanceAsync(Order order, string status, string author)
            => ChangeStatusAsync(order, status, notifyCustomer: true, author);

        /// <summary>
        /// « Changer le statut » (admin) : n'importe quelle étape, y compris en arrière (erreur de saisie). L'e-mail
        /// d'expédition ou de livraison n'est envoyé que si <paramref name="notifyCustomer"/> et que la commande avance.
        /// </summary>
        public async Task<OperationResult<Order>> ChangeStatusAsync(Order order, string status, bool notifyCustomer, string author)
        {
            if (!SimulableStatuses.Contains(status)) return OperationResult<Order>.Invalid("Statut inconnu.");
            if (order.Status is OrderStatuses.Cancelled or OrderStatuses.Refunded)
                return OperationResult<Order>.Invalid("Commande annulée ou remboursée : elle ne peut plus avancer.");

            if (order.Status == OrderStatuses.PendingPayment)
            {
                if (status != OrderStatuses.Confirmed)
                    return OperationResult<Order>.Invalid("Commande non payée : simulez d’abord « Commande confirmée ».");
                // Valider à la main une commande non payée = un paiement : interdit en maintenance (admin compris).
                if (await _gate.IsSuspendedAsync())
                    return OperationResult<Order>.Conflict(PaymentGateRules.Message, PaymentGateRules.Code);
                await ConfirmPaymentAsync(order, null, author, "(avancement simulé depuis l’admin)");
                return OperationResult<Order>.Ok((await _orders.GetByIdAsync(order.Id))!);
            }
            if (status == order.Status) return OperationResult<Order>.Ok(order);

            string? email;
            if (status == OrderStatuses.Incident)
            {
                order.Status = OrderStatuses.Incident;
                order.Attention = "Incident simulé depuis l’admin.";
                email = null;
            }
            else
            {
                var forward = OrderStatuses.Rank(status) > OrderStatuses.Rank(order.Status) || order.Status == OrderStatuses.Incident;
                email = forward ? SetStatus(order, status) : null;
                order.Status = status;
                if (!forward)
                {
                    // Retour en arrière : les dates des étapes annulées sont effacées (elles seront reposées au besoin).
                    if (OrderStatuses.Rank(status) < OrderStatuses.Rank(OrderStatuses.Delivered)) order.DeliveredAt = null;
                    if (OrderStatuses.Rank(status) < OrderStatuses.Rank(OrderStatuses.Shipped)) order.ShippedAt = null;
                }
                if (order.Attention == "Incident simulé depuis l’admin.") order.Attention = null;
                if (status == OrderStatuses.Delivered && order.Attention?.StartsWith("À vérifier : expédiée", StringComparison.Ordinal) == true) order.Attention = null;
            }
            if (!notifyCustomer) email = null;
            Log(order, status, $"Statut changé à la main : {OrderStatuses.Label(status)}{(notifyCustomer ? "" : " (client non prévenu)")}.", author);
            await _orders.UpdateAsync(order);
            if (email != null) await SendStepEmailAsync(order, email);
            return OperationResult<Order>.Ok(order);
        }

        /// <summary>Saisit ou corrige le suivi du colis ; une commande pas encore expédiée passe à « Expédiée ».</summary>
        public async Task<OperationResult<Order>> SetTrackingAsync(Order order, string? carrier, string? number, string? url, string author)
        {
            if (url != null && !Uri.TryCreate(url, UriKind.Absolute, out var u) | (u != null && u.Scheme != "https" && u.Scheme != "http"))
                return OperationResult<Order>.Invalid("Le lien de suivi doit être une adresse web complète (https://…).");
            if (order.PaidAt == null) return OperationResult<Order>.Invalid("Commande non payée.");

            order.Carrier = Clean(carrier);
            order.TrackingNumber = Clean(number);
            order.TrackingUrl = Clean(url);
            Log(order, null, order.TrackingNumber == null && order.TrackingUrl == null
                ? "Suivi du colis effacé."
                : $"Suivi du colis saisi : {order.Carrier ?? "transporteur"} {order.TrackingNumber}".Trim() + ".", author);

            string? email = null;
            if ((order.TrackingNumber != null || order.TrackingUrl != null)
                && order.Status is OrderStatuses.Confirmed or OrderStatuses.Preparation or OrderStatuses.Printing or OrderStatuses.Incident)
            {
                email = SetStatus(order, OrderStatuses.Shipped);
                Log(order, OrderStatuses.Shipped, "Étape : Expédiée (suivi saisi).", author);
            }
            await _orders.UpdateAsync(order);
            if (email != null) await SendStepEmailAsync(order, email);
            return OperationResult<Order>.Ok(order);
        }

        /// <summary>
        /// Annule la commande ; si elle est payée et que refund = true, rembourse (Stripe, ou simple marquage pour
        /// un paiement de test). Le fabricant n'est pas prévenu automatiquement (son API ne le permet pas) : un point
        /// d'attention le rappelle.
        /// </summary>
        public async Task<OperationResult<Order>> CancelAsync(Order order, bool refund, string? reason, string author, bool notifyCustomer = true)
        {
            if (order.Status is OrderStatuses.Cancelled or OrderStatuses.Refunded)
                return OperationResult<Order>.Invalid("Cette commande est déjà annulée.");

            var now = DateTime.UtcNow;
            var why = string.IsNullOrWhiteSpace(reason) ? "" : $" Motif : {reason.Trim()}";
            var attention = new List<string>();
            var refunded = false;

            if (order.PaidAt != null && refund)
            {
                if (order.PaymentMode == PaymentModes.Test)
                {
                    refunded = true;
                    Log(order, OrderStatuses.Refunded, "Remboursement simulé (paiement de test, aucun débit réel)." + why, author);
                }
                else
                {
                    if (order.StripePaymentIntentId == null)
                        return OperationResult<Order>.Invalid("Paiement Stripe introuvable sur cette commande : remboursez depuis le tableau de bord Stripe.");
                    if (!_payments.IsConfigured)
                        return OperationResult<Order>.Invalid("Stripe n’est pas configuré : remboursement impossible depuis le site.");
                    try
                    {
                        var id = await _payments.RefundAsync(order.StripePaymentIntentId);
                        refunded = true;
                        Log(order, OrderStatuses.Refunded, $"Remboursement Stripe effectué ({id})." + why, author);
                    }
                    catch (PaymentException ex)
                    {
                        return OperationResult<Order>.Invalid(ex.Message);
                    }
                }
            }

            if (refunded)
            {
                order.Status = OrderStatuses.Refunded;
                order.RefundedAt = now;
            }
            else
            {
                order.Status = OrderStatuses.Cancelled;
                Log(order, OrderStatuses.Cancelled, "Commande annulée." + why, author);
                if (order.PaidAt != null) attention.Add("Commande payée mais NON remboursée.");
            }
            order.CancelledAt ??= now;
            await ReleasePromoCodeAsync(order, refunded ? "commande remboursée" : "commande annulée");

            if (order.ProviderOrderId != null && order.Provider != ManualFulfillmentProvider.ProviderName && order.DeliveredAt == null)
                attention.Add($"Annulez aussi la commande chez le fabricant ({order.Provider}, référence {order.ProviderOrderId}) : elle ne l’est pas automatiquement.");
            order.Attention = attention.Count > 0 ? string.Join(" ", attention) : null;

            await _orders.UpdateAsync(order);
            if (refunded) await SendAsync(order, OrderEmails.Refunded(order, _urls), order.Email, "remboursement", template: Mimiarte.Domain.Emails.OrderEmailCodes.Refunded);
            else if (notifyCustomer)
            {
                await SendAsync(order, OrderEmails.Cancelled(order, _urls, Clean(reason)), order.Email, "annulation");
                Log(order, null, "Client prévenu de l’annulation par e-mail.", author);
                await _orders.UpdateAsync(order);
            }
            return OperationResult<Order>.Ok(order);
        }

        /// <summary>
        /// Admin : modifie les coordonnées et les adresses (choix de l'utilisateur, 2026-12-16 : pas les œuvres ni les prix).
        /// Adresse de livraison figée une fois le colis parti. Si la commande est déjà chez le fabricant, son API ne permet
        /// pas la modification : un point d'attention rappelle de la corriger aussi chez lui. E-mail au client si demandé.
        /// </summary>
        public async Task<OperationResult<Order>> UpdateDetailsAsync(Order order, Mimiarte.Api.Request.OrderDetailsRequest r, string author)
        {
            if (order.Status is OrderStatuses.Cancelled or OrderStatuses.Refunded)
                return OperationResult<Order>.Invalid("Commande annulée : ses informations ne peuvent plus être modifiées.");

            var firstName = Clean(r.FirstName); var lastName = Clean(r.LastName); var email = Clean(r.Email);
            var line1 = Clean(r.AddressLine1); var postal = Clean(r.PostalCode); var city = Clean(r.City);
            var country = Clean(r.Country)?.ToUpperInvariant();
            if (firstName == null || lastName == null) return OperationResult<Order>.Invalid("Indiquez le prénom et le nom du client.");
            if (email == null || !System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || !parsed.Host.Contains('.'))
                return OperationResult<Order>.Invalid("Adresse e-mail invalide.");
            if (!CheckoutService.IsValidPhone(r.Phone)) return OperationResult<Order>.Invalid("Numéro de téléphone invalide (obligatoire pour le livreur).");
            if (line1 == null || postal == null || city == null) return OperationResult<Order>.Invalid("Adresse de livraison incomplète : adresse, code postal et ville sont obligatoires.");
            var shippingCountries = _options.Value.Countries();
            if (country == null || !shippingCountries.Contains(country))
                return OperationResult<Order>.Invalid($"Pays de livraison non desservi (pays livrés : {string.Join(", ", shippingCountries)}).");
            var billing1 = Clean(r.BillingAddressLine1);
            var billingCountry = Clean(r.BillingCountry)?.ToUpperInvariant();
            if (billing1 != null && (Clean(r.BillingPostalCode) == null || Clean(r.BillingCity) == null || !Mimiarte.Security.ResidenceCountries.IsKnown(billingCountry)))
                return OperationResult<Order>.Invalid("Adresse de facturation incomplète : code postal, ville et pays sont obligatoires (ou laissez-la vide).");

            var before = Snapshot(order);
            var addressBefore = OrderEmails.ShippingLine(order);
            order.FirstName = firstName; order.LastName = lastName; order.Email = email; order.Phone = r.Phone!.Trim();
            order.ShippingFirstName = Clean(r.ShippingFirstName); order.ShippingLastName = Clean(r.ShippingLastName); order.ShippingCompany = Clean(r.ShippingCompany);
            order.AddressLine1 = line1; order.AddressLine2 = Clean(r.AddressLine2); order.PostalCode = postal; order.City = city; order.Country = country;
            if (billing1 == null)
            {
                order.BillingFirstName = order.BillingLastName = order.BillingCompany = order.BillingAddressLine1 = order.BillingAddressLine2 = null;
                order.BillingPostalCode = order.BillingCity = order.BillingCountry = null;
            }
            else
            {
                order.BillingFirstName = Clean(r.BillingFirstName); order.BillingLastName = Clean(r.BillingLastName); order.BillingCompany = Clean(r.BillingCompany);
                order.BillingAddressLine1 = billing1; order.BillingAddressLine2 = Clean(r.BillingAddressLine2);
                order.BillingPostalCode = Clean(r.BillingPostalCode); order.BillingCity = Clean(r.BillingCity); order.BillingCountry = billingCountry;
            }

            var changed = before.Where(kv => Snapshot(order)[kv.Key] != kv.Value).Select(kv => kv.Key).ToList();
            if (changed.Count == 0) return OperationResult<Order>.Invalid("Aucune modification à enregistrer.");
            var addressChanged = OrderEmails.ShippingLine(order) != addressBefore;
            if (addressChanged && order.ShippedAt != null)
                return OperationResult<Order>.Invalid("Le colis est déjà parti : l’adresse de livraison ne peut plus être modifiée.");

            Log(order, null, $"Informations modifiées : {string.Join(", ", changed)}.", author);
            if (addressChanged && order.ProviderOrderId != null && order.Provider != ManualFulfillmentProvider.ProviderName)
            {
                var note = $"Adresse de livraison modifiée après l’envoi au fabricant : corrigez-la aussi chez {order.Provider} (référence {order.ProviderOrderId}).";
                order.Attention = string.IsNullOrEmpty(order.Attention) ? note : $"{order.Attention} {note}";
            }
            await _orders.UpdateAsync(order);

            if (r.NotifyCustomer)
            {
                await SendAsync(order, OrderEmails.Updated(order, _urls), order.Email, "modification");
                Log(order, null, "Client prévenu de la modification par e-mail.", author);
                await _orders.UpdateAsync(order);
            }
            return OperationResult<Order>.Ok(order);
        }

        /// <summary>Valeurs comparées pour le journal (« Informations modifiées : e-mail, adresse de livraison »).</summary>
        private static Dictionary<string, string> Snapshot(Order o) => new()
        {
            ["nom du client"] = $"{o.FirstName}|{o.LastName}",
            ["e-mail"] = o.Email,
            ["téléphone"] = o.Phone ?? "",
            ["destinataire"] = $"{o.ShippingFirstName}|{o.ShippingLastName}|{o.ShippingCompany}",
            ["adresse de livraison"] = $"{o.AddressLine1}|{o.AddressLine2}|{o.PostalCode}|{o.City}|{o.Country}",
            ["adresse de facturation"] = $"{o.BillingFirstName}|{o.BillingLastName}|{o.BillingCompany}|{o.BillingAddressLine1}|{o.BillingAddressLine2}|{o.BillingPostalCode}|{o.BillingCity}|{o.BillingCountry}",
        };

        /// <summary>Jamais réellement payée (non payée, paiement simulé ou Stripe en mode test) : suppression possible.</summary>
        public bool CanDelete(Order order) => order.PaidAt == null || order.PaymentMode == PaymentModes.Test || _payments.IsTestMode;

        /// <summary>Pays livrés (codes ISO).</summary>
        public IReadOnlyList<string> ShippingCountries => _options.Value.Countries();

        /// <summary>
        /// Admin : efface définitivement une commande (choix de l'utilisateur, 2026-12-16) — seulement si elle n'a jamais été
        /// réellement payée : non payée, paiement simulé, ou paiement Stripe en mode test. Une vente réelle se conserve
        /// 10 ans (Code de commerce, art. L123-22) : on l'annule. Aucun e-mail : le client n'a rien payé.
        /// </summary>
        public async Task<OperationResult<Order>> DeleteAsync(Order order, string author)
        {
            if (!CanDelete(order))
                return OperationResult<Order>.Invalid("Commande payée : elle ne peut pas être supprimée (une vente se conserve 10 ans). Annulez-la à la place.");
            if (!await _orders.DeleteAsync(order.Id)) return OperationResult<Order>.NotFound("Commande introuvable.");
            _logger.LogInformation("Commande {Number} supprimée par {Author}.", order.Number, author);
            return OperationResult<Order>.Ok(order);
        }

        public async Task<OperationResult<Order>> SetNoteAsync(Order order, string? note, bool clearAttention, string author)
        {
            order.InternalNote = Clean(note);
            if (clearAttention && order.Attention != null)
            {
                Log(order, null, "Point d’attention traité.", author);
                order.Attention = null;
            }
            await _orders.UpdateAsync(order);
            return OperationResult<Order>.Ok(order);
        }

        // ================================================================== outils

        /// <summary>Change le statut et complète les dates ; renvoie l'e-mail d'étape à envoyer (ou null).</summary>
        private static string? SetStatus(Order order, string status)
        {
            var now = DateTime.UtcNow;
            order.Status = status;
            switch (status)
            {
                case OrderStatuses.Confirmed: order.PaidAt ??= now; return null;
                case OrderStatuses.Preparation: order.SubmittedAt ??= now; return null;
                case OrderStatuses.Printing: order.SubmittedAt ??= now; return null;
                case OrderStatuses.Shipped: order.SubmittedAt ??= now; order.ShippedAt ??= now; return OrderStatuses.Shipped;
                case OrderStatuses.Delivered: order.SubmittedAt ??= now; order.ShippedAt ??= now; order.DeliveredAt ??= now; return OrderStatuses.Delivered;
                default: return null;
            }
        }

        private Task SendStepEmailAsync(Order order, string step) => step switch
        {
            OrderStatuses.Shipped => SendAsync(order, OrderEmails.Shipped(order, _urls), order.Email, "expédition", template: Mimiarte.Domain.Emails.OrderEmailCodes.Shipped),
            OrderStatuses.Delivered => SendAsync(order, OrderEmails.Delivered(order, _urls), order.Email, "livraison", template: Mimiarte.Domain.Emails.OrderEmailCodes.Delivered),
            _ => Task.CompletedTask,
        };

        /// <summary>Un e-mail qui échoue ne bloque jamais la commande : l'échec est noté au journal.</summary>
        private readonly Mimiarte.Domain.Repositories.IEmailRepository? _emailLog;

        private async Task SendAsync(Order order, (string Subject, string Html) mail, string? to, string what, bool logFailure = true, string? template = null)
        {
            if (to != null && _recipients != null && await _recipients.IsBlockedAsync(to, order.UserId))
            {
                Log(order, null, $"E-mail de {what} non envoyé : adresse bannie.", OrderAuthors.System);
                try { await _orders.UpdateAsync(order); } catch (Exception ex) { _logger.LogWarning(ex, "Journal de la commande {Number} non enregistré.", order.Number); }
                return;
            }
            try
            {
                // LE TEXTE MODIFIÉ DANS ADMIN › E-MAILS › AUTOMATIQUE › COMMANDES, s'il est allumé ; sinon l'e-mail d'origine.
                var custom = template != null && to != null && _orderTemplates != null
                    ? await _orderTemplates.TrySendAsync(order, template)
                    : (Used: false, Error: (string?)null);
                if (!custom.Used)
                {
                    string? sendError = null;
                    try { await _email.SendEmailAsync(mail.Subject, mail.Html, to); }
                    catch (Exception ex) { sendError = ex.Message; throw; }
                    finally { if (to != null) await RecordEmailAsync(order, mail, to, what, sendError); }
                }
                else if (custom.Error != null) throw new InvalidOperationException(custom.Error);
                if (to != null) Log(order, null, $"E-mail de {what} envoyé à {to}{(custom.Used ? " (texte modifié dans Admin › E-mails)" : "")}.", OrderAuthors.System);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "E-mail « {What} » de la commande {Number} non envoyé.", what, order.Number);
                if (logFailure) Log(order, null, $"E-mail de {what} NON envoyé ({ex.Message}).", OrderAuthors.System);
            }
            if (to != null)
            {
                try { await _orders.UpdateAsync(order); }
                catch (Exception ex) { _logger.LogWarning(ex, "Journal de la commande {Number} non enregistré.", order.Number); }
            }
        }

        /// <summary>E-mail d'origine d'une commande inscrit à l'historique des e-mails (Envoyé / Échec), comme les autres envois.</summary>
        private async Task RecordEmailAsync(Order order, (string Subject, string Html) mail, string to, string what, string? error)
        {
            if (_emailLog == null) return;
            var outgoing = new Mimiarte.Api.Services.Emails.OutgoingEmail(to, null,
                new Mimiarte.Emails.ComposedEmail(mail.Subject, mail.Html, string.Empty, Array.Empty<Mimiarte.Emails.EmailInlineImage>()));
            await Mimiarte.Api.Services.Emails.EmailHistory.TryAddAsync(_emailLog, _logger, outgoing,
                new Mimiarte.Api.Services.Emails.MailLog(Mimiarte.Domain.Emails.EmailKinds.Order, order.CustomerId, $"Automatique · {what}"), error, CancellationToken.None);
        }

        public static void Log(Order order, string? status, string message, string author)
            => order.Events.Add(new OrderEvent { OrderId = order.Id, CreatedAt = DateTime.UtcNow, Status = status, Message = message, Author = author });

        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
