using System.Collections.Concurrent;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Tests.Social
{
    /// <summary>Stockage en mémoire (tests). Copie les objets pour imiter une vraie base.</summary>
    public sealed class InMemorySocialPostStore : ISocialPostStore
    {
        private readonly ConcurrentDictionary<int, SocialPost> _posts = new();
        private readonly ConcurrentQueue<SocialPostEvent> _events = new();
        private readonly List<SocialLabel> _labels = new();
        public readonly Dictionary<(string, DateOnly), SocialFollowerSnapshot> Followers = new();
        public readonly Dictionary<(string, string), SocialMediaSnapshot> Media = new();
        private int _next, _nextLabel;
        private readonly object _lock = new();

        public Task<SocialPost?> GetAsync(int id, CancellationToken ct) =>
            Task.FromResult(_posts.TryGetValue(id, out var p) ? Clone(p) : null);

        public Task<IReadOnlyList<SocialPost>> ListAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SocialPost>>(_posts.Values
                .Where(p => (fromUtc is null || p.ScheduledAtUtc >= fromUtc) && (toUtc is null || p.ScheduledAtUtc < toUtc))
                .OrderBy(p => p.ScheduledAtUtc).Select(Clone).ToList());

        public Task<SocialPost> AddAsync(SocialPost post, CancellationToken ct)
        {
            post.Id = Interlocked.Increment(ref _next);
            _posts[post.Id] = Clone(post);
            return Task.FromResult(post);
        }

        public Task UpdateAsync(SocialPost post, CancellationToken ct) { _posts[post.Id] = Clone(post); return Task.CompletedTask; }
        public Task DeleteAsync(int id, CancellationToken ct) { _posts.TryRemove(id, out _); return Task.CompletedTask; }

        public Task<bool> TryMoveAsync(int id, string expected, string next, DateTime nowUtc, CancellationToken ct)
        {
            lock (_lock)
            {
                if (!_posts.TryGetValue(id, out var p) || p.Status != expected) return Task.FromResult(false);
                p.Status = next; p.UpdatedAtUtc = nowUtc;
                if (next == SocialPostStatus.Publishing) p.PublishingStartedAtUtc = nowUtc;
                return Task.FromResult(true);
            }
        }

        public Task<IReadOnlyList<int>> ListDueAsync(DateTime nowUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<int>>(_posts.Values
                .Where(p => p.Status == SocialPostStatus.Scheduled && p.ScheduledAtUtc <= nowUtc)
                .OrderBy(p => p.ScheduledAtUtc).Select(p => p.Id).ToList());

        public Task<IReadOnlyList<int>> ListStuckPublishingAsync(DateTime startedBeforeUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<int>>(_posts.Values
                .Where(p => p.Status == SocialPostStatus.Publishing && (p.PublishingStartedAtUtc ?? DateTime.MinValue) < startedBeforeUtc)
                .Select(p => p.Id).ToList());

        public Task AddEventAsync(SocialPostEvent e, CancellationToken ct) { _events.Enqueue(e); return Task.CompletedTask; }

        public Task<IReadOnlyList<SocialPostEvent>> ListEventsAsync(int postId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SocialPostEvent>>(_events.Where(e => e.PostId == postId).ToList());

        public Task<IReadOnlyList<SocialLabel>> ListLabelsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SocialLabel>>(_labels.OrderBy(l => l.Name).ToList());

        public Task<SocialLabel> SaveLabelAsync(SocialLabel label, CancellationToken ct)
        {
            var l = label.Id == 0 ? label with { Id = ++_nextLabel } : label;
            _labels.RemoveAll(x => x.Id == l.Id);
            _labels.Add(l);
            return Task.FromResult(l);
        }

        public Task<bool> DeleteLabelAsync(int id, CancellationToken ct) => Task.FromResult(_labels.RemoveAll(l => l.Id == id) == 1);

        public Task UpsertFollowerSnapshotAsync(SocialFollowerSnapshot s, CancellationToken ct) { Followers[(s.Network, s.Day)] = s; return Task.CompletedTask; }

        public Task<IReadOnlyList<SocialFollowerSnapshot>> ListFollowerSnapshotsAsync(string network, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SocialFollowerSnapshot>>(Followers.Values.Where(f => f.Network == network).OrderBy(f => f.Day).ToList());

        public Task UpsertMediaSnapshotAsync(SocialMediaSnapshot s, CancellationToken ct)
        {
            if (s.Thumbnail is null && Media.TryGetValue((s.Network, s.MediaId), out var old))
                s = s with { Thumbnail = old.Thumbnail, ThumbnailType = old.ThumbnailType };
            Media[(s.Network, s.MediaId)] = s;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<SocialMediaSnapshot>> ListMediaSnapshotsAsync(string network, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SocialMediaSnapshot>>(Media.Values.Where(m => m.Network == network).ToList());

        public Task<SocialMediaSnapshot?> GetMediaSnapshotAsync(string network, string mediaId, CancellationToken ct) =>
            Task.FromResult(Media.TryGetValue((network, mediaId), out var m) ? m : null);

        private static SocialPost Clone(SocialPost p)
        {
            var c = (SocialPost)typeof(SocialPost).GetMethod("MemberwiseClone",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(p, null)!;
            c.MediaUrls = new List<string>(p.MediaUrls);
            return c;
        }
    }
}
