using Mimiarte.Domain.Emails;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>Admin · E-mails : modèles et leurs pièces, signatures, historique des envois.</summary>
    public interface IEmailRepository
    {
        // ---------- Modèles ----------
        Task<IReadOnlyList<EmailTemplate>> GetTemplatesAsync(CancellationToken ct = default);
        Task<EmailTemplate?> GetTemplateAsync(int id, CancellationToken ct = default);
        Task<EmailTemplate> CreateTemplateAsync(EmailTemplateInput input, CancellationToken ct = default);
        Task<EmailTemplate?> UpdateTemplateAsync(int id, EmailTemplateInput input, CancellationToken ct = default);
        Task<bool> DeleteTemplateAsync(int id, CancellationToken ct = default);
        Task MarkTemplateSentAsync(int id, DateTime sentAt, string summary, CancellationToken ct = default);

        Task<IReadOnlyList<EmailPiece>> GetPiecesAsync(int templateId, CancellationToken ct = default);
        Task<EmailPiece?> GetPieceAsync(int templateId, int pieceId, CancellationToken ct = default);
        Task<EmailPieceInfo?> AddPieceAsync(int templateId, string kind, string fileName, string contentType, byte[] data, CancellationToken ct = default);
        Task<bool> DeletePieceAsync(int templateId, int pieceId, CancellationToken ct = default);

        // ---------- Signatures ----------
        Task<IReadOnlyList<EmailSignatureModel>> GetSignaturesAsync(CancellationToken ct = default);
        /// <summary>Crée (id null) ou modifie un modèle. Retourne le modèle, ou l'erreur à afficher (null + null : introuvable).</summary>
        Task<(EmailSignatureModel? Model, string? Error)> SaveSignatureAsync(int? id, EmailSignatureInput input, CancellationToken ct = default);
        Task<(bool Done, string? Error)> DeleteSignatureAsync(int id, CancellationToken ct = default);
        /// <summary>Attribue un modèle à un compte (null : le modèle par défaut). Faux si le modèle n'existe pas.</summary>
        Task<bool> AssignSignatureAsync(string userId, int? signatureId, CancellationToken ct = default);
        Task<IReadOnlyDictionary<string, int>> GetAssignmentsAsync(CancellationToken ct = default);
        /// <summary>
        /// Le modèle de ce compte (ou de la boîte Support : <see cref="MailboxKinds.SupportSignatureKey"/>) : le sien,
        /// sinon celui par défaut, sinon null.
        /// </summary>
        Task<EmailSignatureModel?> GetSignatureForUserAsync(string userId, CancellationToken ct = default);
        /// <summary>Toutes les attributions (comptes et boîte Support), avec la fonction saisie.</summary>
        Task<IReadOnlyList<EmailSignatureAssignmentInfo>> GetAssignmentDetailsAsync(CancellationToken ct = default);
        /// <summary>L'attribution de ce compte ou de cette boîte (fonction et adresse saisies), ou null.</summary>
        Task<EmailSignatureAssignmentInfo?> GetSignatureDisplayAsync(string key, CancellationToken ct = default);
        /// <summary>
        /// Enregistre ce que la signature affiche : la fonction sous le nom (80 caractères ; vide : le rôle) et l'adresse
        /// (format vérifié par l'appelant ; vide : l'adresse du compte ou de la boîte).
        /// </summary>
        Task SetSignatureDisplayAsync(string key, string? title, string? email, CancellationToken ct = default);

        // ---------- Historique ----------
        Task AddLogAsync(EmailLogWrite entry, CancellationToken ct = default);
        Task<(IReadOnlyList<EmailLogEntry> Items, int Total)> GetLogsAsync(EmailLogQuery query, CancellationToken ct = default);
        Task<string?> GetLogHtmlAsync(long id, CancellationToken ct = default);
        Task<bool> DeleteLogAsync(long id, CancellationToken ct = default);
        Task<int> DeleteAllLogsAsync(CancellationToken ct = default);
        /// <summary>Les adresses qui ont déjà reçu cet objet, ou un e-mail non transactionnel depuis <paramref name="sinceUtc"/>.</summary>
        Task<IReadOnlyList<EmailAlreadyServed>> GetAlreadyServedAsync(IReadOnlyCollection<string> emails, string subject, DateTime sinceUtc, CancellationToken ct = default);

        // ---------- Désinscription ----------
        Task<EmailCandidate?> GetCustomerAsync(int customerId, CancellationToken ct = default);
        /// <summary>Change le consentement aux offres d'un client et l'inscrit au journal des consentements (rien si inchangé).</summary>
        Task<bool> SetOffersEmailAsync(int customerId, bool offersEmail, string source, CancellationToken ct = default);
    }

    /// <summary>
    /// Les clients destinataires possibles d'un envoi, AVANT les règles d'envoi (consentement, confirmation, bannis :
    /// voir <see cref="EmailAudienceRules"/>). L'équipe est lue par l'Api dans les tables du serveur d'identité.
    /// </summary>
    public interface IEmailAudienceRepository
    {
        /// <summary>Tous les clients (segment null) ou ceux d'un groupe client (commande, sans_commande, nouveaux).</summary>
        Task<IReadOnlyList<EmailCandidate>> GetCustomersAsync(string? segment, DateTime nowUtc, CancellationToken ct = default);
        /// <summary>Les clients de ces adresses (sans casse).</summary>
        Task<IReadOnlyList<EmailCandidate>> FindByEmailsAsync(IReadOnlyCollection<string> emails, CancellationToken ct = default);
    }
}
