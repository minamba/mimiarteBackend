using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Emails;

namespace Mimiarte.Api.Services.Emails
{
    /// <summary>
    /// LES E-MAILS DE COMMANDE MODIFIABLES (School IA : « Paiement refusé », « Bienvenue »… devenus des courriels automatiques
    /// à interrupteur). Allumé dans Admin › E-mails › Automatique › Commandes, le texte saisi part, avec le récapitulatif de
    /// la commande ajouté dessous ; éteint (par défaut), c'est l'e-mail d'origine, inchangé.
    /// </summary>
    public interface IOrderEmailTemplates
    {
        /// <summary>
        /// LANGUE : les modèles de l'admin sont rédigés en français par l'équipe. Ils ne s'appliquent donc qu'aux commandes
        /// EN FRANÇAIS (Order.Language = « fr ») ; pour une commande dans une autre langue, rien ne part ici (Used = faux)
        /// et l'appelant envoie l'e-mail par défaut traduit dans la langue de la commande (OrderEmails).
        /// Envoie la version modifiée si elle est allumée. Used = faux : rien n'est parti, l'appelant envoie l'e-mail
        /// d'origine. Used = vrai : la version modifiée a été tentée ; Error dit pourquoi elle n'est pas partie.
        /// </summary>
        Task<(bool Used, string? Error)> TrySendAsync(Order order, string code, CancellationToken ct = default);
    }

    public class OrderEmailTemplates : IOrderEmailTemplates
    {
        private readonly IEmailAutomationRepository _repo;
        private readonly IEmailRepository _emails;
        private readonly IEmailComposer _composer;
        private readonly IMailer _mailer;
        private readonly SiteUrls _urls;
        private readonly EmailOptions _options;
        private readonly ILogger<OrderEmailTemplates> _logger;

        public OrderEmailTemplates(IEmailAutomationRepository repo, IEmailRepository emails, IEmailComposer composer, IMailer mailer,
            SiteUrls urls, IOptions<EmailOptions> options, ILogger<OrderEmailTemplates> logger)
        {
            _repo = repo;
            _emails = emails;
            _composer = composer;
            _mailer = mailer;
            _urls = urls;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<(bool Used, string? Error)> TrySendAsync(Order order, string code, CancellationToken ct = default)
        {
            // Modèle rédigé en français : commande dans une autre langue → e-mail par défaut traduit (OrderEmails).
            if (Mimiarte.I18n.Texts.Normalize(order.Language) != Mimiarte.I18n.Texts.Default) return (false, null);

            EmailTemplate? t;
            try
            {
                t = await _repo.GetByCodeAsync(code, ct);
            }
            catch (Exception ex)
            {
                // La base des modèles illisible ne prive pas le client de son e-mail : l'e-mail d'origine part.
                _logger.LogWarning(ex, "Modèle {Code} illisible : e-mail d'origine.", code);
                return (false, null);
            }
            if (t?.Automation is not { Active: true } || string.IsNullOrWhiteSpace(t.Subject) || string.IsNullOrWhiteSpace(t.Body)) return (false, null);

            var (email, attachments) = Compose(t, await _emails.GetPiecesAsync(t.Id, ct), order, code, _composer, _urls.Site);
            var mail = new OutgoingEmail(order.Email, EmailAudienceRules.DisplayName(order.FirstName, order.LastName), email)
            {
                ReplyTo = string.IsNullOrWhiteSpace(_options.ReplyTo) ? null : _options.ReplyTo,
                Attachments = attachments,
            };
            var (outcome, error) = await _mailer.SendAsync(mail, new MailLog(EmailKinds.Order, order.CustomerId, $"Automatique · {t.Name}", t.Id), ct);
            return (true, outcome == MailOutcome.Sent ? null : error ?? "E-mail non envoyé.");
        }

        /// <summary>Le texte modifiable + le récapitulatif, dans le gabarit (aussi pour l'aperçu de l'admin).</summary>
        public static (ComposedEmail Email, IReadOnlyList<MailAttachment> Attachments) Compose(EmailTemplate t, IReadOnlyList<EmailPiece> pieces,
            Order o, string code, IEmailComposer composer, string site)
        {
            var noName = string.IsNullOrWhiteSpace(o.FirstName);
            string Clean(string? text) => noName ? EmailAutomationVariables.WithoutFirstName(text) : text ?? string.Empty;
            var draft = new MessageDraft(Clean(t.Subject), string.IsNullOrWhiteSpace(t.Title) ? null : Clean(t.Title), Clean(t.Body), pieces);
            return composer.ComposeDraft(draft, new MessageContext(false, null, o.FirstName, o.LastName, null,
                Variables(o, site), EmailLayout.TransactionalFooter($"Vous recevez ce message au sujet de votre commande {o.Number} sur mimiarte.com."),
                OrderEmails.Recap(o, code)));
        }

        public static Dictionary<string, EmailVariable> Variables(Order o, string site)
        {
            site = site.TrimEnd('/');
            return new Dictionary<string, EmailVariable>
            {
                ["numero_commande"] = new(o.Number),
                ["montant_total"] = new(OrderEmails.Money(o.TotalCents, o.Currency)),
                ["montant_rembourse"] = new(OrderEmails.Money(o.TotalCents, o.Currency)),
                ["lien_suivi"] = new("suivre ma commande", $"{site}/suivi/{o.TrackingToken}"),
                ["transporteur"] = new(o.Carrier ?? "Livraison suivie"),
                ["numero_suivi"] = new(o.TrackingNumber ?? string.Empty),
                ["lien_colis"] = EmailLayout.IsSafeUrl(o.TrackingUrl) ? new("suivre mon colis", o.TrackingUrl) : new(string.Empty),
            };
        }

        /// <summary>Une commande fictive pour l'aperçu et le test de l'admin (jamais enregistrée).</summary>
        public static Order SampleOrder(string? firstName, string? lastName, string email) => new()
        {
            Id = 0,
            Number = "MA-2026-0042",
            Email = email,
            FirstName = string.IsNullOrWhiteSpace(firstName) ? "Camille" : firstName!,
            LastName = string.IsNullOrWhiteSpace(lastName) ? "Martin" : lastName!,
            AddressLine1 = "12 rue des Arts",
            PostalCode = "75004",
            City = "Paris",
            Country = "FR",
            SubtotalCents = 18900,
            ShippingCents = 0,
            TotalCents = 18900,
            Currency = "EUR",
            VatFranchise = true,
            TrackingToken = "exemple",
            Carrier = "Colissimo",
            TrackingNumber = "6A12345678901",
            TrackingUrl = "https://www.laposte.fr/outils/suivre-vos-envois",
            Items = new List<OrderItem>
            {
                new() { ArtworkTitle = "Lumière d’automne", ArtworkSlug = "lumiere-d-automne", FinishLabel = "Toile encadrée", SizeLabel = "50 × 70 cm", Quantity = 1, UnitPriceCents = 18900 },
            },
        };
    }
}
