namespace Mimiarte.Domain.Promotions
{
    /// <summary>Type de remise : pourcentage du prix, ou montant en euros retiré du prix.</summary>
    public static class DiscountKinds
    {
        public const string Percent = "percent";
        public const string Amount = "amount";
        public static readonly IReadOnlyList<string> All = new[] { Percent, Amount };
    }

    /// <summary>Ce que vise une offre : tout le site, des collections, des œuvres, des supports ou des formats.</summary>
    public static class OfferTargets
    {
        public const string Site = "site";
        public const string Collections = "collections";
        public const string Artworks = "artworks";
        public const string Supports = "supports";
        public const string Sizes = "sizes";
        public static readonly IReadOnlyList<string> All = new[] { Site, Collections, Artworks, Supports, Sizes };
    }

    /// <summary>
    /// Une offre (remise) telle que réglée dans l'admin · Promotions. Mention = texte français (obligatoire) ;
    /// Mentions = traductions facultatives (en, de, es, it, ar, zh) : vide = repli sur le français.
    /// BannerTexts = texte du bandeau sous la navbar par langue du site (≤ 140 car., « fr » obligatoire si ShowInBanner).
    /// </summary>
    public sealed record PromoOffer(
        int Id, string Name, string Mention, string Kind, decimal Value, string Target, IReadOnlyList<string> TargetKeys,
        DateTime? StartsAtUtc, DateTime? EndsAtUtc, bool Enabled, bool ShowCountdown, DateTime? ActivatedAtUtc,
        IReadOnlyDictionary<string, string>? Mentions = null,
        IReadOnlyDictionary<string, string>? BannerTexts = null, bool ShowInBanner = false);

    /// <summary>Ce qu'on sait d'une ligne de prix pour savoir si une offre la vise.</summary>
    public sealed record PromoLine(int ArtworkId, int CollectionId, string Support, string Size);

    /// <summary>Un prix relevé pour une variante à une date (historique des prix, directive Omnibus).</summary>
    public sealed record PricePoint(DateTime AtUtc, decimal Price);

    /// <summary>
    /// Remise appliquée à une ligne. ReferencePrice = prix le plus bas des 30 jours avant la remise (prix barré) ;
    /// null quand l'historique ne couvre pas ces 30 jours ou quand il n'est pas supérieur au nouveau prix :
    /// on n'affiche alors AUCUN prix barré, seulement la mention.
    /// </summary>
    public sealed record AppliedDiscount(
        int OfferId, string Mention, decimal OriginalPrice, decimal Price, decimal? ReferencePrice,
        DateTime? EndsAtUtc, bool ShowCountdown, string OfferName = "", IReadOnlyDictionary<string, string>? Mentions = null)
    {
        /// <summary>Mention dans la langue demandée (vide ou absente = français).</summary>
        public string MentionIn(string? lang) => PromotionRules.MentionFor(Mention, Mentions, lang);
    }

    /// <summary>« À partir de » remisé d'une carte : prix de la variante la moins chère, son prix barré légal (null = aucun) et l'offre.</summary>
    public sealed record CardPromo(decimal Price, decimal? ReferencePrice, AppliedDiscount Discount);

    /// <summary>Visuel promo de l'accueil (à la place du héros).</summary>
    public sealed record PromoVisual(int Id, bool IsShown, bool IsVisible, DateTime? StartsAtUtc, DateTime? EndsAtUtc);

    /// <summary>
    /// Règles pures des promotions : offre active, cible, prix remisé, meilleure offre d'une ligne,
    /// prix de référence sur 30 jours (art. L112-1-1 du Code de la consommation), visuel affiché.
    /// </summary>
    public static class PromotionRules
    {
        /// <summary>Durée de référence du prix barré (directive Omnibus) : 30 jours avant la remise.</summary>
        public static readonly TimeSpan ReferenceWindow = TimeSpan.FromDays(30);

        public const decimal MaxPercent = 90m;

        /// <summary>Langues où la mention d'une offre peut être traduite (le français est la mention elle-même).</summary>
        public static readonly IReadOnlyList<string> MentionLanguages = new[] { "en", "de", "es", "it", "ar", "zh" };

