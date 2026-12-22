using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Planning des réseaux sur PostgreSQL (tables social_*, migration AddSocialPosts).</summary>
    public class SocialPostRepository : ISocialPostStore
    {
        private readonly MimiarteDatabaseContext _db;

        public SocialPostRepository(MimiarteDatabaseContext db) => _db = db;

        public async Task<SocialPost?> GetAsync(int id, CancellationToken ct)
        {
            var row = await _db.SocialPosts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
            return row is null ? null : ToModel(row);
        }

        public async Task<IReadOnlyList<SocialPost>> ListAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct)
        {
            var q = _db.SocialPosts.AsNoTracking();
            if (fromUtc is not null) { var f = Utc(fromUtc.Value); q = q.Where(p => p.ScheduledAtUtc >= f); }
            if (toUtc is not null) { var t = Utc(toUtc.Value); q = q.Where(p => p.ScheduledAtUtc < t); }
            return (await q.OrderBy(p => p.ScheduledAtUtc).ThenBy(p => p.Id).ToListAsync(ct)).Select(ToModel).ToList();
        }

        public async Task<SocialPost> AddAsync(SocialPost post, CancellationToken ct)
        {
            var row = new SocialPostRow();
            Copy(post, row);
            _db.SocialPosts.Add(row);
            await _db.SaveChangesAsync(ct);
            post.Id = row.Id;
            return post;
        }

        /// <summary>
        /// Une seule instruction UPDATE … WHERE id = … AND status = attendu : rien n'est écrit si l'état a changé
        /// depuis la lecture (tâche de fond, autre admin). La date de création n'est jamais réécrite.
        /// </summary>
        public async Task<bool> UpdateAsync(SocialPost post, string expectedStatus, CancellationToken ct)
        {
            var r = new SocialPostRow();
            Copy(post, r);
            var n = await _db.SocialPosts.Where(p => p.Id == post.Id && p.Status == expectedStatus).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Network, r.Network).SetProperty(p => p.Kind, r.Kind).SetProperty(p => p.Title, r.Title)
                .SetProperty(p => p.ScheduledAtUtc, r.ScheduledAtUtc).SetProperty(p => p.ArtworkId, r.ArtworkId)
                .SetProperty(p => p.MediaUrlsJson, r.MediaUrlsJson).SetProperty(p => p.Caption, r.Caption)
                .SetProperty(p => p.Hashtags, r.Hashtags).SetProperty(p => p.Label, r.Label).SetProperty(p => p.Owner, r.Owner)
                .SetProperty(p => p.Reference, r.Reference).SetProperty(p => p.Notes, r.Notes).SetProperty(p => p.Status, r.Status)
                .SetProperty(p => p.ApprovedBy, r.ApprovedBy).SetProperty(p => p.ApprovedAtUtc, r.ApprovedAtUtc)
                .SetProperty(p => p.ApprovedHash, r.ApprovedHash).SetProperty(p => p.ContainerId, r.ContainerId)
                .SetProperty(p => p.IgMediaId, r.IgMediaId).SetProperty(p => p.Permalink, r.Permalink)
                .SetProperty(p => p.LastError, r.LastError).SetProperty(p => p.PreviousError, r.PreviousError)
                .SetProperty(p => p.Attempts, r.Attempts).SetProperty(p => p.UpdatedAtUtc, r.UpdatedAtUtc)
                .SetProperty(p => p.PublishingStartedAtUtc, r.PublishingStartedAtUtc), ct);
            return n == 1;
        }

        public async Task<bool> DeleteAsync(int id, string expectedStatus, CancellationToken ct) =>
            await _db.SocialPosts.Where(p => p.Id == id && p.Status == expectedStatus).ExecuteDeleteAsync(ct) == 1;

        public async Task<bool> TryMoveAsync(int id, string expected, string next, DateTime nowUtc, CancellationToken ct)
        {
            var now = Utc(nowUtc);
            int n = next == SocialPostStatus.Publishing
                ? await _db.SocialPosts.Where(p => p.Id == id && p.Status == expected).ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Status, next).SetProperty(p => p.UpdatedAtUtc, now)
                    .SetProperty(p => p.PublishingStartedAtUtc, now), ct)
                : await _db.SocialPosts.Where(p => p.Id == id && p.Status == expected).ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Status, next).SetProperty(p => p.UpdatedAtUtc, now), ct);
            return n == 1;
        }

        public async Task<IReadOnlyList<int>> ListDueAsync(DateTime nowUtc, CancellationToken ct)
        {
            var now = Utc(nowUtc);
            return await _db.SocialPosts.AsNoTracking()
                .Where(p => p.Status == SocialPostStatus.Scheduled && p.ScheduledAtUtc <= now)
                .OrderBy(p => p.ScheduledAtUtc).Select(p => p.Id).ToListAsync(ct);
        }

        public async Task<IReadOnlyList<int>> ListStuckPublishingAsync(DateTime startedBeforeUtc, CancellationToken ct)
        {
            var before = Utc(startedBeforeUtc);
            return await _db.SocialPosts.AsNoTracking()
                .Where(p => p.Status == SocialPostStatus.Publishing && (p.PublishingStartedAtUtc == null || p.PublishingStartedAtUtc < before))
                .Select(p => p.Id).ToListAsync(ct);
        }

        public async Task AddEventAsync(SocialPostEvent e, CancellationToken ct)
        {
            _db.SocialPostEvents.Add(new SocialPostEventRow
            {
                PostId = e.PostId, AtUtc = Utc(e.AtUtc), By = Cut(e.By, 200), FromStatus = e.From, ToStatus = e.To, Detail = e.Detail,
            });
            await _db.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyList<SocialPostEvent>> ListEventsAsync(int postId, CancellationToken ct) =>
            await _db.SocialPostEvents.AsNoTracking().Where(e => e.PostId == postId).OrderBy(e => e.Id)
                .Select(e => new SocialPostEvent(e.PostId, e.AtUtc, e.By, e.FromStatus, e.ToStatus, e.Detail)).ToListAsync(ct);

        public async Task<IReadOnlyList<SocialLabel>> ListLabelsAsync(CancellationToken ct) =>
            await _db.SocialLabels.AsNoTracking().OrderBy(l => l.Name).Select(l => new SocialLabel(l.Id, l.Name, l.Color)).ToListAsync(ct);

        public async Task<SocialLabel> SaveLabelAsync(SocialLabel label, CancellationToken ct)
        {
            var row = label.Id == 0 ? null : await _db.SocialLabels.FirstOrDefaultAsync(l => l.Id == label.Id, ct);
            if (row is null) { row = new SocialLabelRow(); _db.SocialLabels.Add(row); }
            row.Name = label.Name; row.Color = label.Color;
            await _db.SaveChangesAsync(ct);
            return new SocialLabel(row.Id, row.Name, row.Color);
        }

        public async Task<bool> DeleteLabelAsync(int id, CancellationToken ct) =>
            await _db.SocialLabels.Where(l => l.Id == id).ExecuteDeleteAsync(ct) == 1;

        public async Task UpsertFollowerSnapshotAsync(SocialFollowerSnapshot s, CancellationToken ct)
        {
            var row = await _db.SocialFollowerSnapshots.FirstOrDefaultAsync(x => x.Network == s.Network && x.Day == s.Day, ct);
            if (row is null) { row = new SocialFollowerSnapshotRow { Network = s.Network, Day = s.Day }; _db.SocialFollowerSnapshots.Add(row); }
            row.Followers = s.Followers; row.TakenAtUtc = Utc(s.TakenAtUtc);
            await _db.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyList<SocialFollowerSnapshot>> ListFollowerSnapshotsAsync(string network, CancellationToken ct) =>
            await _db.SocialFollowerSnapshots.AsNoTracking().Where(x => x.Network == network).OrderBy(x => x.Day)
                .Select(x => new SocialFollowerSnapshot(x.Network, x.Day, x.Followers, x.TakenAtUtc)).ToListAsync(ct);

        public async Task UpsertMediaSnapshotAsync(SocialMediaSnapshot s, CancellationToken ct)
        {
            var row = await _db.SocialMediaSnapshots.FirstOrDefaultAsync(x => x.Network == s.Network && x.MediaId == s.MediaId, ct);
            if (row is null) { row = new SocialMediaSnapshotRow { Network = s.Network, MediaId = s.MediaId }; _db.SocialMediaSnapshots.Add(row); }
            row.ProductType = s.ProductType; row.MediaType = s.MediaType; row.Caption = s.Caption; row.Permalink = s.Permalink;
            row.PublishedAtUtc = s.PublishedAtUtc is null ? null : Utc(s.PublishedAtUtc.Value);
            row.MetricsJson = s.MetricsJson; row.TakenAtUtc = Utc(s.TakenAtUtc);
            if (s.Thumbnail is { Length: > 0 }) { row.Thumbnail = s.Thumbnail; row.ThumbnailType = s.ThumbnailType; }
            await _db.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyList<SocialMediaSnapshot>> ListMediaSnapshotsAsync(string network, CancellationToken ct) =>
            await _db.SocialMediaSnapshots.AsNoTracking().Where(x => x.Network == network)
                .OrderByDescending(x => x.PublishedAtUtc)
                .Select(x => new SocialMediaSnapshot(x.Network, x.MediaId, x.ProductType, x.MediaType, x.Caption, x.Permalink,
                    x.PublishedAtUtc, x.MetricsJson, null, x.ThumbnailType, x.TakenAtUtc)).ToListAsync(ct);

        public async Task<SocialMediaSnapshot?> GetMediaSnapshotAsync(string network, string mediaId, CancellationToken ct) =>
            await _db.SocialMediaSnapshots.AsNoTracking().Where(x => x.Network == network && x.MediaId == mediaId)
                .Select(x => new SocialMediaSnapshot(x.Network, x.MediaId, x.ProductType, x.MediaType, x.Caption, x.Permalink,
                    x.PublishedAtUtc, x.MetricsJson, x.Thumbnail, x.ThumbnailType, x.TakenAtUtc)).FirstOrDefaultAsync(ct);

        // ------------------------------------------------------------------ correspondance

        private static SocialPost ToModel(SocialPostRow r) => new()
        {
            Id = r.Id, Network = r.Network,
            Kind = Enum.TryParse<SocialPostKind>(r.Kind, out var k) ? k : SocialPostKind.Post,
            Title = r.Title, ScheduledAtUtc = Utc(r.ScheduledAtUtc), ArtworkId = r.ArtworkId,
            MediaUrls = JsonSerializer.Deserialize<List<string>>(r.MediaUrlsJson) ?? new List<string>(),
            Caption = r.Caption, Hashtags = r.Hashtags, Label = r.Label, Owner = r.Owner, Reference = r.Reference, Notes = r.Notes,
            Status = r.Status, ApprovedBy = r.ApprovedBy, ApprovedAtUtc = r.ApprovedAtUtc, ApprovedHash = r.ApprovedHash,
            ContainerId = r.ContainerId, IgMediaId = r.IgMediaId, Permalink = r.Permalink, LastError = r.LastError,
            PreviousError = r.PreviousError, Attempts = r.Attempts, CreatedAtUtc = r.CreatedAtUtc, UpdatedAtUtc = r.UpdatedAtUtc,
            PublishingStartedAtUtc = r.PublishingStartedAtUtc,
        };

        private static void Copy(SocialPost p, SocialPostRow r)
        {
            r.Network = p.Network; r.Kind = p.Kind.ToString(); r.Title = p.Title ?? ""; r.ScheduledAtUtc = Utc(p.ScheduledAtUtc);
            r.ArtworkId = p.ArtworkId; r.MediaUrlsJson = JsonSerializer.Serialize(p.MediaUrls ?? new List<string>());
            r.Caption = p.Caption ?? ""; r.Hashtags = p.Hashtags ?? ""; r.Label = p.Label; r.Owner = p.Owner;
            r.Reference = p.Reference; r.Notes = p.Notes; r.Status = p.Status; r.ApprovedBy = p.ApprovedBy;
            r.ApprovedAtUtc = p.ApprovedAtUtc is null ? null : Utc(p.ApprovedAtUtc.Value); r.ApprovedHash = p.ApprovedHash;
            r.ContainerId = p.ContainerId; r.IgMediaId = p.IgMediaId; r.Permalink = p.Permalink; r.LastError = p.LastError;
            r.PreviousError = p.PreviousError; r.Attempts = p.Attempts;
            r.CreatedAtUtc = Utc(p.CreatedAtUtc == default ? DateTime.UtcNow : p.CreatedAtUtc);
            r.UpdatedAtUtc = Utc(p.UpdatedAtUtc == default ? DateTime.UtcNow : p.UpdatedAtUtc);
            r.PublishingStartedAtUtc = p.PublishingStartedAtUtc is null ? null : Utc(p.PublishingStartedAtUtc.Value);
        }

        private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
        private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
    }
}
