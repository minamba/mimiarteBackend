using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Services.Social
{
    /// <summary>
    /// Connecteur d'un réseau (interface commune, Min's 22/12/2026 19:33) : compte, formats acceptés, publication.
    /// Instagram est branché ; Facebook, X, YouTube, TikTok sont des connecteurs vides (« Compte à connecter »).
    /// Les stats et la publication d'Instagram passent par InstagramStatsService et InstagramPublisher.
    /// </summary>
    public interface ISocialConnector
    {
        SocialNetworkInfo Info { get; }
        bool IsConnected { get; }
        bool CanPublish { get; }
    }

    public sealed class InstagramConnector : ISocialConnector
    {
        private readonly IInstagramGraph _graph;
        public InstagramConnector(IInstagramGraph graph) => _graph = graph;
        public SocialNetworkInfo Info => SocialNetworks.Find(SocialNetworks.Instagram)!;
        public bool IsConnected => _graph.IsConfigured;
        public bool CanPublish => _graph.IsConfigured;
    }

    /// <summary>Réseau prévu, pas encore branché : jamais d'erreur, jamais de publication.</summary>
    public sealed class EmptyConnector : ISocialConnector
    {
        public EmptyConnector(string network) => Info = SocialNetworks.Find(network)!;
        public SocialNetworkInfo Info { get; }
        public bool IsConnected => false;
        public bool CanPublish => false;
    }

    /// <summary>Relevé des abonnés et des stories (toutes les heures par défaut). Une erreur n'arrête jamais le service.</summary>
    public sealed class SocialSnapshotWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<SocialSnapshotWorker> _log;
        private readonly TimeSpan _every;

        public SocialSnapshotWorker(IServiceScopeFactory scopes, ILogger<SocialSnapshotWorker> log,
            Microsoft.Extensions.Options.IOptions<InstagramOptions> o)
        { _scopes = scopes; _log = log; _every = TimeSpan.FromMinutes(Math.Max(15, o.Value.SnapshotMinutes)); }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(_every);
            do
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<InstagramStatsService>().SnapshotAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (MetaApiException e) { _log.LogWarning("Réseaux : relevé Instagram refusé : {Message}", e.Display); }
                catch (Exception e) { _log.LogError(e, "Réseaux : relevé en erreur"); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
