using System.Collections.Concurrent;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Promotions;

namespace Mimiarte.Api.Services.Promotions
{
    /// <summary>Qui demande le code et pour quoi : panier (contrôles possibles seulement) ou commande (contrôle complet).</summary>
    public sealed record PromoCodeRequest(
        string? Code, string? Ip, int? CustomerId, bool Full,
        string? Email = null, string? Country = null, string? PostalCode = null, string? AddressLine1 = null, int? ExcludeOrderId = null)
    {
        public string? EmailKey => string.IsNullOrWhiteSpace(Email) ? null : PromoIdentity.EmailKey(Email);
        public string? AddressKey => string.IsNullOrWhiteSpace(AddressLine1) || string.IsNullOrWhiteSpace(Country) ? null
            : PromoIdentity.AddressKey(Country, PostalCode, AddressLine1);
    }

    /// <summary>Code demandé, accepté (ErrorCode null) ou refusé, et les lignes après application (prix déjà remisés).</summary>
    public sealed record PromoCodeApplication(string Input, PromoCode? Code, string? ErrorCode, long DiscountCents, IReadOnlyList<PricedLine> Lines)
    {
        public bool Valid => ErrorCode == null && Code != null;
        public string? Error => ErrorCode == null ? null : PromoCodeErrors.Message(ErrorCode);

        /// <summary>Bloc « promoCode » de la réponse du panier (montants en euros).</summary>
        public object View() => new
        {
            code = Code?.Code ?? Input,
            valid = Valid,
            discount = DiscountCents / 100m,
            stackable = Code?.Stackable ?? false,
            errorCode = ErrorCode,
            error = Error,
        };
    }

    /// <summary>
    /// Anti force brute : une même adresse IP qui essaie plus de 10 codes INCONNUS différents en 10 minutes voit ses codes
    /// refusés (429) jusqu'à ce que la fenêtre se vide. Le même code inconnu renvoyé par le panier ne compte qu'une fois.
    /// En mémoire du serveur (une seule instance de l'API).
    /// </summary>
    public sealed class PromoCodeAttemptLimiter
    {
        public const int MaxUnknownCodes = 10;
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

        private readonly ConcurrentDictionary<string, Dictionary<string, DateTime>> _attempts = new();
        private readonly TimeProvider _clock;

        public PromoCodeAttemptLimiter(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

        private DateTime Now => _clock.GetUtcNow().UtcDateTime;

        public bool IsBlocked(string? ip)
        {
            if (string.IsNullOrEmpty(ip) || !_attempts.TryGetValue(ip, out var codes)) return false;
            lock (codes) { Prune(codes); return codes.Count >= MaxUnknownCodes; }
        }

        public void RecordUnknown(string? ip, string code)
        {
            if (string.IsNullOrEmpty(ip)) return;
            var codes = _attempts.GetOrAdd(ip, _ => new Dictionary<string, DateTime>());
            lock (codes) { Prune(codes); codes[code] = Now; }
            if (_attempts.Count > 20_000) Cleanup();
        }

        private void Prune(Dictionary<string, DateTime> codes)
        {
            var limit = Now - Window;
            foreach (var old in codes.Where(c => c.Value <= limit).Select(c => c.Key).ToList()) codes.Remove(old);
        }

        private void Cleanup()
        {
            foreach (var (ip, codes) in _attempts.ToArray())
                lock (codes) { Prune(codes); if (codes.Count == 0) _attempts.TryRemove(ip, out _); }
        }
    }

    /// <summary>
    /// Codes promo appliqués en UN SEUL ENDROIT, après OrderPricer : panier (QuoteAsync), commande (CreateAsync) et donc
    /// Stripe (prix unitaires de la commande) donnent le même total. Réservation à la commande, utilisation au paiement,
    /// libération à l'abandon (OrderWorkflow).
    /// </summary>
    public sealed class PromoCodeService
    {
        /// <summary>Réservation par défaut : la session Stripe dure 2 h (PaymentGateway), plus une marge.</summary>
        public static readonly TimeSpan ReservationDuration = TimeSpan.FromHours(2) + TimeSpan.FromMinutes(10);

        private readonly IPromoCodeStore _store;
        private readonly PromoCodeAttemptLimiter _limiter;
        private readonly ILogger<PromoCodeService> _logger;
        private readonly TimeProvider _clock;

        public PromoCodeService(IPromoCodeStore store, PromoCodeAttemptLimiter limiter, ILogger<PromoCodeService> logger, TimeProvider? clock = null)
        { _store = store; _limiter = limiter; _logger = logger; _clock = clock ?? TimeProvider.System; }

        public DateTime Now => _clock.GetUtcNow().UtcDateTime;

