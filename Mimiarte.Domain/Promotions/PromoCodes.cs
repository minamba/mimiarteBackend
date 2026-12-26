using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Promotions
{
    /// <summary>Portée d'un code promo : tout le site, des collections, des tableaux, ou des clients précis.</summary>
    public static class PromoCodeScopes
    {
        public const string Site = "site";
        public const string Collections = "collections";
        public const string Artworks = "artworks";
        public const string Customers = "customers";
        public static readonly IReadOnlyList<string> All = new[] { Site, Collections, Artworks, Customers };
    }

    /// <summary>État d'une utilisation de code : réservée (paiement en cours), utilisée (payée), libérée.</summary>
    public static class RedemptionStatuses
    {
        public const string Reserved = "reserved";
        public const string Used = "used";
        public const string Released = "released";
    }

    /// <summary>Statut d'un code dans la liste de l'admin.</summary>
    public static class PromoCodeStatuses
    {
        public const string Active = "active";
        public const string Scheduled = "scheduled";
        public const string Expired = "expired";
        public const string Disabled = "disabled";
        public const string Exhausted = "exhausted";
    }

    /// <summary>Codes d'erreur renvoyés au site (contrat API ↔ site) et leur message français.</summary>
    public static class PromoCodeErrors
    {
        public const string Unknown = "PROMO_UNKNOWN";
        public const string NotStarted = "PROMO_NOT_STARTED";
        public const string Expired = "PROMO_EXPIRED";
        public const string Exhausted = "PROMO_EXHAUSTED";
        public const string LoginRequired = "PROMO_LOGIN_REQUIRED";
        public const string NotForYou = "PROMO_NOT_FOR_YOU";
        public const string AlreadyUsed = "PROMO_ALREADY_USED";
        public const string FirstOrder = "PROMO_FIRST_ORDER";
        public const string NotApplicable = "PROMO_NOT_APPLICABLE";
        public const string BetterOffer = "PROMO_BETTER_OFFER";
        /// <summary>Anti force brute : trop de codes inconnus essayés depuis la même adresse IP (HTTP 429).</summary>
        public const string TooManyAttempts = "PROMO_TOO_MANY";

        // Admin
        public const string Taken = "PROMO_CODE_TAKEN";
        public const string Used = "PROMO_CODE_USED";
        public const string Invalid = "PROMO_CODE_INVALID";
        public const string NotFound = "PROMO_CODE_NOT_FOUND";

        public static string Message(string code) => code switch
        {
            Unknown => "Ce code promo n’existe pas.",
            NotStarted => "Ce code promo n’est pas encore valable.",
            Expired => "Ce code promo a expiré.",
            Exhausted => "Ce code promo a atteint son nombre maximal d’utilisations.",
            LoginRequired => "Connectez-vous pour utiliser ce code promo.",
            NotForYou => "Ce code promo n’est pas valable pour votre compte.",
            AlreadyUsed => "Vous avez déjà utilisé ce code promo.",
            FirstOrder => "Ce code promo est réservé à une première commande.",
            NotApplicable => "Ce code promo ne s’applique à aucune œuvre de votre panier.",
            BetterOffer => "La promotion en cours est déjà plus avantageuse que ce code promo.",
            TooManyAttempts => "Trop de codes promo essayés. Réessayez dans quelques minutes.",
            Taken => "Ce code existe déjà : choisissez-en un autre.",
            Used => "Ce code a déjà servi : il ne peut plus être supprimé. Désactivez-le à la place.",
            NotFound => "Code promo introuvable.",
            _ => "Code promo refusé.",
        };
    }

    /// <summary>Code promo tel que réglé dans l'admin · Codes promo. Value : pourcentage (≤ 90) ou euros.</summary>
    public sealed record PromoCode(
        int Id, string Code, string? Description, string Kind, decimal Value, string Scope, IReadOnlyList<string> TargetKeys,
        bool Stackable, bool FirstOrderOnly, int? MaxUses, DateTime? StartsAtUtc, DateTime? EndsAtUtc, bool Enabled,
        DateTime CreatedAtUtc = default, DateTime UpdatedAtUtc = default, bool ShowInBanner = false,
        IReadOnlyList<string>? BannerLangs = null, bool UnlimitedPerPerson = false)
    {
        /// <summary>Langues du site où le code paraît dans le bandeau (vide = toutes). Le code reste accepté partout.</summary>
        public bool ShownInBannerFor(string lang) => BannerLangs is not { Count: > 0 } || BannerLangs.Contains(lang);
    }

    /// <summary>Une utilisation d'un code (table promo_code_redemptions).</summary>
    public sealed record PromoRedemption(
        long Id, int CodeId, int OrderId, string OrderNumber, int? CustomerId, string EmailKey, string AddressKey,
        string? CardFingerprint, string Status, long DiscountCents, DateTime CreatedAtUtc, DateTime? UsedAtUtc,
        DateTime ExpiresAtUtc, bool Flagged = false);

    /// <summary>Ligne de la liste « utilisations » d'un code (admin).</summary>
    public sealed record PromoRedemptionView(string OrderNumber, string Email, string CustomerName, long DiscountCents,
        string Status, DateTime At, bool Flagged);

    /// <summary>Utilisations d'un code : payées, et réservations encore valables.</summary>
    public sealed record PromoCodeUsage(int Used, int Reserved)
    {
        public int Total => Used + Reserved;
        public static readonly PromoCodeUsage None = new(0, 0);
    }

    /// <summary>Ce qu'on sait de la personne et du code au moment du contrôle. Null = inconnu (au panier) : contrôle sauté.</summary>
    public sealed record PromoCodeFacts(
        PromoCodeUsage Usage, int? CustomerId, bool? AlreadyUsedByPerson = null, bool? HasPaidOrder = null);

    /// <summary>Une ligne du panier (déjà passée par OrderPricer) vue par le calcul du code.</summary>
    public sealed record PromoCodeLine(int ArtworkId, int CollectionId, long UnitPriceCents, long? PromoDiscountCents, int Quantity);

    /// <summary>Effet du code sur une ligne : remise d'un exemplaire, nouveau prix unitaire, promotion retirée ou non.</summary>
    public sealed record PromoCodeLineResult(long CodeDiscountCents, long UnitPriceCents, bool RemovePromo)
    {
        public static PromoCodeLineResult Untouched(PromoCodeLine l) => new(0, l.UnitPriceCents, false);
    }

    /// <summary>Résultat complet : code d'erreur (null = accepté), remise totale et effet ligne par ligne (même ordre).</summary>
    public sealed record PromoCodeOutcome(string? ErrorCode, long DiscountCents, IReadOnlyList<PromoCodeLineResult> Lines)
    {
        public bool Valid => ErrorCode == null;
    }

    /// <summary>Stockage des codes promo et de leurs utilisations (migration AddPromoCodes).</summary>
    public interface IPromoCodeStore
    {
        Task<IReadOnlyList<PromoCode>> ListAsync(CancellationToken ct = default);
        Task<PromoCode?> GetAsync(int id, CancellationToken ct = default);
        /// <summary>Code déjà normalisé (MAJUSCULES).</summary>
        Task<PromoCode?> GetByCodeAsync(string code, CancellationToken ct = default);
        /// <summary>Création (Id = 0) ou modification ; null si le code (texte) appartient déjà à un autre code.</summary>
        Task<PromoCode?> SaveAsync(PromoCode code, CancellationToken ct = default);
        Task<bool> DeleteAsync(int id, CancellationToken ct = default);

        /// <summary>Utilisations (payées + réservations non expirées) des codes donnés.</summary>
        Task<IReadOnlyDictionary<int, PromoCodeUsage>> UsageAsync(IReadOnlyCollection<int> codeIds, DateTime nowUtc, CancellationToken ct = default);
        /// <summary>La même personne (client, e-mail ou adresse) a-t-elle une utilisation payée ou réservée non expirée de ce code ?</summary>
        Task<bool> UsedByPersonAsync(int codeId, int? customerId, string? emailKey, string? addressKey, DateTime nowUtc, CancellationToken ct = default);
        /// <summary>Commande déjà payée (autre que excludeOrderId) du même client, du même e-mail ou à la même adresse ?</summary>
        Task<bool> HasPaidOrderAsync(int? customerId, string? emailKey, string? country, string? postalCode, string? addressKey, int? excludeOrderId, CancellationToken ct = default);

        /// <summary>
        /// Réservation ATOMIQUE : le code est verrouillé (une réservation à la fois par code), le plafond et « une fois par
        /// personne » sont recontrôlés, puis la réservation est ajoutée. Rend null si réservée, sinon le code d'erreur.
        /// </summary>
        Task<string?> TryReserveAsync(PromoRedemption redemption, int? maxUses, DateTime nowUtc, CancellationToken ct = default);
        Task SetExpiryAsync(int orderId, DateTime expiresAtUtc, CancellationToken ct = default);
        /// <summary>
        /// Paiement confirmé : réservation → « used », empreinte de carte enregistrée. Rend l'utilisation (null si la commande
        /// n'en a pas) ; Flagged = cette carte a déjà servi pour CE code (autre utilisation payée).
        /// </summary>
        Task<PromoRedemption?> MarkUsedAsync(int orderId, string? cardFingerprint, DateTime nowUtc, CancellationToken ct = default);
        /// <summary>Session expirée, paiement échoué, commande annulée : utilisation libérée. Rend true si quelque chose a changé.</summary>
        Task<bool> ReleaseAsync(int orderId, CancellationToken ct = default);
        /// <summary>Le code a-t-il déjà servi (utilisation payée ou réservation non expirée) ?</summary>
        Task<bool> HasBeenUsedAsync(int codeId, DateTime nowUtc, CancellationToken ct = default);
        Task<IReadOnlyList<PromoRedemptionView>> ListRedemptionsAsync(int codeId, CancellationToken ct = default);
    }

    /// <summary>
    /// Normalisation anti-abus : une personne = même client OU même e-mail normalisé OU même adresse normalisée OU même carte.
    /// </summary>
    public static class PromoIdentity
    {
        /// <summary>
        /// Clé d'e-mail : minuscules, sans espaces autour ; partie avant « + » seulement ; gmail.com / googlemail.com : points
        /// retirés et domaine gmail.com. LA MÊME RÈGLE est reprise en SQL dans la migration AddPromoCodes (rattrapage).
        /// </summary>
        public static string EmailKey(string? email)
        {
            var e = (email ?? string.Empty).Trim().ToLowerInvariant();
            var at = e.LastIndexOf('@');
            if (at < 0) return Cut(e, 256);
            var local = e[..at];
            var domain = e[(at + 1)..];
            var plus = local.IndexOf('+');
            if (plus >= 0) local = local[..plus];
            if (domain is "gmail.com" or "googlemail.com")
            {
                local = local.Replace(".", string.Empty);
                domain = "gmail.com";
            }
            return Cut($"{local}@{domain}", 256);
        }

        /// <summary>Clé d'adresse : SHA-256 (hexadécimal) de « pays|code postal|ligne 1 » normalisés.</summary>
        public static string AddressKey(string? country, string? postalCode, string? line1)
        {
            var text = $"{Text(country)}|{PostalCode(postalCode)}|{Text(line1)}";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }

        /// <summary>Code postal normalisé : minuscules sans accents, lettres et chiffres seulement (« 75 001 » = « 75001 »).</summary>
        public static string PostalCode(string? postalCode) => new(Text(postalCode).Where(char.IsLetterOrDigit).ToArray());

        /// <summary>Texte normalisé : minuscules, sans accents, ponctuation retirée (remplacée par un espace), espaces réduits.</summary>
        public static string Text(string? value)
        {
            var s = (value ?? string.Empty).Trim().ToLowerInvariant()
                .Replace("œ", "oe").Replace("æ", "ae").Replace("ß", "ss");
            var sb = new StringBuilder(s.Length);
            foreach (var c in s.Normalize(NormalizationForm.FormD))
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(char.IsLetterOrDigit(c) ? c : ' ');   // ponctuation, symboles, espaces → séparateur
            }
            return Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC), @"\s+", " ").Trim();
        }

        private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
    }

    /// <summary>
    /// Règles pures des codes promo : saisie, statut admin, éligibilité (codes d'erreur) et calcul de la remise, appliqué
    /// APRÈS les promotions (OrderPricer) : panier, commande et Stripe donnent le même total.
    /// </summary>
    public static class PromoCodeRules
    {
        public const decimal MaxPercent = 100m;      // 100 % = tableau offert (choix de Min's, 26/12/2026)
        public const long MinUnitPriceCents = 0;     // un code peut rendre un tableau gratuit
        public const int MaxTargets = 500;
        private static readonly Regex CodePattern = new("^[A-Z0-9_-]{3,30}$", RegexOptions.Compiled);

        /// <summary>Code saisi par le client ou l'admin : sans espaces autour, en MAJUSCULES.</summary>
        public static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

        public static bool IsWellFormed(string code) => CodePattern.IsMatch(code);

        /// <summary>Contrôle de saisie admin ; null = valide, sinon le message exact.</summary>
        public static string? Validate(PromoCode c)
        {
            if (!IsWellFormed(c.Code)) return "Le code doit compter 3 à 30 caractères : lettres, chiffres, « - » ou « _ » (ex. BIENVENUE10).";
            if (c.Description is { Length: > 200 }) return "La description dépasse 200 caractères.";
            if (!DiscountKinds.All.Contains(c.Kind)) return "Type de remise inconnu.";
            if (c.Value <= 0) return "La remise doit être supérieure à zéro.";
            if (c.Kind == DiscountKinds.Percent && c.Value > MaxPercent) return $"La remise ne peut pas dépasser {MaxPercent} %.";
            if (decimal.Round(c.Value, 2) != c.Value) return c.Kind == DiscountKinds.Percent ? "Pourcentage : deux décimales au plus." : "Montant : centimes au plus.";
            if (!PromoCodeScopes.All.Contains(c.Scope)) return "Portée du code inconnue.";
            if (c.Scope != PromoCodeScopes.Site)
            {
                if (c.TargetKeys.Count == 0) return "Choisissez au moins un élément concerné par le code.";
                if (c.TargetKeys.Any(k => !int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0))
                    return "Éléments concernés invalides.";
            }
            if (c.MaxUses is < 1) return "Le nombre maximal d’utilisations doit être d’au moins 1 (vide = illimité).";
            if (c.StartsAtUtc is { } s && c.EndsAtUtc is { } e && e <= s) return "La date de fin doit être après la date de début.";
            return null;
        }

        /// <summary>Statut affiché dans l'admin.</summary>
        public static string Status(PromoCode c, PromoCodeUsage usage, DateTime nowUtc)
        {
            if (!c.Enabled) return PromoCodeStatuses.Disabled;
            if (c.EndsAtUtc is { } end && end <= nowUtc) return PromoCodeStatuses.Expired;
            if (c.StartsAtUtc is { } start && start > nowUtc) return PromoCodeStatuses.Scheduled;
            if (c.MaxUses is int max && usage.Total >= max) return PromoCodeStatuses.Exhausted;
            return PromoCodeStatuses.Active;
        }

        /// <summary>
        /// Contrôles indépendants du panier, dans l'ordre du contrat. Un fait inconnu (null, au panier) n'est pas contrôlé :
        /// il le sera à la commande.
        /// </summary>
        public static string? Check(PromoCode? c, PromoCodeFacts facts, DateTime nowUtc)
        {
            if (c is null || !c.Enabled) return PromoCodeErrors.Unknown;
            if (c.StartsAtUtc is { } start && start > nowUtc) return PromoCodeErrors.NotStarted;
            if (c.EndsAtUtc is { } end && end <= nowUtc) return PromoCodeErrors.Expired;
            if (c.MaxUses is int max && facts.Usage.Total >= max) return PromoCodeErrors.Exhausted;
            if (c.Scope == PromoCodeScopes.Customers)
            {
                if (facts.CustomerId is not int customerId) return PromoCodeErrors.LoginRequired;
                if (!c.TargetKeys.Contains(customerId.ToString(CultureInfo.InvariantCulture))) return PromoCodeErrors.NotForYou;
            }
            if (!c.UnlimitedPerPerson && facts.AlreadyUsedByPerson == true) return PromoCodeErrors.AlreadyUsed;
            if (c.FirstOrderOnly && facts.HasPaidOrder == true) return PromoCodeErrors.FirstOrder;
            return null;
        }

        /// <summary>La ligne est-elle dans la portée du code ?</summary>
        public static bool InScope(PromoCode c, PromoCodeLine line) => c.Scope switch
        {
            PromoCodeScopes.Site or PromoCodeScopes.Customers => true,
            PromoCodeScopes.Collections => c.TargetKeys.Contains(line.CollectionId.ToString(CultureInfo.InvariantCulture)),
            PromoCodeScopes.Artworks => c.TargetKeys.Contains(line.ArtworkId.ToString(CultureInfo.InvariantCulture)),
            _ => false,
        };

        /// <summary>
        /// Calcul de la remise (lignes déjà tarifées par OrderPricer, promotions comprises) :
        /// - percent : remise d'un exemplaire = arrondi(base × %) ; cumulable : base = prix actuel ; non cumulable : base = prix
        ///   avant promotion, et le code ne remplace la promotion que s'il remise davantage (sinon la ligne est inchangée) ;
        /// - amount : montant réparti au prorata des lignes concernées (base × quantité), en centimes entiers par exemplaire,
        ///   arrondi vers le bas ; même règle de remplacement de la promotion si non cumulable ;
        /// - prix unitaire jamais négatif (0 € = tableau offert).
        /// </summary>
        public static IReadOnlyList<PromoCodeLineResult> Compute(PromoCode c, IReadOnlyList<PromoCodeLine> lines)
        {
            long Base(PromoCodeLine l) => c.Stackable ? l.UnitPriceCents : l.UnitPriceCents + (l.PromoDiscountCents ?? 0);
            var concerned = lines.Select(l => InScope(c, l) && l.Quantity > 0 && l.UnitPriceCents > 0).ToList();

            // Remise brute d'un exemplaire, avant plancher et comparaison avec la promotion.
            var raw = new long[lines.Count];
            if (c.Kind == DiscountKinds.Percent)
            {
                for (var i = 0; i < lines.Count; i++)
                    if (concerned[i]) raw[i] = (long)Math.Round(Base(lines[i]) * c.Value / 100m, MidpointRounding.AwayFromZero);
            }
            else
            {
                var amount = (long)Math.Round(c.Value * 100m, MidpointRounding.AwayFromZero);
                var weight = lines.Select((l, i) => concerned[i] ? Base(l) * l.Quantity : 0L).Sum();
                if (weight > 0)
                    for (var i = 0; i < lines.Count; i++)
                        if (concerned[i]) raw[i] = (long)Math.Floor((decimal)amount * Base(lines[i]) / weight);
            }

            var result = new List<PromoCodeLineResult>(lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (!concerned[i] || raw[i] <= 0) { result.Add(PromoCodeLineResult.Untouched(l)); continue; }
                var b = Base(l);
                var discount = Math.Min(raw[i], b - MinUnitPriceCents);   // jamais sous 0 €
                var promo = l.PromoDiscountCents ?? 0;
                if (discount <= 0) { result.Add(PromoCodeLineResult.Untouched(l)); continue; }
                if (c.Stackable || promo <= 0)
                    result.Add(new PromoCodeLineResult(discount, b - discount, false));
                else if (discount > promo)   // non cumulable : le code remplace la promotion, plus faible
                    result.Add(new PromoCodeLineResult(discount, b - discount, true));
                else
                    result.Add(PromoCodeLineResult.Untouched(l));   // la promotion reste, plus avantageuse
            }
            return result;
        }

        /// <summary>Contrôles + calcul : PROMO_NOT_APPLICABLE (aucune ligne dans la portée ou rien à remiser), PROMO_BETTER_OFFER.</summary>
        public static PromoCodeOutcome Evaluate(PromoCode? c, PromoCodeFacts facts, IReadOnlyList<PromoCodeLine> lines, DateTime nowUtc)
        {
            var untouched = lines.Select(PromoCodeLineResult.Untouched).ToList();
            if (Check(c, facts, nowUtc) is { } error) return new PromoCodeOutcome(error, 0, untouched);
            var inScope = lines.Where(l => InScope(c!, l) && l.Quantity > 0 && l.UnitPriceCents > 0).ToList();
            if (inScope.Count == 0) return new PromoCodeOutcome(PromoCodeErrors.NotApplicable, 0, untouched);
            var computed = Compute(c!, lines);
            var total = computed.Select((r, i) => r.CodeDiscountCents * lines[i].Quantity).Sum();
            if (total <= 0)
            {
                // Non cumulable et chaque ligne concernée a déjà une promotion au moins aussi forte.
                var better = !c!.Stackable && inScope.All(l => (l.PromoDiscountCents ?? 0) > 0);
                return new PromoCodeOutcome(better ? PromoCodeErrors.BetterOffer : PromoCodeErrors.NotApplicable, 0, untouched);
            }
            return new PromoCodeOutcome(null, total, computed);
        }
    }
}
