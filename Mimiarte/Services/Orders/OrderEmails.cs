using System.Globalization;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Orders;
using Mimiarte.I18n;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>
    /// Adresses publiques : le site (liens des e-mails, retour du paiement) et l'API (fichiers, notifications).
    /// Site : Orders:SiteUrl, sinon http://localhost:3000 en développement, sinon l'adresse publique de l'API
    /// (en production, front et API partagent la même origine).
    /// </summary>
    public class SiteUrls
    {
        public SiteUrls(IConfiguration config, IWebHostEnvironment env, IOptionsMonitor<OrderOptions> options)
        {
            Api = (config["PrintFiles:PublicBaseUrl"] ?? string.Empty).TrimEnd('/');
            var site = options.CurrentValue.SiteUrl;
            Site = !string.IsNullOrWhiteSpace(site) ? site.TrimEnd('/')
                : env.IsDevelopment() ? "http://localhost:3000"
                : Api;
        }

        public string Site { get; }
        public string Api { get; }

        /// <summary>
        /// Racine du site dans une langue : le français à la racine (https://mimiarte.com), les autres langues sous leur
        /// préfixe (https://mimiarte.com/en). Langue inconnue ou vide → français.
        /// </summary>
        public string SiteFor(string? lang)
        {
            var l = Texts.Normalize(lang);
            return l == Texts.Default ? Site : $"{Site}/{l}";
        }

        /// <summary>Page de suivi de la commande, dans la langue de la commande (/suivi/… ou /en/suivi/…).</summary>
        public string Tracking(Order o) => $"{SiteFor(o.Language)}/suivi/{o.TrackingToken}";

        /// <summary>Adresse absolue d'une image publique (/media/…).</summary>
        public string? Media(string? path)
            => string.IsNullOrWhiteSpace(path) ? null : path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : $"{Api}{path}";
    }

    /// <summary>
    /// E-mails envoyés au client (et à l'équipe) aux étapes clés d'une commande, au gabarit Mimiarte.
    /// LES E-MAILS AU CLIENT PARTENT DANS LA LANGUE DE LA COMMANDE (Order.Language) : textes par Texts.T (le français exact
    /// est la clé), montants au format de la langue (toujours en euros), liens vers la version du site dans cette langue.
    /// La notification interne à l'équipe reste en français.
    /// </summary>
    public static class OrderEmails
    {
        private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

        public const string VatNotice = "TVA non applicable, art. 293 B du CGI";

        /// <summary>Culture d'affichage (dates, montants) d'une langue du site : fr-FR, en-GB, de-DE, es-ES, it-IT, ar, zh-CN.</summary>
        public static CultureInfo Culture(string? lang) => Texts.Normalize(lang) switch
        {
            "en" => CultureInfo.GetCultureInfo("en-GB"),
            "de" => CultureInfo.GetCultureInfo("de-DE"),
            "es" => CultureInfo.GetCultureInfo("es-ES"),
            "it" => CultureInfo.GetCultureInfo("it-IT"),
            "ar" => CultureInfo.GetCultureInfo("ar"),
            "zh" => CultureInfo.GetCultureInfo("zh-CN"),
            _ => Fr,
        };

        /// <summary>Montant en français (« 189 € », « 1 234,50 € ») : format historique, inchangé.</summary>
        public static string Money(long cents, string currency = "EUR")
            => (cents / 100m).ToString(cents % 100 == 0 ? "#,##0" : "#,##0.00", Fr) + (currency == "EUR" ? " €" : $" {currency}");

        /// <summary>Montant au format d'une langue (« €189 » en anglais, « 189 € » en allemand…) ; français = format historique.</summary>
        public static string Money(long cents, string currency, string? lang)
        {
            if (Texts.Normalize(lang) == Texts.Default) return Money(cents, currency);
            var nf = (NumberFormatInfo)Culture(lang).NumberFormat.Clone();
            nf.CurrencySymbol = currency == "EUR" ? "€" : currency;
            return (cents / 100m).ToString(cents % 100 == 0 ? "C0" : "C2", nf);
        }

        /// <summary>Date au format d'une langue (« 16 décembre 2026 », « 16 December 2026 »…).</summary>
        public static string Date(DateTime date, string? lang) => date.ToString("D", Culture(lang));

        private static string L(Order o) => Texts.Normalize(o.Language);

        /// <param name="titles">Titres traduits (identifiant de l'œuvre → titre) ; à défaut, le titre français de la commande.</param>
        private static string Lines(Order o, IReadOnlyDictionary<int, string>? titles = null)
        {
            var lang = L(o);
            return string.Concat(o.Items.Select(i => EmailService.Row(
                $"{titles?.GetValueOrDefault(i.ArtworkId) ?? i.ArtworkTitle}{(i.Quantity > 1 ? $" × {i.Quantity}" : "")}",
                $"{Texts.Label(lang, i.FinishLabel)} · {i.SizeLabel}{PromoSuffix(i)}{CodeSuffix(o, i, lang)} — {Money(i.LineTotalCents, o.Currency, lang)}")));
        }

        /// <summary>Mention de l'offre appliquée (déjà dans la langue de la commande ; EmailService.Row encode) : « · Offre d’hiver ».</summary>
        public static string PromoSuffix(OrderItem i)
            => string.IsNullOrWhiteSpace(i.PromoMention) ? "" : $" · {i.PromoMention}";

        /// <summary>Remise du code promo sur une ligne, dans la langue de la commande : « · Code promo BIENVENUE10 −4,10 € ».</summary>
        public static string CodeSuffix(Order o, OrderItem i, string? lang)
            => i.CodeDiscountCents is not > 0 || string.IsNullOrWhiteSpace(o.PromoCode) ? ""
                : $" · {Texts.T(lang, "Code promo {code}", ("code", o.PromoCode))} −{Money(i.CodeDiscountCents.Value, o.Currency, lang)}";

        /// <summary>Ligne récapitulative « Code promo BIENVENUE10 : −12,50 € » (rien sans code).</summary>
        public static string CodeRow(Order o, string? lang)
            => o.PromoCodeDiscountCents is not > 0 || string.IsNullOrWhiteSpace(o.PromoCode) ? ""
                : EmailService.Row(Texts.T(lang, "Code promo {code}", ("code", o.PromoCode)), $"−{Money(o.PromoCodeDiscountCents.Value, o.Currency, lang)}");

        /// <summary>Notification interne : offre, nom interne et remise d'un exemplaire (« · Offre « Hiver » −21,80 € / ex. »).</summary>
        public static string PromoInternal(OrderItem i, string currency)
            => i.PromoOfferId is null ? ""
                : $" · Offre « {i.PromoName ?? i.PromoMention} » (n° {i.PromoOfferId}) −{Money(i.PromoDiscountCents ?? 0, currency)} / ex.";

        private static string Address(Order o)
            => string.Join(", ", new[] { o.RecipientName, o.ShippingCompany, o.AddressLine1, o.AddressLine2, $"{o.PostalCode} {o.City}", o.Country }.Where(s => !string.IsNullOrWhiteSpace(s)));

        /// <summary>Adresse de facturation sur une ligne (null si absente).</summary>
        private static string? Billing(Order o)
            => !o.HasBillingAddress ? null
                : string.Join(", ", new[] { o.BillingName, o.BillingCompany, o.BillingAddressLine1, o.BillingAddressLine2, $"{o.BillingPostalCode} {o.BillingCity}", o.BillingCountry }.Where(s => !string.IsNullOrWhiteSpace(s)));

        /// <summary>Adresse de livraison sur une ligne (comparaison avant / après une modification).</summary>
        public static string ShippingLine(Order o) => Address(o);

        // ---------- Blocs communs (e-mail d'origine et récapitulatif des e-mails modifiables) ----------

        private static string ConfirmationRows(Order o, IReadOnlyDictionary<int, string>? titles = null)
        {
            var lang = L(o);
            return EmailService.Row(Texts.T(lang, "Commande"), o.Number)
                + Lines(o, titles)
                + CodeRow(o, lang)
                + EmailService.Row(Texts.T(lang, "Livraison"), o.ShippingCents == 0 ? Texts.T(lang, "Offerte") : Money(o.ShippingCents, o.Currency, lang))
                + EmailService.Row(Texts.T(lang, "Total payé"), Money(o.TotalCents, o.Currency, lang)
                    + (o.VatFranchise ? $" ({Texts.T(lang, "TVA non applicable, art. 293 B du CGI")})" : " " + Texts.T(lang, "TTC")))
                + EmailService.Row(Texts.T(lang, "Livraison à"), Address(o))
                + EmailService.Row(Texts.T(lang, "Facturation"), Billing(o) is not { } billing || billing == Address(o) ? Texts.T(lang, "Identique à l’adresse de livraison") : billing);
        }

        private static string ShippedRows(Order o)
        {
            var lang = L(o);
            return EmailService.Row(Texts.T(lang, "Commande"), o.Number)
                + EmailService.Row(Texts.T(lang, "Transporteur"), o.Carrier ?? Texts.T(lang, "Livraison suivie"))
                + (o.TrackingNumber != null ? EmailService.Row(Texts.T(lang, "Numéro de suivi"), o.TrackingNumber) : string.Empty)
                + (o.TrackingUrl != null ? EmailService.RowLink(Texts.T(lang, "Suivre le colis"), o.TrackingUrl, Texts.T(lang, "Suivre mon colis")) : string.Empty);
        }

        private static string RefundedRows(Order o)
        {
            var lang = L(o);
            return EmailService.Row(Texts.T(lang, "Commande"), o.Number)
                + EmailService.Row(Texts.T(lang, "Montant remboursé"), Money(o.TotalCents, o.Currency, lang));
        }

        // ---------- E-mails au client (langue de la commande) ----------

        public static (string Subject, string Html) Confirmation(Order o, SiteUrls urls, IReadOnlyDictionary<int, string>? titles = null)
        {
            var lang = L(o);
            var rows = ConfirmationRows(o, titles)
                + EmailService.Row(Texts.T(lang, "Et maintenant ?"), Texts.T(lang, "Votre œuvre est imprimée et encadrée à la commande dans notre atelier européen, puis expédiée en livraison suivie. Nous vous écrivons à chaque étape."))
                + EmailService.RowLink(Texts.T(lang, "Suivre ma commande"), urls.Tracking(o), Texts.T(lang, "Voir le suivi de ma commande"));
            return (Texts.T(lang, "Merci pour votre commande {number}", ("number", o.Number)),
                EmailService.BuildHtml(Texts.T(lang, "Merci {firstName}, votre commande est confirmée.", ("firstName", o.FirstName)), rows, lang));
        }

        public static (string Subject, string Html) Shipped(Order o, SiteUrls urls)
        {
            var lang = L(o);
            var rows = ShippedRows(o)
                + EmailService.RowLink(Texts.T(lang, "Ma commande"), urls.Tracking(o), Texts.T(lang, "Voir le suivi de ma commande"));
            return (Texts.T(lang, "Votre œuvre est en route — {number}", ("number", o.Number)),
                EmailService.BuildHtml(Texts.T(lang, "Votre œuvre est en route."), rows, lang));
        }

        public static (string Subject, string Html) Delivered(Order o, SiteUrls urls)
        {
            var lang = L(o);
            var rows = EmailService.Row(Texts.T(lang, "Commande"), o.Number)
                + EmailService.Row(Texts.T(lang, "Un souci ?"), Texts.T(lang, "Une question ou un défaut à la réception ? Répondez simplement à cet e-mail : nous trouvons une solution avec vous."))
                + EmailService.RowLink(Texts.T(lang, "Ma commande"), urls.Tracking(o), Texts.T(lang, "Voir ma commande"));
            return (Texts.T(lang, "Votre œuvre est arrivée — {number}", ("number", o.Number)),
                EmailService.BuildHtml(Texts.T(lang, "Votre œuvre est arrivée. Belle découverte !"), rows, lang));
        }

        public static (string Subject, string Html) Refunded(Order o, SiteUrls urls)
        {
            var lang = L(o);
            var rows = RefundedRows(o)
                + EmailService.Row(Texts.T(lang, "Délai"), Texts.T(lang, "Le remboursement apparaît sous 5 à 10 jours selon votre banque."))
                + EmailService.RowLink(Texts.T(lang, "Ma commande"), urls.Tracking(o), Texts.T(lang, "Voir ma commande"));
            return (Texts.T(lang, "Remboursement de votre commande {number}", ("number", o.Number)),
                EmailService.BuildHtml(Texts.T(lang, "Votre commande a été remboursée."), rows, lang));
        }

        /// <summary>Informations de la commande modifiées par l'équipe (coordonnées, adresses).</summary>
        public static (string Subject, string Html) Updated(Order o, SiteUrls urls)
        {
            var lang = L(o);
            var rows = EmailService.Row(Texts.T(lang, "Commande"), o.Number)
                + EmailService.Row(Texts.T(lang, "Vos coordonnées"), string.Join(" · ", new[] { o.FullName, o.Email, o.Phone }.Where(s => !string.IsNullOrWhiteSpace(s))))
                + EmailService.Row(Texts.T(lang, "Livraison à"), Address(o))
                + EmailService.Row(Texts.T(lang, "Facturation"), Billing(o) is not { } billing || billing == Address(o) ? Texts.T(lang, "Identique à l’adresse de livraison") : billing)
                + EmailService.Row(Texts.T(lang, "Une erreur ?"), Texts.T(lang, "Si ces informations ne sont pas correctes, répondez simplement à cet e-mail."))
                + EmailService.RowLink(Texts.T(lang, "Ma commande"), urls.Tracking(o), Texts.T(lang, "Voir le suivi de ma commande"));
            return (Texts.T(lang, "Votre commande {number} a été modifiée", ("number", o.Number)),
                EmailService.BuildHtml(Texts.T(lang, "Les informations de votre commande ont été mises à jour."), rows, lang));
        }

        /// <summary>Commande annulée sans remboursement (non payée, ou remboursement géré à part). Motif repris tel quel.</summary>
        public static (string Subject, string Html) Cancelled(Order o, SiteUrls urls, string? reason)
        {
            var lang = L(o);
            var rows = EmailService.Row(Texts.T(lang, "Commande"), o.Number)
                + (reason != null ? EmailService.Row(Texts.T(lang, "Motif"), System.Net.WebUtility.HtmlEncode(reason)) : string.Empty)
                + EmailService.Row(Texts.T(lang, "Paiement"), o.PaidAt == null
                    ? Texts.T(lang, "Aucun montant n’a été débité.")
                    : Texts.T(lang, "Pour toute question sur votre paiement, répondez simplement à cet e-mail."))
                + EmailService.RowLink(Texts.T(lang, "Ma commande"), urls.Tracking(o), Texts.T(lang, "Voir ma commande"));
            return (Texts.T(lang, "Votre commande {number} a été annulée", ("number", o.Number)),
                EmailService.BuildHtml(Texts.T(lang, "Votre commande a été annulée."), rows, lang));
        }

        /// <summary>
        /// LE RÉCAPITULATIF AJOUTÉ SOUS LE TEXTE MODIFIABLE d'un e-mail de commande (Admin › E-mails › Automatique,
        /// catégorie « Commandes ») : les mêmes lignes que l'e-mail d'origine, hors phrases et liens repris dans le texte.
        /// La mention « TVA non applicable, art. 293 B du CGI » y reste toujours, quel que soit le texte saisi.
        /// Les modèles de l'admin ne servent qu'aux commandes en français (voir OrderEmailTemplates.TrySendAsync).
        /// </summary>
        public static string Recap(Order o, string code)
        {
            var rows = code switch
            {
                Mimiarte.Domain.Emails.OrderEmailCodes.Confirmation => ConfirmationRows(o),
                Mimiarte.Domain.Emails.OrderEmailCodes.Shipped => ShippedRows(o),
                Mimiarte.Domain.Emails.OrderEmailCodes.Refunded => RefundedRows(o),
                _ => EmailService.Row(Texts.T(L(o), "Commande"), o.Number),
            };
            return "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" "
                + "style=\"margin:10px 0 0 0;border-top:1px solid #E6E0D2;font-family:Arial,Helvetica,sans-serif;font-size:14px;line-height:1.6;color:#202421;\">"
                + rows + "</table>";
        }

        /// <summary>Notification interne à l'équipe (EmailSettings:RecipientEmail) : toujours en français.</summary>
        public static (string Subject, string Html) NewOrderInternal(Order o, SiteUrls urls)
        {
            var rows = EmailService.Row("Client", $"{o.FullName} — {o.Email}")
                + string.Concat(o.Items.Select(i => EmailService.Row(
                    $"{i.ArtworkTitle}{(i.Quantity > 1 ? $" × {i.Quantity}" : "")}",
                    $"{i.FinishLabel} · {i.SizeLabel}{PromoInternal(i, o.Currency)}{CodeSuffix(o, i, "fr")} — {Money(i.LineTotalCents, o.Currency)}")))
                + CodeRow(o, "fr")
                + EmailService.Row("Total", Money(o.TotalCents, o.Currency))
                + EmailService.Row("Paiement", o.PaymentMode == PaymentModes.Test ? "Paiement de TEST (simulé)" : "Stripe")
                + EmailService.RowLink("Admin", $"{urls.Site}/admin/orders/{o.Id}", "Ouvrir la commande");
            return ($"Nouvelle commande {o.Number} ({Money(o.TotalCents, o.Currency)})", EmailService.BuildHtml($"Nouvelle commande {o.Number}", rows));
        }
    }
}
