using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Telegram;

namespace Mimiarte.Api.Services.Notifications
{
    /// <summary>
    /// Messages détaillés envoyés aux groupes Telegram de l'équipe (choix de l'utilisateur, 2026-12-16) : chaque message
    /// dit d'où il vient, contient tout ce qu'il faut pour agir, et un lien direct vers l'admin.
    /// </summary>
    public class TeamNotifications
    {
        private readonly ITelegramNotifier _telegram;
        private readonly IOptionsMonitor<TelegramOptions> _options;

        public TeamNotifications(ITelegramNotifier telegram, IOptionsMonitor<TelegramOptions> options)
        {
            _telegram = telegram;
            _options = options;
        }

        private string Site => (_options.CurrentValue.SiteUrl ?? "https://mimiarte.com").TrimEnd('/');
        private string AdminOrder(Order o) => $"{Site}/admin/orders/{o.Id}";

        private static string Lines(Order o) => string.Join("", o.Items.Select(i =>
            $"\n• {Tg.E(i.ArtworkTitle)} — {Tg.E(i.FinishLabel)}{(string.IsNullOrWhiteSpace(i.SizeLabel) ? "" : $" · {Tg.E(i.SizeLabel)}")} × {i.Quantity} = <b>{Tg.Money(i.UnitPriceCents * i.Quantity, o.Currency)}</b>"));

        /// <summary>Groupe Orders : une commande vient d'être payée.</summary>
        public void NewOrder(Order o)
        {
            var html = Tg.Title("🛒", $"Nouvelle commande {o.Number}")
                + Tg.Line("Client", $"{o.FirstName} {o.LastName}".Trim())
                + Tg.Line("E-mail", o.Email)
                + Tg.Line("Téléphone", o.Phone)
                + Tg.Line("Compte", o.UserId == null ? "sans compte (invité)" : "client avec compte")
                + Tg.Line("Livraison", $"{o.PostalCode} {o.City}, {o.Country}".Trim())
                + Tg.Line("Date", Tg.Date(o.PaidAt ?? o.CreatedAt))
                + Tg.Line("Paiement", o.PaymentMode == PaymentModes.Test ? "TEST (simulé, aucun débit)" : "Stripe")
                + "\n\n<b>Œuvres :</b>" + Lines(o)
                + $"\n\n<b>Total : {Tg.Money(o.TotalCents, o.Currency)}</b>"
                + Tg.Link("Ouvrir la commande dans l’admin", AdminOrder(o));
            _telegram.Notify(TelegramChannels.Orders, html);
        }

        /// <summary>Groupe Alerts : un point « À traiter » vient d'apparaître sur une commande.</summary>
        public void OrderAttention(Order o, string text)
        {
            var html = Tg.Title("🚨", $"Commande {o.Number} : action requise")
                + Tg.Line("Statut", OrderStatuses.Label(o.Status))
                + Tg.Line("Client", $"{o.FirstName} {o.LastName} · {o.Email}".Trim())
                + Tg.Line("Montant", Tg.Money(o.TotalCents, o.Currency))
                + Tg.Line("Fabricant", o.Provider == null ? null : $"{o.Provider} {o.ProviderOrderId}".Trim())
                + Tg.Line("Colis", o.TrackingNumber == null ? null : $"{o.Carrier} {o.TrackingNumber}".Trim())
                + Tg.Block(text, 900)
                + Tg.Link("Traiter la commande", AdminOrder(o));
            _telegram.Notify(TelegramChannels.Alerts, html, dedupKey: $"order|{o.Id}|{text}", dedupWindow: TimeSpan.FromHours(6));
        }

        /// <summary>Groupe Alerts : problème technique ou d'intégration signalé explicitement (en plus du relais des erreurs).</summary>
        public void Problem(string title, string details, string? dedupKey = null, string? link = null)
            => _telegram.Notify(TelegramChannels.Alerts,
                Tg.Title("⚠️", title) + Tg.Line("Quand", Tg.Date(DateTime.UtcNow)) + Tg.Block(details, 900) + Tg.Link("Ouvrir", link),
                dedupKey: dedupKey ?? $"pb|{title}");

        /// <summary>Groupe Users : un client s'inscrit ou se désinscrit des e-mails d'offres.</summary>
        public void OffersChanged(string? firstName, string? lastName, string email, bool subscribed, string how, int? customerId = null)
        {
            var html = Tg.Title(subscribed ? "📬" : "📭", subscribed ? "Client inscrit aux offres" : "Client désinscrit des offres")
                + Tg.Line("Nom", $"{firstName} {lastName}".Trim())
                + Tg.Line("E-mail", email)
                + Tg.Line("Comment", how)
                + Tg.Line("Date", Tg.Date(DateTime.UtcNow))
                + (customerId is int id ? Tg.Link("Fiche client", $"{Site}/admin/customers/{id}") : string.Empty);
            _telegram.Notify(TelegramChannels.Users, html);
        }