        /// <summary>Mention à afficher dans une langue : la traduction si elle est saisie, sinon le français.</summary>
        public static string MentionFor(string mention, IReadOnlyDictionary<string, string>? mentions, string? lang)
            => lang is not null && mentions is not null && mentions.TryGetValue(lang, out var t) && !string.IsNullOrWhiteSpace(t) ? t : mention;

        /// <summary>Contrôle de saisie d'une offre ; null = valide, sinon le message exact pour l'admin.</summary>
        public static string? Validate(PromoOffer offer)
        {
            if (string.IsNullOrWhiteSpace(offer.Name)) return "Donnez un nom à l’offre.";
            if (offer.Name.Length > 120) return "Le nom de l’offre dépasse 120 caractères.";
            if (string.IsNullOrWhiteSpace(offer.Mention)) return "La mention affichée est obligatoire (ex. « Offre d’hiver »).";
            if (offer.Mention.Length > 60) return "La mention dépasse 60 caractères.";
            foreach (var (lang, text) in offer.Mentions ?? new Dictionary<string, string>())
            {
                if (!MentionLanguages.Contains(lang)) return $"Langue de mention inconnue : {lang}.";
                if (text.Length > 60) return $"La mention ({lang.ToUpperInvariant()}) dépasse 60 caractères.";
            }
            if (!DiscountKinds.All.Contains(offer.Kind)) return "Type de remise inconnu.";
            if (offer.Value <= 0) return "La remise doit être supérieure à zéro.";
            if (offer.Kind == DiscountKinds.Percent && offer.Value > MaxPercent) return $"La remise ne peut pas dépasser {MaxPercent} %.";
            if (offer.Kind == DiscountKinds.Percent && decimal.Round(offer.Value, 2) != offer.Value) return "Pourcentage : deux décimales au plus.";
            if (offer.Kind == DiscountKinds.Amount && decimal.Round(offer.Value, 2) != offer.Value) return "Montant : centimes au plus.";
            if (!OfferTargets.All.Contains(offer.Target)) return "Cible de l’offre inconnue.";
            if (offer.Target != OfferTargets.Site && offer.TargetKeys.Count == 0) return "Choisissez au moins un élément concerné par l’offre.";
            if (offer.StartsAtUtc is { } s && offer.EndsAtUtc is { } e && e <= s) return "La date de fin doit être après la date de début.";
            if (offer.ShowCountdown && offer.EndsAtUtc is null) return "Le compte à rebours demande une date de fin (pas de fausse urgence).";
            foreach (var (lang, text) in offer.BannerTexts ?? new Dictionary<string, string>())
            {
                if (!BannerLanguages.Contains(lang)) return $"Langue du bandeau inconnue : {lang}.";
                if (text.Length > MaxBannerText) return $"Le texte du bandeau ({lang.ToUpperInvariant()}) dépasse {MaxBannerText} caractères.";
            }
            return null;
        }

        /// <summary>Longueur maximale du texte du bandeau, par langue.</summary>
        public const int MaxBannerText = 140;

        /// <summary>Langues du texte du bandeau : celles du site (le français est obligatoire).</summary>
        public static readonly IReadOnlyList<string> BannerLanguages = new[] { "fr", "en", "de", "es", "it", "ar", "zh" };

        /// <summary>Texte du bandeau dans une langue, sinon le français, sinon null.</summary>
        public static string? BannerText(PromoOffer offer, string? lang)
        {
            var texts = offer.BannerTexts;
            if (texts is null) return null;
            if (lang is not null && texts.TryGetValue(lang, out var t) && !string.IsNullOrWhiteSpace(t)) return t;
            return texts.TryGetValue("fr", out var fr) && !string.IsNullOrWhiteSpace(fr) ? fr : null;
        }

        /// <summary>Offres du bandeau : actives (dates + interrupteur) et « afficher dans le bandeau » (texte automatique).</summary>
        public static IReadOnlyList<PromoOffer> BannerOffers(IEnumerable<PromoOffer> offers, DateTime nowUtc)
            => offers.Where(o => IsActive(o, nowUtc) && o.ShowInBanner).OrderBy(o => o.Id).ToList();

