using System.Globalization;

namespace Mimiarte.Domain.Emails
{
    /// <summary>
    /// LES DÉCLENCHEURS DES COURRIELS AUTOMATIQUES — les événements métier d'une galerie d'art, à la place de ceux d'une école
    /// (School IA : essai, 1re séance, paiement refusé, parrainage). Le CODE, et non le libellé, est ce que le moteur cherche.
    /// </summary>
    public static class EmailTriggers
    {
        public const string Signup = "inscription";
        public const string OrderPaid = "commande_payee";
        public const string OrderShipped = "commande_expediee";
        public const string OrderDelivered = "commande_livree";
        public const string OrderCancelled = "commande_annulee";
        public const string OrderRefunded = "commande_remboursee";
        public const string PaymentAbandoned = "paiement_abandonne";
        public const string FirstOrder = "premiere_commande";
        public const string Inactive = "inactivite";
        /// <summary>School IA « par cible » : à une fréquence (jour, semaine, mois), aux groupes de clients choisis.</summary>
        public const string Scheduled = "programme";

        private static readonly EmailVariableInfo FirstName = new("prenom", "Le prénom du client (vide s’il n’est pas renseigné)");
        private static readonly EmailVariableInfo LastName = new("nom", "Le nom du client");
        private static readonly EmailVariableInfo Shop = new("lien_galerie", "Le lien vers la galerie (mimiarte.com)");
        private static readonly EmailVariableInfo Account = new("lien_compte", "Le lien vers son compte client");
        private static readonly EmailVariableInfo Contact = new("adresse_contact", "L’adresse de contact de la galerie, cliquable");
        private static readonly EmailVariableInfo OrderNumber = new("numero_commande", "Le numéro de la commande (MA-2026-0001)");
        private static readonly EmailVariableInfo Artwork = new("oeuvre", "Le titre de l’œuvre commandée (la première de la commande)");
        private static readonly EmailVariableInfo ArtworkLink = new("lien_oeuvre", "Le lien vers la page de cette œuvre — en bouton : [[Revoir l’œuvre]]({{lien_oeuvre}})");
        private static readonly EmailVariableInfo Total = new("montant_total", "Le montant total de la commande (« 189 € »)");
        private static readonly EmailVariableInfo TrackingLink = new("lien_suivi", "Le lien de suivi de la commande, sans connexion — en bouton : [[Suivre ma commande]]({{lien_suivi}})");
        private static readonly EmailVariableInfo ReviewLink = new("lien_avis", "Le lien vers la page « Donner votre avis » de la commande, sans connexion — en bouton : [[Donner mon avis]]({{lien_avis}})");
        private static readonly EmailVariableInfo Carrier = new("transporteur", "Le transporteur du colis");
        private static readonly EmailVariableInfo TrackingNumber = new("numero_suivi", "Le numéro de suivi du colis");
        private static readonly EmailVariableInfo ParcelLink = new("lien_colis", "Le lien de suivi du transporteur — en bouton : [[Suivre mon colis]]({{lien_colis}})");
        /// <summary>Seulement dans un courriel COMMERCIAL : un courriel de service n'en porte jamais.</summary>
        public static readonly EmailVariableInfo Unsubscribe = new("lien_desinscription", "Le lien de désinscription — seulement dans un courriel commercial (le pied le porte déjà)");

        private static IReadOnlyList<EmailVariableInfo> Customer => new[] { FirstName, LastName, Shop, Account, Contact };
        private static IReadOnlyList<EmailVariableInfo> Order => new[] { FirstName, LastName, OrderNumber, Artwork, ArtworkLink, Total, TrackingLink, Shop, Contact };

