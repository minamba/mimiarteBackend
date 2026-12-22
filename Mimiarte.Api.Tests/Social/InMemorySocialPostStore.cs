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

        /// <summary>Tests de concurrence : appelé une fois juste avant la prochaine écriture conditionnelle.</summary>
        public Func<Task>? BeforeNextUpdate { get; set; }
        /// <summary>Tests de concurrence : appelé une fois juste après la prise exclusive (Programmé → En cours).</summary>
        public Func<int, Task>? AfterNextTake { get; set; }

        /// <summary>Écriture brute, sans condition (simule une écriture concurrente déjà passée).</summary>
        public void ForceWrite(SocialPost post) { lock (_lock) _posts[post.Id] = Clone(post); }

        public async Task<bool> UpdateAsync(SocialPost post, string expectedStatus, CancellationToken ct)
        {
            var hook = BeforeNextUpdate; BeforeNextUpdate = null;
            if (hook is not null) await hook();
            lock (_lock)
            {
                if (!_posts.TryGetValue(post.Id, out var cur) || cur.Status != expectedStatus) return false;
                var c = Clone(post); c.CreatedAtUtc = cur.CreatedAtUtc;
                _posts[post.Id] = c;
                return true;
            }
        }

        public Task<bool> DeleteAsync(int id, string expectedStatus, CancellationToken ct)
        {
            lock (_lock)
            {
                if (!_posts.TryGetValue(id, out var cur) || cur.Status != expectedStatus) return Task.FromResult(false);
                return Task.FromResult(_posts.TryRemove(id, out _));
            }
        }

        public async Task<bool> TryMoveAsync(int id, string expected, string next, DateTime nowUtc, CancellationToken ct)
        {
            lock (_lock)
            {
                if (!_posts.TryGetValue(id, out var p) || p.Status != expected) return false;
                p.Status = next; p.UpdatedAtUtc = nowUtc;
                if (next == SocialPostStatus.Publishing) p.PublishingStartedAtUtc = nowUtc;
            }
            var hook = next == SocialPostStatus.Publishing ? AfterNextTake : null;
            if (hook is not null) { AfterNextTake = null; await hook(id); }
            return true;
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
