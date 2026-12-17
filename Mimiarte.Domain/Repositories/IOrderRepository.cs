using Mimiarte.Domain.Orders;

namespace Mimiarte.Domain.Repositories
{
    public interface IOrderRepository
    {
        /// <summary>Enregistre une nouvelle commande avec ses lignes et lui attribue son numéro MA-AAAA-NNNN (unique).</summary>
        Task<Order> CreateAsync(Order order);

        Task<Order?> GetByIdAsync(int id);
        Task<Order?> GetByNumberAsync(string number);
        Task<Order?> GetByTrackingTokenAsync(string token);
        Task<Order?> GetByStripeSessionAsync(string sessionId);
        Task<Order?> GetByProviderOrderAsync(string provider, string providerOrderId);

        /// <summary>
        /// Commandes d'un client connecté : celles passées avec son compte, et celles passées sans compte
        /// avec la même adresse e-mail si elle est confirmée (rattachement automatique).
        /// </summary>
        Task<IReadOnlyList<Order>> ListForCustomerAsync(string userId, int? customerId, string? confirmedEmail);

        /// <summary>Admin : recherche, filtres, tri, pagination et chiffres d'ensemble.</summary>
        Task<OrderPage> SearchAsync(OrderSearch search);

        /// <summary>Commandes à relire chez le fabricant (envoyées, pas encore livrées ni annulées).</summary>
        Task<IReadOnlyList<Order>> ListToSyncAsync(DateTime syncedBefore, int max);

        /// <summary>Efface définitivement la commande (lignes, journal et avis compris). Réservé aux commandes non payées.</summary>
        Task<bool> DeleteAsync(int id) => throw new NotSupportedException();

        /// <summary>Enregistre les champs de la commande et ajoute les nouvelles lignes du journal (Id = 0).</summary>
        Task UpdateAsync(Order order);

        /// <summary>
        /// Passe la commande de « en attente de paiement » à « confirmée », de façon atomique :
        /// false si elle ne l'était plus (paiement déjà traité, deux notifications simultanées…).
        /// </summary>
        Task<bool> TryMarkPaidAsync(int orderId, string? paymentIntentId, DateTime paidAt);

        /// <summary>Notification déjà traitée ? (idempotence des webhooks)</summary>
        Task<bool> WebhookEventExistsAsync(string source, string eventId);

        /// <summary>Note une notification comme traitée (sans erreur si elle l'est déjà).</summary>
        Task RecordWebhookEventAsync(string source, string eventId, string? type);
    }
}
