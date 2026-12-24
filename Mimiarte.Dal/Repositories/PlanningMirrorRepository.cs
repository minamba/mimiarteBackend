using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Image du planning automatique sur PostgreSQL (table social_planning_mirror, une ligne « instagram »).</summary>
    public class PlanningMirrorRepository : IPlanningMirrorStore
    {
        public const string Key = "instagram";
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private readonly MimiarteDatabaseContext _db;

        public PlanningMirrorRepository(MimiarteDatabaseContext db) => _db = db;

        public async Task<PlanningMirrorRecord?> GetAsync(CancellationToken ct)
        {
            var r = await _db.SocialPlanningMirror.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
            return r is null ? null : new PlanningMirrorRecord(r.SourceSha256, r.GeneratedAtUtc, r.ReceivedAtUtc,
                JsonSerializer.Deserialize<List<PlanningMirrorItem>>(r.ItemsJson, Json) ?? new List<PlanningMirrorItem>());
        }

        public async Task<bool> SaveIfChangedAsync(PlanningMirrorRecord rec, CancellationToken ct)
        {
            var json = JsonSerializer.Serialize(rec.Items, Json);
            var gen = rec.GeneratedAtUtc is { } g ? DateTime.SpecifyKind(g.ToUniversalTime(), DateTimeKind.Utc) : (DateTime?)null;
            var at = DateTime.SpecifyKind(rec.ReceivedAtUtc, DateTimeKind.Utc);
            // Une seule instruction : rien n'est écrit si l'empreinte est déjà celle-ci (idempotent).
            var n = await _db.SocialPlanningMirror.Where(x => x.Key == Key && x.SourceSha256 != rec.SourceSha256)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.SourceSha256, rec.SourceSha256).SetProperty(x => x.ItemsJson, json)
                    .SetProperty(x => x.ItemCount, rec.Items.Count).SetProperty(x => x.GeneratedAtUtc, gen)
                    .SetProperty(x => x.ReceivedAtUtc, at), ct);
            if (n == 1) return true;
            if (await _db.SocialPlanningMirror.AnyAsync(x => x.Key == Key, ct)) return false;   // même empreinte
            _db.SocialPlanningMirror.Add(new SocialPlanningMirrorRow
            {
                Key = Key, SourceSha256 = rec.SourceSha256, ItemsJson = json, ItemCount = rec.Items.Count, GeneratedAtUtc = gen, ReceivedAtUtc = at,
            });
            try { await _db.SaveChangesAsync(ct); return true; }
            catch (DbUpdateException)
            {
                // Deux premiers envois simultanés : l'autre a créé la ligne ; on retente la mise à jour une fois.
                _db.ChangeTracker.Clear();
                return await _db.SocialPlanningMirror.Where(x => x.Key == Key && x.SourceSha256 != rec.SourceSha256)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.SourceSha256, rec.SourceSha256).SetProperty(x => x.ItemsJson, json)
                        .SetProperty(x => x.ItemCount, rec.Items.Count).SetProperty(x => x.GeneratedAtUtc, gen)
                        .SetProperty(x => x.ReceivedAtUtc, at), ct) == 1;
            }
        }
    }
}