        public static readonly IReadOnlyList<EmailTriggerInfo> All = new[]
        {
            new EmailTriggerInfo(Signup, "Création du compte", "après la création du compte", null, false, Customer),
            new EmailTriggerInfo(OrderPaid, "Commande payée", "après le paiement de la commande", null, true, Order),
            new EmailTriggerInfo(OrderShipped, "Commande expédiée", "après l’expédition", null, true, Order.Concat(new[] { Carrier, TrackingNumber, ParcelLink }).ToArray()),
            new EmailTriggerInfo(OrderDelivered, "Commande livrée", "après la livraison", null, true, Order.Append(ReviewLink).ToArray()),
            new EmailTriggerInfo(OrderCancelled, "Commande annulée", "après l’annulation", null, true, Order),
            new EmailTriggerInfo(OrderRefunded, "Commande remboursée", "après le remboursement", null, true, Order),
            new EmailTriggerInfo(PaymentAbandoned, "Paiement commencé, non finalisé", "après une commande restée sans paiement", null, true, Order),
            new EmailTriggerInfo(FirstOrder, "Première commande (anniversaire)", "après la première commande payée", EmailPurposes.Commercial, false, Customer),
            new EmailTriggerInfo(Inactive, "Client inactif", "après la dernière visite", EmailPurposes.Commercial, false, Customer),
            new EmailTriggerInfo(Scheduled, "Envoi programmé", "à date fixe", null, false, Customer),
        };

        public static EmailTriggerInfo? Find(string? code) => All.FirstOrDefault(t => t.Code == code);

        public static bool IsKnown(string? code) => Find(code) != null;

        /// <summary>Les variables d'un courriel, lien de désinscription compris s'il est commercial.</summary>
        public static IReadOnlyList<EmailVariableInfo> VariablesFor(string? trigger, string? purpose, IReadOnlyList<EmailVariableInfo>? system = null)
        {
            var list = (system ?? Find(trigger)?.Variables ?? Customer).ToList();
            if (purpose == EmailPurposes.Commercial) list.Add(Unsubscribe);
            return list;
        }
    }

    /// <summary>
    /// LES E-MAILS DE COMMANDE, DÉSORMAIS MODIFIABLES (School IA a fait de même pour « Paiement refusé », « Parrainage
    /// récompensé », « Bienvenue » : des e-mails de service codés en dur devenus des courriels automatiques « sur
    /// événement », avec un interrupteur et sans programmation). Ils partent quand la commande change d'étape.
    ///
    /// UN E-MAIL DE COMMANDE NE PEUT PAS ÊTRE COUPÉ : c'est la confirmation du contrat et le suivi de la livraison. Éteint,
    /// c'est le texte d'origine (codé) qui part ; allumé, le texte modifié ici. Le récapitulatif (œuvres, total avec
    /// « TVA non applicable, art. 293 B du CGI », adresses, colis) est toujours ajouté par le serveur sous le texte.
    /// </summary>
    public static class OrderEmailCodes
    {
        public const string Confirmation = "COMMANDE_CONFIRMATION";
        public const string Shipped = "COMMANDE_EXPEDITION";
        public const string Delivered = "COMMANDE_LIVRAISON";
        public const string Refunded = "COMMANDE_REMBOURSEMENT";

        public static readonly string[] All = { Confirmation, Shipped, Delivered, Refunded };

        public static bool IsOrderEmail(string? code) => code != null && All.Contains(code);

        public static IReadOnlyList<EmailVariableInfo> Variables(string code)
        {
            var list = new List<EmailVariableInfo>
            {
                new("prenom", "Le prénom du client"),
                new("nom", "Le nom du client"),
                new("numero_commande", "Le numéro de la commande"),
                new("montant_total", "Le montant total payé"),
                new("lien_suivi", "Le lien de suivi de la commande — en bouton : [[Voir le suivi de ma commande]]({{lien_suivi}})"),
            };
            if (code == Shipped)
            {
                list.Add(new("transporteur", "Le transporteur du colis"));
                list.Add(new("numero_suivi", "Le numéro de suivi du colis"));
                list.Add(new("lien_colis", "Le lien du transporteur — en bouton : [[Suivre mon colis]]({{lien_colis}}) (masqué s’il n’y en a pas)"));
            }
            if (code == Refunded) list.Add(new("montant_rembourse", "Le montant remboursé"));
            return list;
        }

        /// <summary>Ce que le serveur ajoute toujours sous le texte (dit dans l'écran).</summary>
        public static string RecapDescription(string code) => code switch
        {
            Confirmation => "Sous votre texte, le serveur ajoute toujours le récapitulatif : numéro, œuvres (finition, format, prix), livraison, total payé avec « TVA non applicable, art. 293 B du CGI », adresses de livraison et de facturation.",
            Shipped => "Sous votre texte, le serveur ajoute toujours : numéro de commande, transporteur, numéro et lien de suivi du colis.",
            Refunded => "Sous votre texte, le serveur ajoute toujours : numéro de commande et montant remboursé.",
            _ => "Sous votre texte, le serveur ajoute toujours le numéro de la commande.",
        };