        /// <summary>Envoi brut vers un groupe (messages composés ailleurs : clients, avis, e-mails).</summary>
        public void Send(string channel, string html, string? dedupKey = null) => _telegram.Notify(channel, html, dedupKey);

        public string AdminUrl(string path) => $"{Site}{path}";
    }

    /// <summary>
    /// Enveloppe du dépôt des commandes : repère, sans requête supplémentaire, (1) le passage au statut payé → groupe
    /// Orders, (2) l'apparition d'un nouveau point « À traiter » → groupe Alerts. Couvre ainsi TOUS les chemins du code
    /// (envoi fabricant refusé ou incertain, incident transporteur, colis à vérifier, nouveau transporteur, remboursement…).
    /// </summary>
    public class NotifyingOrderRepository : IOrderRepository
    {
        // Point d'attention connu au chargement de chaque commande (comparé à l'enregistrement).
        private static readonly ConditionalWeakTable<Order, StrongBox<string?>> Seen = new();
        private readonly IOrderRepository _inner;
        private readonly TeamNotifications _notify;

        public NotifyingOrderRepository(IOrderRepository inner, TeamNotifications notify)
        {
            _inner = inner;
            _notify = notify;
        }

        private static Order? Track(Order? o)
        {
            if (o != null) Seen.AddOrUpdate(o, new StrongBox<string?>(o.Attention));
            return o;
        }

        private static IReadOnlyList<Order> TrackAll(IReadOnlyList<Order> list)
        {
            foreach (var o in list) Track(o);
            return list;
        }

        public async Task<Order> CreateAsync(Order order) => Track(await _inner.CreateAsync(order))!;
        public async Task<Order?> GetByIdAsync(int id) => Track(await _inner.GetByIdAsync(id));
        public async Task<Order?> GetByNumberAsync(string number) => Track(await _inner.GetByNumberAsync(number));
        public async Task<Order?> GetByTrackingTokenAsync(string token) => Track(await _inner.GetByTrackingTokenAsync(token));
        public async Task<Order?> GetByStripeSessionAsync(string sessionId) => Track(await _inner.GetByStripeSessionAsync(sessionId));
        public async Task<Order?> GetByProviderOrderAsync(string provider, string providerOrderId) => Track(await _inner.GetByProviderOrderAsync(provider, providerOrderId));
        public async Task<IReadOnlyList<Order>> ListForCustomerAsync(string userId, int? customerId, string? confirmedEmail) => TrackAll(await _inner.ListForCustomerAsync(userId, customerId, confirmedEmail));
        public Task<OrderPage> SearchAsync(OrderSearch search) => _inner.SearchAsync(search);
        public async Task<IReadOnlyList<Order>> ListToSyncAsync(DateTime syncedBefore, int max) => TrackAll(await _inner.ListToSyncAsync(syncedBefore, max));
        public Task<bool> WebhookEventExistsAsync(string source, string eventId) => _inner.WebhookEventExistsAsync(source, eventId);
        public Task RecordWebhookEventAsync(string source, string eventId, string? type) => _inner.RecordWebhookEventAsync(source, eventId, type);

        public async Task UpdateAsync(Order order)
        {
            await _inner.UpdateAsync(order);
            var before = Seen.TryGetValue(order, out var box) ? box.Value : null;
            var now = order.Attention;
            if (!string.IsNullOrWhiteSpace(now) && !string.Equals(now, before, StringComparison.Ordinal))
            {
                // Seule la partie nouvelle (les points s'ajoutent les uns aux autres).
                var added = before != null && now.StartsWith(before, StringComparison.Ordinal) ? now[before.Length..].Trim() : now;
                if (added.Length > 0) _notify.OrderAttention(order, added);
            }
            Seen.AddOrUpdate(order, new StrongBox<string?>(now));
        }

        public async Task<bool> TryMarkPaidAsync(int orderId, string? paymentIntentId, DateTime paidAt)
        {
            var paid = await _inner.TryMarkPaidAsync(orderId, paymentIntentId, paidAt);
            if (paid && await _inner.GetByIdAsync(orderId) is { } order) _notify.NewOrder(order);
            return paid;
        }
    }
}
