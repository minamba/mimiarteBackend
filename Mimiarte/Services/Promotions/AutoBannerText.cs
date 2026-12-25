using System.Globalization;
using Mimiarte.Domain.Promotions;
using Mimiarte.I18n;

namespace Mimiarte.Api.Services.Promotions
{
    /// <summary>
    /// Texte du bandeau construit automatiquement à partir de la réduction et de la cible, traduit dans la langue du site
    /// (« −10 % sur toute la collection Horizons », « −10 % sur le tableau « Mimia » de la collection Horizons »).
    /// Les noms de collections et les titres sont donnés déjà traduits. Même règle côté admin (promoFormat.js, aperçu).
    /// </summary>
    public static class AutoBannerText
    {
        /// <summary>« −10 % » ou « −15 € » (nombre écrit à la manière de la langue).</summary>
        public static string Discount(string kind, decimal value, string lang)
        {
            CultureInfo culture;
            try { culture = CultureInfo.GetCultureInfo(lang); } catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
            var n = value.ToString("0.##", culture);
            return kind == DiscountKinds.Percent ? $"−{n} %" : $"−{n} €";
        }

        /// <summary>
        /// Code promo affiché dans le bandeau : « −10 % sur votre première commande avec le code BIENVENU10 »,
        /// « −10 % sur tout le site avec le code HIVER », « … (première commande) avec le code … ».
        /// </summary>
        public static string BuildCode(PromoCode code, string targetText, string lang)
        {
            if (code.FirstOrderOnly && code.Scope == PromoCodeScopes.Site)
                return Texts.T(lang, "{discount} sur votre première commande avec le code {code}",
                    ("discount", Discount(code.Kind, code.Value, lang)), ("code", code.Code));
            return code.FirstOrderOnly
                ? Texts.T(lang, "{text} (première commande) avec le code {code}", ("text", targetText), ("code", code.Code))
                : Texts.T(lang, "{text} avec le code {code}", ("text", targetText), ("code", code.Code));
        }

        public static string Build(PromoOffer offer, string lang, IReadOnlyList<string> collectionNames,
            IReadOnlyList<(string Title, string? Collection)> artworks)
        {
            var d = Discount(offer.Kind, offer.Value, lang);
            string T(string key, params (string, object?)[] vars) => Texts.T(lang, key, vars);
            switch (offer.Target)
            {
                case OfferTargets.Site:
                    return T("{discount} sur tout le site", ("discount", d));
                case OfferTargets.Collections when collectionNames.Count == 1:
                    return T("{discount} sur toute la collection {collection}", ("discount", d), ("collection", collectionNames[0]));
                case OfferTargets.Collections when collectionNames.Count > 1:
                    return T("{discount} sur les collections {collections}", ("discount", d), ("collections", string.Join(", ", collectionNames)));
                case OfferTargets.Artworks when artworks.Count == 1:
                    var (title, collection) = artworks[0];
                    return string.IsNullOrWhiteSpace(collection)
                        ? T("{discount} sur le tableau « {title} »", ("discount", d), ("title", title))
                        : T("{discount} sur le tableau « {title} » de la collection {collection}", ("discount", d), ("title", title), ("collection", collection));
                case OfferTargets.Artworks when artworks.Count is > 1 and <= 3:
                    return T("{discount} sur les tableaux {titles}", ("discount", d),
                        ("titles", string.Join(", ", artworks.Select(a => $"« {a.Title} »"))));
                default:
                    return T("{discount} sur une sélection de tableaux", ("discount", d));
            }
        }
    }
}