        /// <summary>Offre en vigueur à l'instant donné : interrupteur allumé et dans ses dates.</summary>
        public static bool IsActive(PromoOffer offer, DateTime nowUtc)
            => offer.Enabled
               && (offer.StartsAtUtc is null || offer.StartsAtUtc <= nowUtc)
               && (offer.EndsAtUtc is null || nowUtc < offer.EndsAtUtc);

        /// <summary>L'offre vise-t-elle cette ligne ?</summary>
        public static bool Targets(PromoOffer offer, PromoLine line) => offer.Target switch
        {
            OfferTargets.Site => true,
            OfferTargets.Collections => offer.TargetKeys.Contains(line.CollectionId.ToString()),
            OfferTargets.Artworks => offer.TargetKeys.Contains(line.ArtworkId.ToString()),
            OfferTargets.Supports => offer.TargetKeys.Contains(line.Support, StringComparer.Ordinal),
            OfferTargets.Sizes => offer.TargetKeys.Contains(line.Size, StringComparer.Ordinal),
            _ => false,
        };

        /// <summary>Prix après remise, arrondi au centime ; jamais sous 1 € (une remise en € plus grande que le prix ne s'applique pas).</summary>
        public static decimal? DiscountedPrice(decimal price, PromoOffer offer)
        {
            if (price <= 0) return null;
            var result = offer.Kind == DiscountKinds.Percent
                ? price * (1m - offer.Value / 100m)
                : price - offer.Value;
            result = decimal.Round(result, 2, MidpointRounding.AwayFromZero);
            return result < 1m || result >= price ? null : result;
        }

        /// <summary>Une seule offre par article : la plus avantageuse pour le client (à égalité, la plus ancienne).</summary>
        public static (PromoOffer Offer, decimal Price)? Best(IEnumerable<PromoOffer> offers, PromoLine line, decimal price, DateTime nowUtc)
        {
            (PromoOffer Offer, decimal Price)? best = null;
            foreach (var offer in offers.Where(o => IsActive(o, nowUtc) && Targets(o, line)).OrderBy(o => o.Id))
            {
                if (DiscountedPrice(price, offer) is not { } discounted) continue;
                if (best is null || discounted < best.Value.Price) best = (offer, discounted);
            }
            return best;
        }

        /// <summary>Début de la remise retenu pour les 30 jours : date de début, sinon activation de l'interrupteur.</summary>
        public static DateTime? DiscountStart(PromoOffer offer)
            => offer.StartsAtUtc is { } s && offer.ActivatedAtUtc is { } a ? (s > a ? s : a) : offer.StartsAtUtc ?? offer.ActivatedAtUtc;

        /// <summary>
        /// Prix le plus bas pratiqué pendant les 30 jours précédant la remise. L'historique ne garde que les changements :
        /// il faut un relevé AU PLUS TARD au début de la fenêtre (sinon on ne sait pas quel prix valait alors) → null.
        /// </summary>
        public static decimal? ReferencePrice(IEnumerable<PricePoint> history, DateTime discountStartUtc)
        {
            var windowStart = discountStartUtc - ReferenceWindow;
            // Strictement avant le début : le relevé posé à l'heure même du début est déjà le prix remisé.
            var points = history.Where(p => p.AtUtc < discountStartUtc).OrderBy(p => p.AtUtc).ToList();
            var before = points.LastOrDefault(p => p.AtUtc <= windowStart);
            if (before is null) return null;   // historique trop court : pas de prix barré
            var inWindow = points.Where(p => p.AtUtc > windowStart).Select(p => p.Price);
            return inWindow.Append(before.Price).Min();
        }

        /// <summary>Remise complète d'une ligne (meilleure offre + prix barré légal), ou null si aucune offre ne s'applique.</summary>
        public static AppliedDiscount? Apply(IEnumerable<PromoOffer> offers, PromoLine line, decimal price, DateTime nowUtc, IEnumerable<PricePoint> history)
        {
            if (Best(offers, line, price, nowUtc) is not { } best) return null;
            // Prix barré = prix normal du tableau (choix de l'artiste, sans la règle des 30 jours).
            decimal? reference = price > best.Price ? price : null;
            return new AppliedDiscount(best.Offer.Id, best.Offer.Mention, price, best.Price, reference,
                best.Offer.EndsAtUtc, best.Offer.ShowCountdown && best.Offer.EndsAtUtc is not null, best.Offer.Name, best.Offer.Mentions);
        }

