using Mimiarte.Domain.Emails;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>
    /// Les courriels automatiques : leur programmation, les destinataires de chaque déclencheur, et LE JOURNAL DES ENVOIS
    /// (School IA, EnvoiAutomatique) — la garde contre le doublon : une ligne est écrite AVANT l'envoi, et un index unique
    /// (modèle, clé) refuse la seconde. Un redémarrage en plein envoi ne réécrit donc à personne.
    /// </summary>
    public interface IEmailAutomationRepository
    {
        /// <summary>Les courriels automatiques allumés (hors e-mails de commande, envoyés par le module Commandes).</summary>
        Task<IReadOnlyList<EmailTemplate>> GetActiveAsync(CancellationToken ct = default);

        Task<EmailTemplate?> GetByCodeAsync(string code, CancellationToken ct = default);

        /// <summary>
        /// Crée les courriels par défaut qui manquent (par code). Un modèle existant n'est modifié que si son message est
        /// resté IDENTIQUE à l'ancien texte par défaut (<see cref="Mimiarte.Domain.Emails.DefaultAutomation.PreviousBody"/>).
        /// Rend le nombre créé.
        /// </summary>
        Task<int> EnsureDefaultsAsync(IEnumerable<DefaultAutomation> defaults, CancellationToken ct = default);

        /// <summary>
        /// Enregistre la programmation. Allumer pose la date d'activation (rien de ce qui était dû avant n'est rattrapé) ;
        /// <paramref name="lastOccurrence"/> : pour un envoi programmé, l'occurrence passée qu'on ne doit pas rejouer.
        /// </summary>
        Task<EmailTemplate?> SaveAutomationAsync(int templateId, EmailAutomationSettings settings, DateTime nowUtc, DateTime? lastOccurrence, CancellationToken ct = default);

        /// <summary>
        /// Prend une occurrence d'un envoi programmé, par une écriture conditionnelle (School IA, ReserverOccurrence) : faux
        /// si elle est déjà prise. Posée AVANT d'envoyer : un redémarrage pendant l'envoi ne la relance pas.
        /// </summary>
        Task<bool> TryTakeOccurrenceAsync(int templateId, DateTime occurrenceUtc, CancellationToken ct = default);

        /// <summary>Note le résultat d'un passage (« 3 envoyé(s), 0 échec(s) ») et, si quelque chose est parti, la date d'envoi.</summary>
        Task NoteRunAsync(int templateId, DateTime atUtc, string result, bool sent, CancellationToken ct = default);

        /// <summary>
        /// Les destinataires d'un déclencheur dont l'événement tombe dans [<paramref name="fromUtc"/>, <paramref name="toUtc"/>],
        /// conditions du déclencheur comprises (commande toujours non payée, pas annulée…). <paramref name="onlyKey"/> :
        /// relire UN destinataire juste avant l'envoi (la situation a pu changer depuis la lecture de la liste).
        /// </summary>
        Task<IReadOnlyList<EmailAutomationCandidate>> GetCandidatesAsync(string trigger, DateTime fromUtc, DateTime toUtc, int limit,
            string? onlyKey = null, CancellationToken ct = default);

        /// <summary>Réserve l'envoi (ligne « réservé ») ; null si cette clé a déjà été servie pour ce modèle.</summary>
        Task<long?> ReserveAsync(int templateId, string key, int? customerId, string recipient, DateTime occurrenceUtc, CancellationToken ct = default);

        Task MarkAsync(long sendId, string status, string? error, CancellationToken ct = default);

        /// <summary>
        /// UN SEUL COURRIEL COMMERCIAL PAR ADRESSE ET PAR 24 H (School IA, PlafondMarketing) : vrai si une offre (envoi groupé,
        /// envoi à un client ou automatique commercial) est déjà partie vers cette adresse depuis <paramref name="sinceUtc"/>.
        /// </summary>
        Task<bool> ReceivedCommercialSinceAsync(string email, DateTime sinceUtc, CancellationToken ct = default);

        Task<EmailAutomationStats> GetStatsAsync(int templateId, DateTime nowUtc, CancellationToken ct = default);
    }
}
