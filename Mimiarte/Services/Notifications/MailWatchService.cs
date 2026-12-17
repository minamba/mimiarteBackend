using System.Collections.Concurrent;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Api.Services.Mailboxes;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Mimiarte.Telegram;

namespace Mimiarte.Api.Services.Notifications
{
    /// <summary>
    /// Groupe Telegram « Mail » (choix de l'utilisateur, 2026-12-16) : chaque nouvel e-mail reçu dans la boîte Support
    /// et dans la boîte personnelle connectée du super-admin est signalé (expéditeur, objet, extrait, lien vers la Messagerie).
    /// Relecture toutes les 2 minutes. Au démarrage, seuls les messages non lus des 15 dernières minutes sont signalés
    /// (pas de rafale sur l'historique) ; ensuite, tout message d'identifiant IMAP plus récent que le dernier vu.
    /// </summary>
    public sealed class MailWatchService : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<MailWatchService> _logger;
        private readonly ConcurrentDictionary<string, uint> _lastSeen = new();
        private readonly DateTime _startedAt = DateTime.UtcNow;
        private string? _ownSender;

        private bool FromSite(MailSummary m) => _ownSender != null && string.Equals(m.FromAddress, _ownSender, StringComparison.OrdinalIgnoreCase);

        public MailWatchService(IServiceScopeFactory scopes, ILogger<MailWatchService> logger)
        {
            _scopes = scopes;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { _logger.LogWarning(ex, "Surveillance des boîtes mail : tour en échec."); }
                try { await Task.Delay(Interval, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        private async Task RunOnceAsync(CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var resolver = scope.ServiceProvider.GetRequiredService<MailboxResolver>();
            var repo = scope.ServiceProvider.GetRequiredService<IMailboxRepository>();
            var team = scope.ServiceProvider.GetRequiredService<EmailTeamReader>();
            var notify = scope.ServiceProvider.GetRequiredService<TeamNotifications>();
            // Les e-mails envoyés par le site lui-même (formulaire de contact, notifications internes) ont déjà leur alerte.
            _ownSender = scope.ServiceProvider.GetRequiredService<IMailTransport>().Sender.Address;

            // 1. Boîte Support
            await WatchAsync("support", "Boîte Support", await resolver.ResolveAsync(string.Empty, MailboxKinds.Support, ct), notify, ct);

            // 2. Boîtes personnelles connectées des super-admins (ex. la tienne)
            foreach (var (userId, _) in await repo.GetAddressesAsync(ct))
            {
                if (userId == MailboxKinds.SupportAccountKey) continue;
                var member = await team.GetAsync(userId, ct);
                if (member == null || !member.Profile.IsSuperAdmin) continue;
                var box = await resolver.ResolveAsync(userId, MailboxKinds.Personal, ct);
                await WatchAsync($"perso:{userId}", $"Boîte de {member.FirstName ?? member.Email}".Trim(), box, notify, ct);
            }
        }

        private async Task WatchAsync(string key, string label, ResolvedMailbox box, TeamNotifications notify, CancellationToken ct)
        {
            if (box.Client == null) return;   // boîte non configurée : rien à surveiller
            var list = await box.Client.ListAsync(MailFolders.Inbox, 1, 20, ct);
            if (list.Error != null)
            {
                notify.Problem($"Boîte mail injoignable · {label}", $"{box.Address} : {list.Error}", dedupKey: $"mailbox|{key}");
                return;
            }
            if (list.Messages.Count == 0) return;

            var newest = list.Messages.Max(m => m.Id);
            if (!_lastSeen.TryGetValue(key, out var last))
            {
                // Premier tour : seulement les non-lus tout récents (reçus pendant un redémarrage).
                foreach (var m in list.Messages.Where(m => !m.Read && m.Date >= _startedAt.AddMinutes(-15) && !FromSite(m)).OrderBy(m => m.Id))
                    Send(notify, label, box.Address, m);
                _lastSeen[key] = newest;
                return;
            }
            foreach (var m in list.Messages.Where(m => m.Id > last && !FromSite(m)).OrderBy(m => m.Id)) Send(notify, label, box.Address, m);
            if (newest > last) _lastSeen[key] = newest;
        }

        private static void Send(TeamNotifications notify, string label, string? address, MailSummary m)
        {
            var from = string.IsNullOrWhiteSpace(m.FromName) ? m.FromAddress : $"{m.FromName} <{m.FromAddress}>";
            var html = Tg.Title("✉️", $"Nouvel e-mail · {label}")
                + Tg.Line("Boîte", address)
                + Tg.Line("De", from)
                + Tg.Line("Répondre à", m.ReplyTo)
                + Tg.Line("Objet", string.IsNullOrWhiteSpace(m.Subject) ? "(sans objet)" : m.Subject)
                + Tg.Line("Reçu", Tg.Date(m.Date.Kind == DateTimeKind.Utc ? m.Date : m.Date.ToUniversalTime()))
                + Tg.Line("Pièces jointes", m.HasAttachments ? "oui" : null)
                + Tg.Block(m.Excerpt, 600)
                + Tg.Link("Ouvrir la Messagerie", notify.AdminUrl("/admin/emails/messagerie"));
            notify.Send(TelegramChannels.Mail, html);
        }
    }
}