        /// <summary>
        /// Carte d'une liste : le prix final le plus bas parmi les variantes (remisé ou non). Si cette variante n'est pas remisée,
        /// la carte garde son prix normal (null). Le prix barré est celui de CETTE variante, seulement s'il est légal.
        /// </summary>
        public static CardPromo? CardPrice(IEnumerable<(decimal Original, AppliedDiscount? Discount)> variants)
        {
            (decimal Final, AppliedDiscount? Discount)? best = null;
            foreach (var (original, discount) in variants)
            {
                if (original <= 0) continue;
                var final = discount?.Price ?? original;
                // À prix final égal, la variante remisée l'emporte (la carte montre l'offre).
                if (best is null || final < best.Value.Final || (final == best.Value.Final && discount != null && best.Value.Discount == null))
                    best = (final, discount);
            }
            return best is { Discount: { } d } b ? new CardPromo(b.Final, d.ReferencePrice, d) : null;
        }

        /// <summary>Visuel affiché sur l'accueil : celui « affiché à la place », visible et dans ses dates ; sinon null (héros normal).</summary>
        public static int? ShownVisual(IEnumerable<PromoVisual> visuals, DateTime nowUtc)
            => visuals.Where(v => v.IsShown && v.IsVisible
                                  && (v.StartsAtUtc is null || v.StartsAtUtc <= nowUtc)
                                  && (v.EndsAtUtc is null || nowUtc < v.EndsAtUtc))
                      .Select(v => (int?)v.Id).FirstOrDefault();

        // ------------------------------------------------------------------ fichiers des visuels

        public const long MaxImageBytes = 600 * 1024;          // 600 Ko
        public const long MaxVideoBytes = 4 * 1024 * 1024;     // 4 Mo
        public const int MinWidth = 600;

        /// <summary>Type réel d'un fichier par son contenu (jamais par son nom) : .jpg .png .webp .mp4 .webm, ou null.</summary>
        public static string? DetectMedia(ReadOnlySpan<byte> h)
        {
            if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return ".jpg";
            if (h.Length >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return ".png";
            if (h.Length >= 12 && h[0] == 0x52 && h[1] == 0x49 && h[2] == 0x46 && h[3] == 0x46 && h[8] == 0x57 && h[9] == 0x45 && h[10] == 0x42 && h[11] == 0x50) return ".webp";
            if (PromoMedia.IsMp4(h)) return ".mp4";   // marque ftyp vérifiée : HEIC, AVIF et MOV ne passent pas (PromoMedia.FtypRefusal)
            if (h.Length >= 4 && h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3) return ".webm";
            return null;
        }

        public static bool IsVideo(string extension) => extension is ".mp4" or ".webm";

        /// <summary>Contrôle d'un fichier envoyé : null = accepté, sinon le message exact.</summary>
        public static string? CheckMedia(string? extension, long bytes, bool expectVideo)
        {
            if (bytes <= 0) return "Aucun fichier reçu.";
            if (extension is null) return "Format non pris en charge : image JPEG, PNG ou WebP, vidéo MP4 ou WebM.";
            if (expectVideo && !IsVideo(extension)) return "Ce champ attend une vidéo MP4 ou WebM.";
            if (!expectVideo && IsVideo(extension)) return "Ce champ attend une image JPEG, PNG ou WebP.";
            if (IsVideo(extension) && bytes > MaxVideoBytes) return $"La vidéo pèse {bytes / 1024 / 1024.0:0.0} Mo : 4 Mo au plus (réduisez la durée ou la définition).";
            if (!IsVideo(extension) && bytes > MaxImageBytes) return $"L’image pèse {bytes / 1024} Ko : 600 Ko au plus (exportez-la en WebP ou en JPEG qualité 80-85).";
            return null;
        }
    }
}
