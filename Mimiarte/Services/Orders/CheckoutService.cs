using System.Net.Mail;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Site;
using Mimiarte.Services.Marketing;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>Résultat d'un passage de commande : où envoyer le client pour payer.</summary>
    public record CheckoutResult(string Number, string Token, string RedirectUrl, string PaymentMode);

    /// <summary>
    /// Panier → commande → paiement. Le serveur recalcule TOUT (offre réelle, prix, disponibilité, pays de livraison)
    /// et refuse quand le mode du site ne permet pas d'acheter. Les montants envoyés par le navigateur sont ignorés.
    /// Paiement : Stripe Checkout si la clé est configurée ; sinon, en développement UNIQUEMENT, paiement de test simulé ;
    /// sinon « Paiement indisponible ».
    /// </summary>
    public class CheckoutService
    {
        public const string ModeStripe = "stripe";
        public const string ModeTest = "test";
        public const string ModeUnavailable = "indisponible";

        private readonly IOrderPricer _pricer;
        private readonly IOrderRepository _orders;
        private readonly ICustomerRepository _customers;
        private readonly ISiteModeRepository _siteModes;
        private readonly IPaymentGateway _payments;
        private readonly IPaymentGate _gate;
        private readonly OrderWorkflow _workflow;
        /// <summary>Plus petit paiement accepté par Stripe en euros.</summary>
        public const long StripeMinimumCents = 50;
        private readonly SiteUrls _urls;
        private readonly IOptionsSnapshot<OrderOptions> _options;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<CheckoutService> _logger;

        private readonly Mimiarte.Api.Services.Translations.TranslationService? _translations;
        private readonly IShippingRateRepository? _shippingRates;
        private readonly PromoCodeService? _promoCodes;
        private readonly IMetaCapiTracker? _metaCapi;

        public CheckoutService(IOrderPricer pricer, IOrderRepository orders, ICustomerRepository customers, ISiteModeRepository siteModes,
            IPaymentGateway payments, IPaymentGate gate, OrderWorkflow workflow, SiteUrls urls, IOptionsSnapshot<OrderOptions> options,
            IWebHostEnvironment env, ILogger<CheckoutService> logger,
            Mimiarte.Api.Services.Translations.TranslationService? translations = null,
            IShippingRateRepository? shippingRates = null,
            PromoCodeService? promoCodes = null)
        {
            _promoCodes = promoCodes;   // codes promo (Admin · Codes promo) ; absent = aucun code accepté
            _shippingRates = shippingRates;   // tarifs par pays (admin « Livraison ») ; absent ou vide = zones de la configuration
            _translations = translations;   // titres traduits pour la page de paiement (facultatif pour les tests)
            _pricer = pricer;
            _orders = orders;
            _customers = customers;
            _siteModes = siteModes;
            _payments = payments;
            _gate = gate;
            _workflow = workflow;
            _urls = urls;
            _options = options;
            _env = env;
            _logger = logger;
        }

        /// <summary>
        /// Constructeur choisi par l'injection de dépendances (le plus long) : le même, avec l'API Conversions de Meta.
        /// </summary>
        public CheckoutService(IMetaCapiTracker metaCapi, IOrderPricer pricer, IOrderRepository orders, ICustomerRepository customers, ISiteModeRepository siteModes,
            IPaymentGateway payments, IPaymentGate gate, OrderWorkflow workflow, SiteUrls urls, IOptionsSnapshot<OrderOptions> options,
            IWebHostEnvironment env, ILogger<CheckoutService> logger,
            Mimiarte.Api.Services.Translations.TranslationService? translations = null,
            IShippingRateRepository? shippingRates = null,
            PromoCodeService? promoCodes = null)
            : this(pricer, orders, customers, siteModes, payments, gate, workflow, urls, options, env, logger, translations, shippingRates, promoCodes)
        {
            _metaCapi = metaCapi;
        }

        /// <summary>Titres des œuvres dans la langue de la commande (page de paiement) ; en cas de souci, le français.</summary>
        private async Task<IReadOnlyDictionary<int, string>?> OrderWorkflowTitles(Order order)
        {
            if (_translations == null) return null;
            try { return await _translations.ArtworkTitlesAsync(order.Items.Select(i => i.ArtworkId), order.Language); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Titres traduits indisponibles pour {Number} : page de paiement avec les titres français.", order.Number);
                return null;
            }
        }

        /// <summary>Moyen de paiement disponible : Stripe, paiement de test (développement sans clé) ou aucun.</summary>
        public string PaymentMode => _payments.IsConfigured ? ModeStripe : _env.IsDevelopment() ? ModeTest : ModeUnavailable;

        private IReadOnlyList<string> Countries => _options.Value.Countries();

        /// <summary>Zones de livraison telles que le site les affiche (montants en euros).</summary>
        public object ShippingZonesView() => _options.Value.Zones().Select(ZoneView).ToList();

        private static object ZoneView(ShippingZone z) => new
        {
            code = z.Code,
            label = z.Label,
            countries = z.Countries,
            firstItem = z.FirstItemCents / 100m,
            additionalItem = z.AdditionalItemCents / 100m,
            free = z.FirstItemCents == 0 && z.AdditionalItemCents == 0,
            minDays = z.MinDays,
            maxDays = z.MaxDays,
            dutiesNotice = z.DutiesNotice,
        };

        private static IReadOnlyList<CheckoutLine> ToLines(IEnumerable<CheckoutLineRequest> lines)
            => lines.Select(l => new CheckoutLine(l.ArtworkId, l.Slug?.Trim(), l.Support?.Trim() ?? "", l.Size?.Trim() ?? "", l.Frame?.Trim() ?? "",
                string.IsNullOrWhiteSpace(l.Mat) ? null : l.Mat.Trim(), l.Quantity)).ToList();

        /// <summary>Frais de livraison calculés côté serveur (seule source pour le panier, la commande et Stripe).</summary>
        public record ShippingCalc(bool Available, long FeeCents, bool Duties, string? Error, object? ZoneView, string? ErrorCode = null);

        /// <summary>Pays proposés au client : ceux qui ont un tarif actif dans l'admin, sinon les zones (UE et Monaco).</summary>
        public async Task<IReadOnlyList<string>> DeliverableCountriesAsync()
        {
            // B013 : liste du domaine (ShippingRateQuote.DeliverableCountries) : un pays de l'UE sans ligne ou « à valider »
            // est proposé aux tarifs de la France ; un pays fermé (lignes désactivées sans motif en attente) ne l'est jamais.
            var rates = ShippingRateQuote.DeliverableCountries(await RatesAsync());
            return rates.Count > 0 ? rates : _options.Value.ZoneCountries();
        }

        private async Task<IReadOnlyList<ShippingRate>> RatesAsync()
            => _shippingRates == null ? Array.Empty<ShippingRate>() : await _shippingRates.GetAllAsync();

        /// <summary>
        /// Tarifs par pays et palier de l'admin « Livraison » s'il y en a ; sinon zones de la configuration (Orders:ShippingZones).
        /// Toile vers Monaco : refusée dans les deux cas (Printumo n'y livre pas la toile).
        /// </summary>
        public async Task<ShippingCalc> ShippingForAsync(string? country, IReadOnlyList<OrderItem> items)
        {
            var cc = string.IsNullOrWhiteSpace(country) ? "FR" : country.Trim().ToUpperInvariant();
            var rates = await RatesAsync();
            if (rates.Count > 0)
            {
                var q = ShippingRateQuote.Quote(rates, cc, items.Select(i => new ShippingLine(i.Support, i.Size, i.Frame, i.Quantity)).ToList());
                object? view = q.Available ? new { code = cc, label = AddressRules.CountryName(cc), countries = new[] { cc }, free = q.FeeCents == 0, minDays = q.MinDays, maxDays = q.MaxDays, dutiesNotice = q.DutiesNotice } : null;
                return new ShippingCalc(q.Available, q.FeeCents, q.DutiesNotice, q.Error, view, q.ErrorCode);
            }
            if (cc == "MC" && items.Any(i => string.Equals(i.Support, "toile", StringComparison.OrdinalIgnoreCase)))
                return new ShippingCalc(false, 0, false, ShippingRateQuote.MonacoCanvasRefusal, null, ShippingErrorCodes.MonacoCanvas);
            // B013 : Malte (UE) en papier seulement, comme dans le calcul par tarifs (Printumo n'y livre pas la toile).
            if (cc != "MC" && ShippingRules.PaperOnlyEuAndMonaco.Contains(cc) && items.Any(i => string.Equals(i.Support, "toile", StringComparison.OrdinalIgnoreCase)))
                return new ShippingCalc(false, 0, false, $"Nous ne livrons pas les toiles vers ce pays ({cc}) : choisissez un tirage sur papier ou une autre adresse de livraison.", null, ShippingErrorCodes.FormatNotDeliverable);
            var ship = ShippingRules.Quote(_options.Value.Zones(), cc, items.Sum(i => i.Quantity));
            return ship == null
                ? new ShippingCalc(false, 0, false, $"Nous ne livrons pas encore en {AddressRules.CountryName(cc)} ({cc}).", null, ShippingErrorCodes.CountryNotServed)
                : new ShippingCalc(true, ship.FeeCents, ship.Zone.DutiesNotice, null, ZoneView(ship.Zone));
        }

        /// <summary>
        /// Grille publique « Livraison » rangée par pays (France en tête) : prix CLIENT par palier, délai, mention douane.
        /// Même source que le panier : tarifs de l'admin, sinon zones de la configuration.
        /// </summary>
        public async Task<object> ShippingGridAsync()
        {
            var rates = (await RatesAsync()).Where(r => r.Enabled).ToList();
            if (rates.Count > 0)
            {
                return rates.GroupBy(r => r.Country)
                    .OrderBy(g => g.Key == "FR" ? 0 : 1).ThenBy(g => AddressRules.CountryName(g.Key))
                    .Select(g => new
                    {
                        country = g.Key,
                        free = g.All(r => r.PriceCents == 0 && r.AdditionalPriceCents == 0),
                        minDays = g.Min(r => r.MinDays),
                        maxDays = g.Max(r => r.MaxDays),
                        dutiesNotice = g.Any(r => r.DutiesNotice),
                        canvas = g.Any(r => ShippingTiers.IsCanvas(r.Tier)),
                        // Une ligne par famille (toile, toile encadrée, papier roulé, papier encadré) : prix de la plus
                        // petite à la plus grande taille vendue ; le détail par taille est dans « sizes ».
                        tiers = g.GroupBy(r => ShippingTiers.Family(r.Tier)).OrderBy(f => ShippingTiers.Families.ToList().IndexOf(f.Key)).Select(f => new
                        {
                            tier = f.Key, label = ShippingTiers.FamilyLabel(f.Key),
                            price = f.Min(r => r.PriceCents) / 100m, priceMax = f.Max(r => r.PriceCents) / 100m,
                            additional = f.Min(r => r.AdditionalPriceCents) / 100m, additionalMax = f.Max(r => r.AdditionalPriceCents) / 100m,
                            sizes = f.OrderBy(r => ShippingTiers.SortKey(r.Tier)).Select(r => new
                            {
                                tier = r.Tier, label = ShippingTiers.Label(r.Tier), price = r.PriceCents / 100m, additional = r.AdditionalPriceCents / 100m,
                            }),
                        }),
                    }).ToList();
            }
            return _options.Value.Zones().SelectMany(z => z.Countries.Select(c => (z, c)))
                .GroupBy(x => x.c).Select(g => g.First())
                .OrderBy(x => x.c == "FR" ? 0 : 1).ThenBy(x => AddressRules.CountryName(x.c))
                .Select(x => new
                {
                    country = x.c,
                    free = x.z.FirstItemCents == 0 && x.z.AdditionalItemCents == 0,
                    minDays = x.z.MinDays,
                    maxDays = x.z.MaxDays,
                    dutiesNotice = x.z.DutiesNotice,
                    canvas = x.c != "MC",
                    tiers = new[] { new { tier = "tous", label = "Tous formats", price = x.z.FirstItemCents / 100m, additional = x.z.AdditionalItemCents / 100m } },
                }).ToList();
        }

        // ------------------------------------------------------------------ panier

        /// <summary>Panier recalculé : prix réels, lignes indisponibles, total, mention TVA, possibilité de payer.</summary>
        /// <param name="identity">Client connecté (codes réservés à des clients) ; null = visiteur.</param>
        /// <param name="ip">Adresse IP (anti force brute des codes promo).</param>
        public async Task<object> QuoteAsync(CartQuoteRequest request, CustomerIdentity? identity = null, string? ip = null)
        {
            var max = _options.Value.MaxQuantityPerLine;
            var lines = ToLines(request.Lines.Take(_options.Value.MaxLines)).Select(l => l with { Quantity = Math.Clamp(l.Quantity, 1, max) }).ToList();
            var priced = await _pricer.PriceAsync(lines);
            // Code promo : APRÈS les promotions, au même endroit que la commande (PromoCodeService.ApplyAsync).
            // Au panier : existence, dates, plafond, portée et client connecté seulement.
            PromoCodeApplication? code = null;
            if (!string.IsNullOrWhiteSpace(request.PromoCode))
            {
                if (_promoCodes == null)
                    code = new PromoCodeApplication(Domain.Promotions.PromoCodeRules.NormalizeCode(request.PromoCode), null, Domain.Promotions.PromoCodeErrors.Unknown, 0, priced);
                else
                {
                    var customerId = identity == null ? null : (await _customers.SyncAsync(identity))?.Id;
                    code = await _promoCodes.ApplyAsync(priced, new PromoCodeRequest(request.PromoCode, ip, customerId, Full: false, Email: request.Email));
                    priced = code.Lines;
                }
            }
            var subtotal = priced.Where(p => p.Item != null).Sum(p => p.Item!.LineTotalCents);
            var site = await _siteModes.GetCurrentAsync();
            var mode = site?.Mode ?? SiteModes.Open;
            var vatFranchise = await _pricer.VatFranchiseAsync();
            // Livraison : calculée pour le pays choisi (sinon France, toujours offerte) ; pays non livré = null.
            var items = priced.Where(p => p.Item != null).Sum(p => p.Item!.Quantity);
            var country = string.IsNullOrWhiteSpace(request.Country) ? "FR" : request.Country.Trim().ToUpperInvariant();
            var calc = await ShippingForAsync(country, priced.Where(p => p.Item != null).Select(p => p.Item!).ToList());
            var shippingCents = calc.FeeCents;

            return new
            {
                lines = priced.Select(p => new
                {
                    index = p.Index,
                    available = p.Item != null,
                    error = p.Error,
                    artworkId = p.Item?.ArtworkId,
                    slug = p.Item?.ArtworkSlug,
                    title = p.Item?.ArtworkTitle,
                    image = p.Item?.ArtworkImage,
                    collection = p.Item?.CollectionName,
                    sizeLabel = p.Item?.SizeLabel,
                    finishLabel = p.Item?.FinishLabel,
                    quantity = p.Item?.Quantity ?? lines[p.Index].Quantity,
                    unitPrice = p.Item == null ? (decimal?)null : p.Item.UnitPriceCents / 100m,
                    lineTotal = p.Item == null ? (decimal?)null : p.Item.LineTotalCents / 100m,
                    // Offre (Admin · Promotions) : prix barré = prix le plus bas des 30 jours (null = pas de prix barré, mention seule).
                    promoMention = p.Promo?.MentionIn(Mimiarte.Domain.Translations.SiteLanguages.Normalize(request.Language)),
                    referenceUnitPrice = p.Promo?.ReferencePrice,
                    promoEndsAt = p.Promo?.ShowCountdown == true ? p.Promo.EndsAtUtc : null,
                    // Remise du code promo sur UN exemplaire (unitPrice l'inclut déjà) ; null = aucune.
                    codeDiscountUnit = p.Item?.CodeDiscountCents is > 0 ? p.Item.CodeDiscountCents / 100m : (decimal?)null,
                }),
                promoCode = code?.View(),
                subtotal = subtotal / 100m,
                shipping = shippingCents / 100m,
                total = (subtotal + shippingCents) / 100m,
                currency = "EUR",
                freeShipping = calc.Available && calc.FeeCents == 0,
                shippingCountry = country,
                shippingAvailable = calc.Available,
                shippingError = calc.Error,   // texte français (journal) ; le site affiche le message traduit de shippingErrorCode
                shippingErrorCode = calc.ErrorCode,
                shippingZone = calc.ZoneView,
                dutiesNotice = calc.Available && calc.Duties ? ShippingRules.DutiesText : null,
                shippingZones = ShippingZonesView(),
                vatFranchise,
                vatNotice = vatFranchise ? OrderEmails.VatNotice : "Prix TTC",
                canBuy = SiteModes.CanBuy(mode),
                siteMode = mode,
                siteMessage = site?.Message,
                paymentMode = PaymentMode,
                shippingCountries = await DeliverableCountriesAsync(),
                maxQuantity = max,
            };
        }

        // ------------------------------------------------------------------ commande

        /// <param name="ip">Adresse IP (anti force brute des codes promo).</param>
        public async Task<OperationResult<CheckoutResult>> CreateAsync(CheckoutRequest request, CustomerIdentity? identity, string? ip = null)
        {
            // 1. Maintenance : aucun paiement, pour personne (administrateurs compris). Garde unique : IPaymentGate.
            if (await _gate.IsSuspendedAsync())
                return OperationResult<CheckoutResult>.Conflict(PaymentGateRules.Message, PaymentGateRules.Code);

            // 1 bis. La boutique accepte-t-elle les commandes ? (contrôle serveur, quel que soit l'affichage)
            var site = await _siteModes.GetCurrentAsync();
            if (!SiteModes.CanBuy(site?.Mode ?? SiteModes.Open))
                return OperationResult<CheckoutResult>.Conflict(site?.Message is { Length: > 0 } m ? m : "Les commandes sont momentanément suspendues. Revenez très bientôt !");

            var paymentMode = PaymentMode;
            if (paymentMode == ModeUnavailable)
                return OperationResult<CheckoutResult>.Conflict("Paiement indisponible pour le moment. Réessayez un peu plus tard.");

            // 2. Coordonnées, puis adresses de livraison et de facturation (carnet du client connecté ou saisie)
            Customer? customer = identity == null ? null : await _customers.SyncAsync(identity);
            if (customer != null)
            {
                // Client connecté : ses coordonnées sont celles de son compte, non modifiables à la commande
                // (il les change dans « Mes informations »). Ce qu'envoie le navigateur ne sert qu'à combler un vide.
                if (!string.IsNullOrWhiteSpace(customer.Email)) request.Email = customer.Email;
                if (!string.IsNullOrWhiteSpace(customer.FirstName)) request.FirstName = customer.FirstName;
                if (!string.IsNullOrWhiteSpace(customer.LastName)) request.LastName = customer.LastName;
                if (!string.IsNullOrWhiteSpace(customer.Phone)) request.Phone = customer.Phone;
            }

            var error = Validate(request);
            if (error != null) return OperationResult<CheckoutResult>.Invalid(error);
            // Client connecté : son pays est obligatoire pour commander (« Mes informations »), comme le téléphone.
            if (customer != null && string.IsNullOrWhiteSpace(customer.ResidenceCountry))
                return OperationResult<CheckoutResult>.Invalid("Indiquez votre pays dans « Mes informations » avant de commander.");
            var addresses = await ResolveAddressesAsync(request, customer);
            if (addresses.Error != null) return OperationResult<CheckoutResult>.Invalid(addresses.Error);
            var shipping = addresses.Shipping!;
            var billing = addresses.Billing!;

            // 3. Panier recalculé par le serveur
            if (request.Lines.Count == 0) return OperationResult<CheckoutResult>.Invalid("Votre panier est vide.");
            if (request.Lines.Count > _options.Value.MaxLines) return OperationResult<CheckoutResult>.Invalid($"Un panier compte au plus {_options.Value.MaxLines} lignes.");
            if (request.Lines.Any(l => l.Quantity < 1 || l.Quantity > _options.Value.MaxQuantityPerLine))
                return OperationResult<CheckoutResult>.Invalid($"Quantité invalide (de 1 à {_options.Value.MaxQuantityPerLine} par œuvre).");
            var priced = await _pricer.PriceAsync(ToLines(request.Lines));
            var refused = priced.FirstOrDefault(p => p.Item == null);
            if (refused != null)
                return OperationResult<CheckoutResult>.Invalid($"Votre panier a changé : {refused.Error} Retournez au panier pour le mettre à jour.");

            // 4. Client connecté (facultatif) : fiche et carnet complétés
            if (customer != null && identity != null)
            {
                if (customer.FirstName == null || customer.LastName == null || customer.Phone == null)
                {
                    customer = await _customers.UpdateProfileAsync(identity.UserId, new Customer
                    {
                        FirstName = customer.FirstName ?? request.FirstName,
                        LastName = customer.LastName ?? request.LastName,
                        Phone = customer.Phone ?? Clean(request.Phone),
                    }) ?? customer;
                }
                await SaveToAddressBookAsync(customer, request, addresses);
            }

            // 4 bis. Code promo : contrôle COMPLET (client, e-mail, adresse de livraison), au même endroit que le panier.
            PromoCodeApplication? code = null;
            PromoCodeRequest? codeRequest = null;
            if (!string.IsNullOrWhiteSpace(request.PromoCode))
            {
                if (_promoCodes == null)
                    return OperationResult<CheckoutResult>.Invalid(Domain.Promotions.PromoCodeErrors.Message(Domain.Promotions.PromoCodeErrors.Unknown), Domain.Promotions.PromoCodeErrors.Unknown);
                codeRequest = new PromoCodeRequest(request.PromoCode, ip, customer?.Id, Full: true, Email: request.Email,
                    Country: shipping.Country, PostalCode: shipping.PostalCode, AddressLine1: shipping.Line1);
                code = await _promoCodes.ApplyAsync(priced, codeRequest);
                if (code.ErrorCode == Domain.Promotions.PromoCodeErrors.TooManyAttempts)
                    return OperationResult<CheckoutResult>.TooMany(code.Error!, code.ErrorCode);
                if (!code.Valid) return OperationResult<CheckoutResult>.Invalid(code.Error!, code.ErrorCode);
                priced = code.Lines;
            }

            var items = priced.Select(p => p.Item!).ToList();
            var orderLanguage = Mimiarte.Domain.Translations.SiteLanguages.Normalize(request.Language);
            foreach (var p in priced.Where(p => p.Promo != null)) p.Item!.PromoMention = p.Promo!.MentionIn(orderLanguage);
            var subtotal = items.Sum(i => i.LineTotalCents);
            // Frais de livraison de la zone du pays (France : offerte, son coût est compris dans le prix des œuvres).
            var shippingQuote = await ShippingForAsync(shipping.Country, items);
            if (!shippingQuote.Available)   // pays non livré, toile vers Monaco, format sans tarif
                return OperationResult<CheckoutResult>.Invalid(shippingQuote.Error ?? $"Nous ne livrons pas encore en {AddressRules.CountryName(shipping.Country)} ({shipping.Country}).");
            var order = new Order
            {
                CustomerId = customer?.Id,
                UserId = identity?.UserId,
                Email = request.Email.Trim(),
                FirstName = request.FirstName.Trim(),
                LastName = request.LastName.Trim(),
                Phone = Clean(request.Phone) ?? shipping.Phone,
                Language = orderLanguage,
                SubtotalCents = subtotal,
                ShippingCents = shippingQuote.FeeCents,
                TotalCents = subtotal + shippingQuote.FeeCents,
                Currency = "EUR",
                VatFranchise = await _pricer.VatFranchiseAsync(),
                OffersOptOut = request.RefuseOffers,
                Status = OrderStatuses.PendingPayment,
                TrackingToken = OrderNumbers.NewTrackingToken(),
                PaymentMode = paymentMode == ModeStripe ? PaymentModes.Stripe : PaymentModes.Test,
                CreatedAt = DateTime.UtcNow,
                Items = items,
            };
            CopyAddresses(order, shipping, billing);
            order.EmailKey = Domain.Promotions.PromoIdentity.EmailKey(order.Email);
            if (code is { Valid: true }) PromoCodeService.Stamp(order, code);
            OrderWorkflow.Log(order, OrderStatuses.PendingPayment,
                $"Commande créée ({(identity != null ? "client connecté" : "sans compte")}), en attente de paiement{(paymentMode == ModeTest ? " de TEST" : "")}.",
                OrderAuthors.Customer);
            if (code is { Valid: true })
                OrderWorkflow.Log(order, null, $"Code promo {code.Code!.Code} appliqué : −{OrderEmails.Money(code.DiscountCents, order.Currency)}.", OrderAuthors.Customer);
            order = await _orders.CreateAsync(order);
            _logger.LogInformation("Commande {Number} créée ({Total} centimes, paiement {Mode}).", order.Number, order.TotalCents, paymentMode);

            // 4 ter. Réservation ATOMIQUE du code (deux paiements simultanés : le second est refusé si le code ne peut plus servir).
            if (code is { Valid: true } && _promoCodes != null)
            {
                string? refusal;
                try { refusal = await _promoCodes.ReserveAsync(code, order, codeRequest!); }
                catch (Exception ex)
                {
                    // Base indisponible : jamais de remise sans réservation ; la commande est abandonnée, le client peut réessayer.
                    _logger.LogError(ex, "Réservation du code promo {Code} impossible pour {Number}.", code.Code!.Code, order.Number);
                    refusal = null;
                    order.Status = OrderStatuses.Cancelled;
                    order.CancelledAt = DateTime.UtcNow;
                    OrderWorkflow.Log(order, OrderStatuses.Cancelled, $"Code promo {code.Code.Code} : réservation impossible (erreur technique), commande abandonnée avant paiement.", OrderAuthors.System);
                    await _orders.UpdateAsync(order);
                    return OperationResult<CheckoutResult>.Conflict("Le code promo n’a pas pu être vérifié. Réessayez dans un instant.");
                }
                if (refusal != null)
                {
                    order.Status = OrderStatuses.Cancelled;
                    order.CancelledAt = DateTime.UtcNow;
                    OrderWorkflow.Log(order, OrderStatuses.Cancelled, $"Code promo {code.Code!.Code} refusé à la réservation ({refusal}) : commande abandonnée avant paiement.", OrderAuthors.System);
                    await _orders.UpdateAsync(order);
                    return OperationResult<CheckoutResult>.Invalid(Domain.Promotions.PromoCodeErrors.Message(refusal), refusal);
                }
            }

            // 5. Paiement
            // Adresses de retour dans la langue de la commande (/en/commande/merci…).
            var siteRoot = order.Language == "fr" ? _urls.Site : $"{_urls.Site}/{order.Language}";
            var thanks = $"{siteRoot}/commande/merci?commande={order.Number}&jeton={order.TrackingToken}";
            if (paymentMode == ModeTest)
            {
                var url = $"{siteRoot}/commande/paiement-test?commande={order.Number}&jeton={order.TrackingToken}";
                return OperationResult<CheckoutResult>.Ok(new CheckoutResult(order.Number, order.TrackingToken, url, ModeTest));
            }

            // Commande gratuite (code promo à 100 %, livraison offerte) : rien à payer, validée tout de suite sans Stripe
            // (e-mails et envoi au fabricant comme après un paiement).
            if (order.TotalCents == 0)
            {
                await _workflow.ConfirmPaymentAsync(order, null, OrderAuthors.System, free: true);
                return OperationResult<CheckoutResult>.Ok(new CheckoutResult(order.Number, order.TrackingToken, thanks, ModeStripe));
            }
            // Stripe refuse un paiement sous 0,50 €.
            if (order.TotalCents < StripeMinimumCents)
            {
                order.Status = OrderStatuses.Cancelled;
                order.CancelledAt = DateTime.UtcNow;
                OrderWorkflow.Log(order, OrderStatuses.Cancelled, "Total sous le minimum de paiement Stripe (0,50 €) : commande abandonnée avant paiement.", OrderAuthors.System);
                await _workflow.ReleasePromoCodeAsync(order, "total sous le minimum de paiement");
                await _orders.UpdateAsync(order);
                return OperationResult<CheckoutResult>.Invalid("Le montant à payer est trop faible pour un paiement en ligne (0,50 € minimum).");
            }

            try
            {
                var titles = await OrderWorkflowTitles(order);
                var session = await _payments.CreateSessionAsync(order, thanks,
                    $"{siteRoot}/commande/annulee?commande={order.Number}&jeton={order.TrackingToken}", _urls.Api, titles);
                order.StripeSessionId = session.Id;
                OrderWorkflow.Log(order, null, "Page de paiement Stripe ouverte.", OrderAuthors.System);
                await _orders.UpdateAsync(order);
                // La réservation du code expire avec la session Stripe.
                if (order.PromoCodeId != null && session.ExpiresAtUtc is { } expires && _promoCodes != null)
                    await _promoCodes.SetExpiryAsync(order, expires);
                // Meta : contexte du visiteur (consentement, navigateur) gardé jusqu'à la confirmation du paiement. Jamais bloquant.
                try { _metaCapi?.CheckoutStarted(MetaPurchaseFactory.KeyOf(order)); }
                catch (Exception ex) { _logger.LogWarning("API Conversions : contexte de {Number} non gardé ({Type}).", order.Number, ex.GetType().Name); }
                return OperationResult<CheckoutResult>.Ok(new CheckoutResult(order.Number, order.TrackingToken, session.Url, ModeStripe));
            }
            catch (PaymentException ex)
            {
                order.Status = OrderStatuses.Cancelled;
                order.CancelledAt = DateTime.UtcNow;
                OrderWorkflow.Log(order, OrderStatuses.Cancelled, $"Paiement impossible à préparer : {ex.Message}", OrderAuthors.System);
                await _workflow.ReleasePromoCodeAsync(order, "paiement impossible à préparer");
                await _orders.UpdateAsync(order);
                return OperationResult<CheckoutResult>.Conflict(ex.Message);
            }
        }

        /// <summary>Paiement de test (développement uniquement, et seulement pour une commande créée en mode test).</summary>
        public async Task<OperationResult<Order>> TestPaymentAsync(TestPaymentRequest request)
        {
            if (!_env.IsDevelopment()) return OperationResult<Order>.NotFound("Introuvable.");
            // Maintenance : pas de paiement simulé non plus (la commande reste en attente de paiement).
            if (await _gate.IsSuspendedAsync()) return OperationResult<Order>.Conflict(PaymentGateRules.Message, PaymentGateRules.Code);
            var order = await _orders.GetByTrackingTokenAsync(request.Token);
            if (order == null || !string.Equals(order.Number, request.Number?.Trim(), StringComparison.OrdinalIgnoreCase))
                return OperationResult<Order>.NotFound("Commande introuvable.");
            if (order.PaymentMode != PaymentModes.Test)
                return OperationResult<Order>.Invalid("Cette commande se paie avec Stripe.");
            if (order.Status != OrderStatuses.PendingPayment)
                return OperationResult<Order>.Ok(order);

            if (request.Success)
            {
                await _workflow.ConfirmPaymentAsync(order, $"test_{Guid.NewGuid():N}", OrderAuthors.Customer);
            }
            else
            {
                order.Status = OrderStatuses.Cancelled;
                order.CancelledAt = DateTime.UtcNow;
                OrderWorkflow.Log(order, OrderStatuses.Cancelled, "Paiement de test abandonné par le client.", OrderAuthors.Customer);
                await _workflow.ReleasePromoCodeAsync(order, "paiement de test abandonné");
                await _orders.UpdateAsync(order);
            }
            return OperationResult<Order>.Ok((await _orders.GetByIdAsync(order.Id))!);
        }

        private static string? Validate(CheckoutRequest r)
        {
            if (!r.AcceptTerms) return "Merci d’accepter les conditions générales de vente.";
            if (string.IsNullOrWhiteSpace(r.FirstName) || string.IsNullOrWhiteSpace(r.LastName)) return "Indiquez votre prénom et votre nom.";
            if (r.FirstName.Length > 100 || r.LastName.Length > 100) return "Prénom ou nom trop long.";
            if (string.IsNullOrWhiteSpace(r.Email) || r.Email.Length > 256 || !MailAddress.TryCreate(r.Email.Trim(), out var mail) || mail.Address != r.Email.Trim() || !mail.Host.Contains('.'))
                return "Adresse e-mail invalide.";
            // Téléphone obligatoire : le transporteur prévient ou appelle le client (colis volumineux et fragiles).
            if (string.IsNullOrWhiteSpace(r.Phone)) return "Indiquez votre numéro de téléphone : il sert uniquement au livreur.";
            if (!IsValidPhone(r.Phone)) return "Numéro de téléphone invalide.";
            return null;
        }

        /// <summary>
        /// Numéro plausible : chiffres, espaces, points, tirets, parenthèses et un « + » initial ; 9 à 15 chiffres
        /// (06 12 34 56 78, +33 6 12 34 56 78, 0032 2 123 45 67…). Mêmes règles que le site (checkoutRules.js).
        /// </summary>
        public static bool IsValidPhone(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return false;
            var p = phone.Trim();
            if (p.Length > 30) return false;
            if (p.StartsWith('+')) p = p[1..];
            if (p.Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '.' or '-' or '(' or ')'))) return false;
            var digits = p.Count(char.IsAsciiDigit);
            return digits is >= 9 and <= 15;
        }

        /// <summary>Adresses retenues pour la commande, et d'où elles viennent (pour les enregistrer dans le carnet).</summary>
        public sealed record CheckoutAddresses(CustomerAddress? Shipping, CustomerAddress? Billing, bool ShippingTyped, bool BillingTyped, string? Error)
        {
            public static CheckoutAddresses Fail(string error) => new(null, null, false, false, error);
        }

        /// <summary>
        /// Livraison : adresse du carnet (elle doit appartenir au client connecté) ou adresse saisie, validée, dans un pays livré.
        /// Facturation : identique à la livraison, celle du compte, ou saisie (tout pays connu).
        /// </summary>
        public async Task<CheckoutAddresses> ResolveAddressesAsync(CheckoutRequest r, Customer? customer)
        {
            CustomerAddress shipping;
            var shippingTyped = false;
            if (r.ShippingAddressId is int addressId)
            {
                if (customer == null) return CheckoutAddresses.Fail("Connectez-vous pour utiliser une adresse de votre carnet.");
                var saved = await _customers.GetShippingAddressAsync(customer.Id, addressId);
                // Adresse inconnue OU appartenant à un autre client : même réponse, rien n'est révélé.
                if (saved == null) return CheckoutAddresses.Fail("Cette adresse de livraison n’est pas dans votre carnet. Choisissez-en une autre.");
                shipping = saved;
            }
            else
            {
                shipping = r.ShippingAddress?.ToModel(AddressKinds.Shipping) ?? new CustomerAddress
                {
                    Kind = AddressKinds.Shipping,
                    Line1 = r.AddressLine1,
                    Line2 = r.AddressLine2,
                    PostalCode = r.PostalCode,
                    City = r.City,
                    Country = r.Country,
                };
                WithContactName(shipping, r);
                if (AddressRules.Normalize(shipping) is { } error) return CheckoutAddresses.Fail("Adresse de livraison : " + Lower(error));
                shippingTyped = true;
            }

            if (!Countries.Contains(shipping.Country))
                return CheckoutAddresses.Fail($"Nous ne livrons pas encore en {AddressRules.CountryName(shipping.Country)} ({shipping.Country}). Choisissez une adresse de livraison dans un pays livré (voir « Livraison internationale »).");

            CustomerAddress billing;
            var billingTyped = false;
            if (r.BillingSameAsShipping)
            {
                billing = shipping;
            }
            else if (r.UseAccountBilling)
            {
                if (customer == null) return CheckoutAddresses.Fail("Connectez-vous pour utiliser l’adresse de facturation de votre compte.");
                var book = await _customers.GetAddressBookAsync(customer.Id);
                billing = book?.EffectiveBilling ?? shipping;
            }
            else
            {
                if (r.BillingAddress == null) return CheckoutAddresses.Fail("Indiquez l’adresse de facturation, ou cochez « identique à l’adresse de livraison ».");
                billing = r.BillingAddress.ToModel(AddressKinds.Billing);
                WithContactName(billing, r);
                if (AddressRules.Normalize(billing) is { } error) return CheckoutAddresses.Fail("Adresse de facturation : " + Lower(error));
                billingTyped = true;
            }

            return new CheckoutAddresses(shipping, billing, shippingTyped, billingTyped, null);
        }

        /// <summary>
        /// Client connecté : l'adresse de livraison saisie rejoint son carnet s'il le demande, ou d'office si le carnet est vide
        /// (elle devient alors sa favorite) ; l'adresse de facturation saisie remplace celle du compte s'il le demande.
        /// Un carnet plein n'empêche jamais de commander.
        /// </summary>
        private async Task SaveToAddressBookAsync(Customer customer, CheckoutRequest r, CheckoutAddresses a)
        {
            try
            {
                if (a.ShippingTyped)
                {
                    var book = await _customers.GetAddressBookAsync(customer.Id);
                    var empty = book == null || book.Shipping.Count == 0;
                    if (r.SaveShippingAddress || empty)
                    {
                        var saved = await _customers.AddShippingAddressAsync(customer.Id, Copy(a.Shipping!, AddressKinds.Shipping), makeDefault: empty);
                        if (saved.Error != null) _logger.LogInformation("Adresse non ajoutée au carnet du client {CustomerId} : {Error}", customer.Id, saved.Error);
                    }
                }
                if (a.BillingTyped && r.SaveBillingAddress)
                    await _customers.SetBillingAddressAsync(customer.Id, Copy(a.Billing!, AddressKinds.Billing), sameAsShipping: false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Carnet d'adresses du client {CustomerId} non mis à jour (la commande continue).", customer.Id);
            }
        }

        /// <summary>Recopie les deux adresses dans la commande : elles ne changeront plus, même si le carnet change.</summary>
        public static void CopyAddresses(Order order, CustomerAddress shipping, CustomerAddress billing)
        {
            order.AddressLine1 = shipping.Line1;
            order.AddressLine2 = shipping.Line2;
            order.PostalCode = shipping.PostalCode;
            order.City = shipping.City;
            order.Country = shipping.Country;
            order.ShippingFirstName = shipping.FirstName;
            order.ShippingLastName = shipping.LastName;
            order.ShippingCompany = shipping.Company;

            order.BillingFirstName = billing.FirstName;
            order.BillingLastName = billing.LastName;
            order.BillingCompany = billing.Company;
            order.BillingAddressLine1 = billing.Line1;
            order.BillingAddressLine2 = billing.Line2;
            order.BillingPostalCode = billing.PostalCode;
            order.BillingCity = billing.City;
            order.BillingCountry = billing.Country;
        }

        private static void WithContactName(CustomerAddress a, CheckoutRequest r)
        {
            if (!string.IsNullOrWhiteSpace(a.LastName)) return;
            a.FirstName = r.FirstName;
            a.LastName = r.LastName;
        }

        private static CustomerAddress Copy(CustomerAddress a, string kind) => new()
        {
            Kind = kind, Label = a.Label, FirstName = a.FirstName, LastName = a.LastName, Company = a.Company, Line1 = a.Line1, Line2 = a.Line2,
            PostalCode = a.PostalCode, City = a.City, Country = a.Country, Phone = a.Phone,
        };

        private static string Lower(string message) => message.Length == 0 ? message : char.ToLowerInvariant(message[0]) + message[1..];

        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
