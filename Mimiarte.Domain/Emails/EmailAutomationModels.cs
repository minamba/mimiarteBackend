namespace Mimiarte.Domain.Emails
{
    /// <summary>
    /// Les deux natures d'un modèle (School IA, NatureModeleMail) : une DIFFUSION qu'on envoie d'un clic, ou un COURRIEL
    /// AUTOMATIQUE que le planificateur envoie seul. Une seule table pour les deux : ils se composent exactement de la même
    /// façon (objet, titre, message, images, documents) et s'éditent dans le même formulaire ; seules les colonnes de
    /// programmation restent vides pour une diffusion.
    /// </summary>
    public static class EmailTemplateNatures
    {
        public const string Diffusion = "diffusion";
        public const string Automatic = "automatique";

        public static bool IsKnown(string? nature) => nature is Diffusion or Automatic;

        /// <summary>Nature lue dans une requête : inconnue ou absente = diffusion.</summary>
        public static string Normalize(string? nature) => nature?.Trim().ToLowerInvariant() == Automatic ? Automatic : Diffusion;
    }

    /// <summary>
    /// LA NATURE LÉGALE D'UN COURRIEL AUTOMATIQUE (règle Mimiarte, art. L34-5 CPCE / RGPD) :
    /// - COMMERCIAL (offres, relances marketing, fidélité, nouvelle collection) : ne part QU'AUX clients inscrits aux offres
    ///   (customers.offers_email), avec le lien de désinscription en pied et l'en-tête List-Unsubscribe ;
    /// - SERVICE (lié à une commande ou au compte : suivi, demande d'avis sur une commande livrée, relance d'un paiement
    ///   commencé) : part à tous, mais ne porte AUCUN contenu promotionnel ni lien de désinscription.
    /// </summary>
    public static class EmailPurposes
    {
        public const string Service = "service";
        public const string Commercial = "commercial";

        public static bool IsKnown(string? purpose) => purpose is Service or Commercial;

        public static string Label(string? purpose) => purpose == Commercial ? "Commercial" : "Service";
    }

    /// <summary>L'unité du délai « X … après l'événement ».</summary>
    public static class EmailDelayUnits
    {
        public const string Minutes = "minutes";
        public const string Hours = "heures";
        public const string Days = "jours";

        public static bool IsKnown(string? unit) => unit is Minutes or Hours or Days;

        public static TimeSpan ToSpan(int value, string? unit) => unit switch
        {
            Minutes => TimeSpan.FromMinutes(value),
            Hours => TimeSpan.FromHours(value),
            _ => TimeSpan.FromDays(value),
        };

        public static string Label(int value, string? unit) => unit switch
        {
            Minutes => value <= 1 ? $"{value} minute" : $"{value} minutes",
            Hours => value <= 1 ? $"{value} heure" : $"{value} heures",
            _ => value <= 1 ? $"{value} jour" : $"{value} jours",
        };
    }

    /// <summary>La cadence d'un envoi programmé (School IA, FrequenceEnvoi).</summary>
    public static class EmailFrequencies
    {
        public const string Daily = "jour";
        public const string Weekly = "semaine";
        public const string Monthly = "mois";

        public static bool IsKnown(string? f) => f is Daily or Weekly or Monthly;
    }

    /// <summary>Le sort d'un envoi automatique au journal (School IA, StatutEnvoiAutomatique).</summary>
    public static class EmailAutomationSendStatuses
    {
        /// <summary>Ligne posée AVANT l'envoi : la garde contre le double envoi.</summary>
        public const string Reserved = "reserve";
        public const string Sent = "envoye";
        public const string Failed = "echec";
        /// <summary>Adresse bannie au moment d'envoyer : rien n'est parti, et rien ne repartira.</summary>
        public const string Blocked = "ecarte";
    }

    /// <summary>Une variable proposée dans l'écran : clé et description.</summary>
    public sealed record EmailVariableInfo(string Key, string Label);

    /// <summary>
    /// Un DÉCLENCHEUR de courriel automatique : l'événement métier de la galerie (création du compte, commande payée,
    /// livrée…) et la phrase qui le dit dans l'écran (« 7 jours après la livraison »). <see cref="ForcedPurpose"/> : la
    /// nature imposée (un client inactif ne peut recevoir qu'une relance commerciale, donc seulement s'il a consenti).
    /// </summary>
    public sealed record EmailTriggerInfo(
        string Code,
        string Label,
        string EventPhrase,
        string? ForcedPurpose,
        bool OrderBased,
        IReadOnlyList<EmailVariableInfo> Variables);

    /// <summary>
    /// La programmation d'un courriel automatique (School IA, colonnes de planification de ModeleMail) : QUAND il part
    /// (déclencheur + délai + heure, ou fréquence), À QUI (nature, groupes), et son état (actif, dernier résultat).
    /// </summary>
    public class EmailAutomationSettings
    {
        public string Purpose { get; set; } = EmailPurposes.Service;
        /// <summary>Code du déclencheur (<see cref="EmailTriggers"/>) ; null pour un e-mail de commande du système.</summary>
        public string? Trigger { get; set; }
        public int DelayValue { get; set; }
        public string DelayUnit { get; set; } = EmailDelayUnits.Days;
        /// <summary>Heure d'envoi, à l'horloge de Paris ; null : dès que le délai est écoulé.</summary>
        public TimeOnly? SendHour { get; set; }
        /// <summary>Envoi programmé : jour, semaine ou mois.</summary>
        public string? Frequency { get; set; }
        /// <summary>1 = lundi … 7 = dimanche.</summary>
        public int? WeekDay { get; set; }
        /// <summary>1 à 31 ; un mois plus court prend son dernier jour.</summary>
        public int? MonthDay { get; set; }
        /// <summary>Envoi programmé : groupes de clients (codes <see cref="EmailSegments"/>, séparés par des virgules ; vide = tous).</summary>
        public string? Segments { get; set; }
        public bool Active { get; set; }
        /// <summary>Allumé le : rien de ce qui était dû AVANT n'est rattrapé (pas d'envoi rétroactif à toute la base).</summary>
        public DateTime? ActivatedAt { get; set; }
        /// <summary>Envoi programmé : l'occurrence la plus récente déjà prise en charge (garde contre le double envoi).</summary>
        public DateTime? LastOccurrence { get; set; }
        public DateTime? LastRunAt { get; set; }
        /// <summary>« 12 envoyé(s), 0 échec(s) », « Envoi manqué »… pour l'écran.</summary>
        public string? LastResult { get; set; }
    }

    /// <summary>Ce que l'admin règle dans « La programmation » (School IA, PlanificationRequest).</summary>
    public record EmailAutomationInput(
        bool Active,
        string? Purpose,
        string? Trigger,
        int DelayValue,
        string? DelayUnit,
        string? SendHour,
        string? Frequency,
        int? WeekDay,
        int? MonthDay,
        IReadOnlyList<string>? Segments);

    /// <summary>
    /// Un destinataire possible d'un courriel automatique sur événement, avec ce qu'il faut pour remplir les variables.
    /// <see cref="Key"/> dit ce qui ne doit arriver qu'une fois (« commande:12 », « client:7 ») : l'index unique du journal
    /// refuse la seconde ligne.
    /// </summary>
    public sealed record EmailAutomationCandidate(
        string Key,
        int? CustomerId,
        string Email,
        string? FirstName,
        string? LastName,
        bool HasAccount,
        bool EmailConfirmed,
        bool OffersEmail,
        DateTime EventAtUtc,
        int? OrderId = null,
        string? OrderNumber = null,
        string? TrackingToken = null,
        string? ArtworkTitle = null,
        string? ArtworkSlug = null,
        long? TotalCents = null,
        string? Currency = null,
        string? Carrier = null,
        string? TrackingNumber = null,
        string? TrackingUrl = null);

    /// <summary>Les chiffres d'un courriel automatique, lus dans son journal.</summary>
    public sealed record EmailAutomationStats(int SentTotal, int Sent30Days, int FailedTotal, DateTime? LastSentAt);
}
