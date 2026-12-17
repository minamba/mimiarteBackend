using Mimiarte.Domain.Emails;

namespace Mimiarte.Domain.Repositories
{
    /// <summary>
    /// Messagerie : les boîtes personnelles connectées et les brouillons (School IA, IMessagerieAdminRepository).
    /// LE MOT DE PASSE D'UNE BOÎTE N'ENTRE ET NE SORT D'ICI QUE CHIFFRÉ.
    /// </summary>
    public interface IMailboxRepository
    {
        /// <summary>La boîte de ce compte, ou null.</summary>
        Task<MailboxAccountRecord?> GetAccountAsync(string userId, CancellationToken ct = default);

        /// <summary>Crée ou remplace la boîte de ce compte (une seule par compte).</summary>
        Task SaveAccountAsync(string userId, string address, string encryptedPassword, CancellationToken ct = default);

        /// <summary>« Déconnecter » : la boîte et son mot de passe chiffré sont effacés.</summary>
        Task<bool> DeleteAccountAsync(string userId, CancellationToken ct = default);

        /// <summary>Les adresses des boîtes connectées, par compte (autocomplétion des copies).</summary>
        Task<IReadOnlyDictionary<string, string>> GetAddressesAsync(CancellationToken ct = default);

        // ---------- Brouillons (à leur auteur, par boîte : « moi » ou « support ») ----------

        Task<(IReadOnlyList<MailDraft> Items, int Total)> GetDraftsAsync(string userId, string mailbox, int page, int size, CancellationToken ct = default);

        Task<MailDraft?> GetDraftAsync(string userId, string mailbox, int id, CancellationToken ct = default);

        /// <summary>Son brouillon de réponse à ce message, ou null.</summary>
        Task<MailDraft?> GetReplyDraftAsync(string userId, string mailbox, long originId, CancellationToken ct = default);

        /// <summary>Parmi ces messages, ceux auxquels il a une réponse en brouillon.</summary>
        Task<IReadOnlySet<long>> GetOriginsWithDraftAsync(string userId, string mailbox, IEnumerable<long> originIds, CancellationToken ct = default);

        /// <summary>Crée ou met à jour un brouillon : une réponse (une par message d'origine) ou un nouveau message (par id).</summary>
        Task<MailDraft> SaveDraftAsync(string userId, string mailbox, MailDraftInput input, CancellationToken ct = default);

        Task<int> DeleteDraftsAsync(string userId, string mailbox, IEnumerable<int> ids, CancellationToken ct = default);

        /// <summary>La réponse est partie (ou son texte effacé) : son brouillon disparaît.</summary>
        Task DeleteReplyDraftAsync(string userId, string mailbox, long originId, CancellationToken ct = default);
    }
}