        public static string EventLabel(string code) => code switch
        {
            Confirmation => "Dès que le paiement est validé",
            Shipped => "Dès que la commande est expédiée",
            Delivered => "Dès que la commande est livrée",
            _ => "Dès que la commande est remboursée",
        };
    }

    /// <summary>
    /// LES RÈGLES DES COURRIELS AUTOMATIQUES, SANS BASE (testées) : validation de la programmation, qui peut recevoir,
    /// clé anti-doublon, phrase de résumé.
    /// </summary>
    public static class EmailAutomationRules
    {
        /// <summary>Au-delà, un délai n'a plus de sens (et protège d'une faute de frappe : « 3650 jours »).</summary>
        public static readonly TimeSpan MaxDelay = TimeSpan.FromDays(400);

        public const string ServiceWithUnsubscribe =
            "Ce courriel contient {{lien_desinscription}} : c’est une offre. Choisissez la nature « Commercial » (seuls les clients inscrits aux offres le recevront), ou retirez cette variable.";

        /// <summary>
        /// La programmation demandée, nettoyée — ou la raison du refus. <paramref name="system"/> : un e-mail de commande
        /// (seul l'interrupteur compte). <paramref name="subject"/>/<paramref name="body"/> : le contenu actuel, vérifié
        /// avant d'allumer.
        /// </summary>
        /// <param name="fullHtml">Le contenu (<paramref name="body"/>) est un HTML complet : un courriel commercial allumé
        /// doit alors y porter {{lien_desinscription}} (<see cref="EmailFullHtmlRules"/>).</param>
        public static (EmailAutomationSettings? Settings, string? Error) Validate(
            EmailAutomationInput input, bool system, string? subject, string? title, string? body, EmailAutomationSettings? current = null,
            bool fullHtml = false)
        {
            var s = new EmailAutomationSettings
            {
                Active = input.Active,
                ActivatedAt = current?.ActivatedAt,
                LastOccurrence = current?.LastOccurrence,
                LastRunAt = current?.LastRunAt,
                LastResult = current?.LastResult,
            };

            if (input.Active && (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(body)))
                return (null, "Écrivez l’objet et le message avant d’activer ce courriel.");

            if (system)
            {
                s.Purpose = EmailPurposes.Service;
                s.Trigger = null;
                if (EmailMarkupRules.ContainsUnsubscribe(subject, title, body)) return (null, ServiceWithUnsubscribe);
                return (s, null);
            }

            var trigger = EmailTriggers.Find(input.Trigger);
            if (trigger == null) return (null, "Choisissez quand ce courriel part.");
            s.Trigger = trigger.Code;

            var purpose = trigger.ForcedPurpose ?? input.Purpose;
            if (!EmailPurposes.IsKnown(purpose)) return (null, "Choisissez la nature du courriel : service ou commercial.");
            s.Purpose = purpose!;
            if (s.Purpose == EmailPurposes.Service && EmailMarkupRules.ContainsUnsubscribe(subject, title, body))
                return (null, ServiceWithUnsubscribe);
            // HTML COMPLET : le pied du gabarit n'existe pas, le lien de désinscription doit être DANS la maquette.
            if (input.Active && EmailFullHtmlRules.SendProblem(fullHtml, body, s.Purpose == EmailPurposes.Commercial) is { } htmlProblem)
                return (null, htmlProblem);

            TimeOnly? hour = null;
            if (!string.IsNullOrWhiteSpace(input.SendHour))
            {
                if (!TimeOnly.TryParseExact(input.SendHour.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var h))
                    return (null, "L’heure doit s’écrire HH:mm.");
                hour = h;
            }

            if (trigger.Code == EmailTriggers.Scheduled)
            {
                if (!EmailFrequencies.IsKnown(input.Frequency)) return (null, "Choisissez une fréquence : chaque jour, chaque semaine ou chaque mois.");
                if (hour == null) return (null, "Choisissez l’heure de l’envoi.");
                s.Frequency = input.Frequency;
                s.SendHour = hour;
                s.WeekDay = input.Frequency == EmailFrequencies.Weekly ? input.WeekDay : null;
                s.MonthDay = input.Frequency == EmailFrequencies.Monthly ? input.MonthDay : null;
                if (!EmailAutomationSchedule.IsComplete(s)) return (null, "Choisissez le jour de l’envoi.");
                var segments = EmailSegments.Clean(input.Segments);
                s.Segments = segments.Count == 0 ? null : string.Join(',', segments);
                s.DelayValue = 0;
                s.DelayUnit = EmailDelayUnits.Days;
                return (s, null);
            }

            if (input.DelayValue < 0) return (null, "Le délai ne peut pas être négatif.");
            if (!EmailDelayUnits.IsKnown(input.DelayUnit)) return (null, "Choisissez l’unité du délai : minutes, heures ou jours.");
            if (EmailDelayUnits.ToSpan(input.DelayValue, input.DelayUnit) > MaxDelay) return (null, "Le délai ne peut pas dépasser 400 jours.");
            s.DelayValue = input.DelayValue;
            s.DelayUnit = input.DelayUnit!;
            s.SendHour = hour;
            return (s, null);
        }

