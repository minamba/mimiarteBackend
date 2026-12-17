using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Mimiarte.Domain.Analytics;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Services.Analytics
{
    /// <summary>
    /// Visiteur et visite, sans cookie ni IP conservée :
    /// - visiteur = SHA-256(sel secret du jour + IP + navigateur). Le sel change chaque jour et l'ancien est détruit,
    ///   donc l'empreinte ne permet ni de retrouver l'IP ni de suivre quelqu'un d'un jour à l'autre ;
    /// - visite = pages d'un même visiteur sans pause de plus de 30 minutes (gardée en mémoire uniquement).
    /// </summary>
    public sealed class VisitorTracker
    {
        public static readonly TimeSpan SessionTimeout = TimeSpan.FromMinutes(30);

        public sealed record Session(Guid Id, DateTime LastSeenUtc, TrafficChannels.Result Source,
            string? UtmSource, string? UtmMedium, string? UtmCampaign);

        private readonly IServiceScopeFactory _scopes;
        private readonly ConcurrentDictionary<string, Session> _sessions = new();
        private readonly SemaphoreSlim _saltLock = new(1, 1);
        private DateOnly _saltDay;
        private byte[]? _salt;
        private DateTime _lastSweepUtc = DateTime.UtcNow;

        public VisitorTracker(IServiceScopeFactory scopes) => _scopes = scopes;

        /// <summary>Empreinte du visiteur pour ce jour (64 caractères hexadécimaux).</summary>
        public async Task<string> VisitorHashAsync(DateOnly day, string ip, string userAgent, CancellationToken ct)
        {
            var salt = await SaltAsync(day, ct);
            var input = Encoding.UTF8.GetBytes($"{ip}|{userAgent}");
            var buffer = new byte[salt.Length + input.Length];
            salt.CopyTo(buffer, 0);
            input.CopyTo(buffer, salt.Length);
            return Convert.ToHexString(SHA256.HashData(buffer)).ToLowerInvariant();
        }

        private async Task<byte[]> SaltAsync(DateOnly day, CancellationToken ct)
        {
            if (_salt != null && _saltDay == day) return _salt;
            await _saltLock.WaitAsync(ct);
            try
            {
                if (_salt != null && _saltDay == day) return _salt;
                using var scope = _scopes.CreateScope();
                var repo = scope.ServiceProvider.GetRequiredService<IAnalyticsRepository>();
                _salt = await repo.GetOrCreateDailySaltAsync(day, ct);
                _saltDay = day;
                // Nouveau jour : nouvelles empreintes, donc nouvelles visites.
                _sessions.Clear();
                return _salt;
            }
            finally { _saltLock.Release(); }
        }

        /// <summary>
        /// Visite en cours de ce visiteur, ou nouvelle visite.
        /// Une arrivée sur le site depuis une source extérieure (lien, campagne) ouvre toujours une nouvelle visite.
        /// </summary>
        public Session Touch(string visitorHash, bool landing, TrafficChannels.Result source,
            string? utmSource, string? utmMedium, string? utmCampaign, DateTime nowUtc)
        {
            SweepIfNeeded(nowUtc);
            var externalArrival = landing && source.Channel != TrafficChannels.Direct;
            return _sessions.AddOrUpdate(visitorHash,
                _ => New(),
                (_, current) =>
                    externalArrival || nowUtc - current.LastSeenUtc > SessionTimeout
                        ? New()
                        : current with { LastSeenUtc = nowUtc });

            Session New() => landing
                ? new Session(Guid.NewGuid(), nowUtc, source, utmSource, utmMedium, utmCampaign)
                // Visite reprise sans page d'arrivée (ex. après un redémarrage) : provenance inconnue, comptée en accès direct.
                : new Session(Guid.NewGuid(), nowUtc, new TrafficChannels.Result(TrafficChannels.Direct, null), null, null, null);
        }

        /// <summary>Visite en cours (pour rattacher un événement), sans en créer.</summary>
        public Session? Current(string visitorHash, DateTime nowUtc) =>
            _sessions.TryGetValue(visitorHash, out var s) && nowUtc - s.LastSeenUtc <= SessionTimeout ? s : null;

        private void SweepIfNeeded(DateTime nowUtc)
        {
            if (nowUtc - _lastSweepUtc < TimeSpan.FromMinutes(5)) return;
            _lastSweepUtc = nowUtc;
            foreach (var (key, s) in _sessions)
                if (nowUtc - s.LastSeenUtc > SessionTimeout) _sessions.TryRemove(key, out _);
        }
    }
}