        /// <summary>Contrôle et calcul du code sur les lignes tarifées ; lignes rendues remisées si le code est accepté.</summary>
        public async Task<PromoCodeApplication> ApplyAsync(IReadOnlyList<PricedLine> priced, PromoCodeRequest request, CancellationToken ct = default)
        {
            var input = PromoCodeRules.NormalizeCode(request.Code);
            PromoCodeApplication Refuse(string error, PromoCode? code = null) => new(input, code, error, 0, priced);

            if (_limiter.IsBlocked(request.Ip)) return Refuse(PromoCodeErrors.TooManyAttempts);
            var code = PromoCodeRules.IsWellFormed(input) ? await _store.GetByCodeAsync(input, ct) : null;
            if (code is null || !code.Enabled)
            {
                _limiter.RecordUnknown(request.Ip, input);
                return Refuse(PromoCodeErrors.Unknown);
            }

            var now = Now;
            var usage = (await _store.UsageAsync(new[] { code.Id }, now, ct)).GetValueOrDefault(code.Id) ?? PromoCodeUsage.None;
            bool? usedByPerson = null, paidOrder = null;
            // « Une fois par personne » vérifié dès le devis (panier, page de commande) quand la personne est connue (compte
            // connecté ou e-mail saisi) : un code déjà utilisé n'apparaît plus comme appliqué avant le clic sur « Payer ».
            if (!request.Full && (request.CustomerId != null || request.EmailKey != null))
                usedByPerson = await _store.UsedByPersonAsync(code.Id, request.CustomerId, request.EmailKey, null, now, ct);
            if (request.Full)
            {
                usedByPerson = await _store.UsedByPersonAsync(code.Id, request.CustomerId, request.EmailKey, request.AddressKey, now, ct);
                if (code.FirstOrderOnly)
                    paidOrder = await _store.HasPaidOrderAsync(request.CustomerId, request.EmailKey, request.Country, request.PostalCode,
                        request.AddressKey, request.ExcludeOrderId, ct);
            }

            var lines = priced.Where(p => p.Item != null).ToList();
            var outcome = PromoCodeRules.Evaluate(code, new PromoCodeFacts(usage, request.CustomerId, usedByPerson, paidOrder), ToCodeLines(lines), now);
            if (!outcome.Valid) return Refuse(outcome.ErrorCode!, code);
            return new PromoCodeApplication(input, code, null, outcome.DiscountCents, ApplyToLines(priced, outcome));
        }

        /// <summary>Lignes vues par le calcul (collection connue d'OrderPricer).</summary>
        public static IReadOnlyList<PromoCodeLine> ToCodeLines(IReadOnlyList<PricedLine> lines)
            => lines.Select(p => new PromoCodeLine(p.Item!.ArtworkId, p.CollectionId, p.Item.UnitPriceCents, p.Item.PromoDiscountCents, p.Item.Quantity)).ToList();

        /// <summary>
        /// Effet du code reporté sur les lignes (fonction pure sur les lignes données) : prix unitaire remisé, remise du code
        /// d'un exemplaire ; promotion retirée de la ligne quand un code non cumulable la remplace.
        /// </summary>
        public static IReadOnlyList<PricedLine> ApplyToLines(IReadOnlyList<PricedLine> priced, PromoCodeOutcome outcome)
        {
            var result = new List<PricedLine>(priced.Count);
            var k = 0;
            foreach (var p in priced)
            {
                if (p.Item is not { } item) { result.Add(p); continue; }
                var r = outcome.Lines[k++];
                if (r.CodeDiscountCents <= 0) { result.Add(p); continue; }
                item.UnitPriceCents = r.UnitPriceCents;
                item.CodeDiscountCents = r.CodeDiscountCents;
                if (r.RemovePromo)
                {
                    item.PromoOfferId = null;
                    item.PromoName = null;
                    item.PromoMention = null;
                    item.PromoDiscountCents = null;
                    result.Add(p with { Promo = null });
                }
                else result.Add(p);
            }
            return result;
        }

        /// <summary>Code accepté reporté sur la commande (avant son enregistrement).</summary>
        public static void Stamp(Order order, PromoCodeApplication app)
        {
            order.PromoCodeId = app.Code!.Id;
            order.PromoCode = app.Code.Code;
            order.PromoCodeDiscountCents = app.DiscountCents;
        }

        /// <summary>Réservation atomique après la création de la commande ; rend null si réservée, sinon le code d'erreur.</summary>
        public async Task<string?> ReserveAsync(PromoCodeApplication app, Order order, PromoCodeRequest request, DateTime? expiresAtUtc = null, CancellationToken ct = default)
        {
            var now = Now;
            var redemption = new PromoRedemption(0, app.Code!.Id, order.Id, order.Number, request.CustomerId,
                request.EmailKey ?? PromoIdentity.EmailKey(order.Email),
                request.AddressKey ?? PromoIdentity.AddressKey(order.Country, order.PostalCode, order.AddressLine1),
                null, RedemptionStatuses.Reserved, app.DiscountCents, now, null, expiresAtUtc ?? now + ReservationDuration);
            var error = await _store.TryReserveAsync(redemption, app.Code.MaxUses, now, ct);
            if (error != null) _logger.LogInformation("Code promo {Code} non réservé pour {Number} : {Error}.", app.Code.Code, order.Number, error);
            return error;
        }

        /// <summary>Fin de réservation = fin de la session Stripe. Erreur journalisée, jamais bloquante.</summary>
        public async Task SetExpiryAsync(Order order, DateTime expiresAtUtc)
        {
            try { await _store.SetExpiryAsync(order.Id, expiresAtUtc); }
            catch (Exception ex) { _logger.LogWarning(ex, "Expiration de la réservation du code promo de {Number} non enregistrée.", order.Number); }
        }
    }
}
