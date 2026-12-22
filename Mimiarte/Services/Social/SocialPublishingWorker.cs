using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Services.Social
{
    /// <summary>
    /// Un passage de la tâche de fond : publie les posts programmés échus ET validés par Min's.
    /// Séparé du BackgroundService pour être testé sans minuterie.
    /// </summary>
    public sealed class SocialPublishingRun
    {
        public const string Robot = "tache-de-fond";
        /// <summary>Un post « en cours » depuis plus longtemps a été interrompu (redémarrage) : jamais republié à l'aveugle.</summary>
        public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(15);

        private readonly ISocialPostStore _store;
        private readonly InstagramPublisher _publisher;
        private readonly Func<DateTime> _now;

        public SocialPublishingRun(ISocialPostStore store, InstagramPublisher publisher, Func<DateTime>? now = null)
        { _store = store; _publisher = publisher; _now = now ?? (() => DateTime.UtcNow); }

        public async Task<int> RunOnceAsync(CancellationToken ct)
        {
            await RecoverStuckAsync(ct);
            var done = 0;
            foreach (var id in await _store.ListDueAsync(_now(), ct))
            {
                ct.ThrowIfCancellationRequested();
                var post = await _store.GetAsync(id, ct);
                if (post is null) continue;
                if (post.Network != SocialNetworks.Instagram)
                {
                    SocialRules.MarkFailed(post, "Publication automatique impossible : réseau non connecté (" + post.Network + ").");
                    await _store.UpdateAsync(post, ct);
                    await Log(id, SocialPostStatus.Scheduled, post.Status, post.LastError!, ct);
                    continue;
                }
                if (!SocialRules.MayPublish(post, _now()))
                {
                    // Programmé mais plus validé (ne devrait pas arriver : les règles le renvoient en Brouillon).
                    SocialRules.MarkFailed(post, "Publication refusée : pas de validation de Min's sur ce contenu.");
                    await _store.UpdateAsync(post, ct);
                    await Log(id, SocialPostStatus.Scheduled, post.Status, post.LastError!, ct);
                    continue;
                }
                // Prise exclusive : un seul passage gagne (idempotence).
                if (!await _store.TryMoveAsync(id, SocialPostStatus.Scheduled, SocialPostStatus.Publishing, _now(), ct)) continue;
                post = (await _store.GetAsync(id, ct))!;
                await Log(id, SocialPostStatus.Scheduled, SocialPostStatus.Publishing, "Publication lancée", ct);

                var outcome = await _publisher.PublishAsync(post, msg => Log(id, null, null, msg, ct), ct);
                post.Attempts++;
                post.ContainerId = outcome.ContainerId ?? (outcome.Ok ? post.ContainerId : null);
                if (outcome.Ok && outcome.DryRun)
                {
                    // Essai : rien n'est parti chez Meta ; le post revient « Validé » (sort de la file, pas de boucle).
                    post.Status = SocialPostStatus.Approved;
                    post.LastError = "Essai réussi le " + _now().ToString("u") + " : passer PublishMode=reel pour publier.";
                }
                else if (outcome.Ok)
                {
                    post.Status = SocialPostStatus.Published;
                    post.IgMediaId = outcome.MediaId;
                    post.Permalink = outcome.Permalink;
                    post.LastError = null;
                    done++;
                }
                else SocialRules.MarkFailed(post, outcome.Error ?? "échec sans message");
                post.UpdatedAtUtc = _now();
                await _store.UpdateAsync(post, ct);
                await Log(id, SocialPostStatus.Publishing, post.Status,
                    post.Status == SocialPostStatus.Published ? "Publié : " + (post.Permalink ?? post.IgMediaId)
                    : post.LastError ?? "", ct);
            }
            return done;
        }

        private async Task RecoverStuckAsync(CancellationToken ct)
        {
            foreach (var id in await _store.ListStuckPublishingAsync(_now() - StuckAfter, ct))
            {
                var post = await _store.GetAsync(id, ct);
                if (post is null) continue;
                SocialRules.MarkFailed(post, "Publication interrompue (redémarrage ?) : vérifier sur Instagram avant de relancer"
                    + (post.ContainerId is null ? "." : $" (conteneur {post.ContainerId})."));
                post.UpdatedAtUtc = _now();
                await _store.UpdateAsync(post, ct);
                await Log(id, SocialPostStatus.Publishing, post.Status, post.LastError!, ct);
            }
        }

        private Task Log(int id, string? from, string? to, string detail, CancellationToken ct) =>
            _store.AddEventAsync(new SocialPostEvent(id, _now(), Robot, from, to, detail), ct);
    }

    /// <summary>Tâche de fond : un passage par minute. Une erreur n'arrête jamais le service.</summary>
    public sealed class SocialPublishingWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<SocialPublishingWorker> _log;

        public SocialPublishingWorker(IServiceScopeFactory scopes, ILogger<SocialPublishingWorker> log)
        { _scopes = scopes; _log = log; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<SocialPublishingRun>().RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception e) { _log.LogError(e, "Réseaux : passage de publication en erreur"); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