        /// <summary>
        /// PEUT-IL LE RECEVOIR ? Null si oui, sinon la raison (jamais affichée au client). Les adresses bannies sont écartées
        /// plus loin, au moment d'envoyer (IMailer), et ne reçoivent jamais rien.
        /// - Commercial : seulement un client AVEC COMPTE, adresse CONFIRMÉE, INSCRIT AUX OFFRES.
        /// - Service lié au compte (création du compte, inactivité…) : adresse confirmée (une adresse jamais confirmée peut
        ///   être une faute de frappe : écrire à quelqu'un d'autre que le client).
        /// - Service lié à une commande : l'adresse saisie pour la commande (un invité sans compte reçoit son suivi).
        /// </summary>
        public static string? Refusal(EmailAutomationCandidate c, string purpose, bool orderBased)
        {
            if (!EmailAudienceRules.IsValidAddress(c.Email)) return "adresse invalide";
            if (purpose == EmailPurposes.Commercial)
            {
                if (!c.HasAccount || c.CustomerId == null) return "pas de compte client";
                if (!c.EmailConfirmed) return "adresse non confirmée";
                if (!c.OffersEmail) return "pas inscrit aux offres";
                return null;
            }
            if (!orderBased && !c.EmailConfirmed) return "adresse non confirmée";
            return null;
        }

        /// <summary>La clé anti-doublon d'un envoi programmé : une fois par occurrence et par adresse.</summary>
        public static string ScheduledKey(DateTime occurrenceUtc, string email) =>
            $"envoi:{occurrenceUtc:yyyyMMddHHmm}:{email.Trim().ToLowerInvariant()}";

        /// <summary>« 7 jours après la livraison, à 10:00 (heure de Paris) » — ce que la liste et l'écran affichent.</summary>
        public static string Summary(EmailAutomationSettings s, string? code = null)
        {
            if (OrderEmailCodes.IsOrderEmail(code))
                return s.Active ? $"{OrderEmailCodes.EventLabel(code!)} — texte modifié" : $"{OrderEmailCodes.EventLabel(code!)} — texte d’origine";
            var trigger = EmailTriggers.Find(s.Trigger);
            if (trigger == null) return "Programmation à définir";
            if (trigger.Code == EmailTriggers.Scheduled) return EmailAutomationSchedule.Describe(s);
            var hour = s.SendHour is { } h ? $", à {h.ToString("HH:mm", CultureInfo.InvariantCulture)} (heure de Paris)" : string.Empty;
            if (s.DelayValue == 0 && s.SendHour == null) return $"Juste {trigger.EventPhrase}";
            if (s.DelayValue == 0) return $"Au premier créneau {trigger.EventPhrase}{hour}";
            return $"{EmailDelayUnits.Label(s.DelayValue, s.DelayUnit)} {trigger.EventPhrase}{hour}";
        }
    }

    /// <summary>Le repérage de {{lien_desinscription}} (la marque d'une offre), sans dépendre du module de mise en page.</summary>
    public static class EmailMarkupRules
    {
        private static readonly System.Text.RegularExpressions.Regex Unsubscribe =
            new(@"\{\{\s*lien_?desinscription\s*\}\}", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

        public static bool ContainsUnsubscribe(params string?[] texts) =>
            texts.Any(t => !string.IsNullOrEmpty(t) && Unsubscribe.IsMatch(t));
    }
}
