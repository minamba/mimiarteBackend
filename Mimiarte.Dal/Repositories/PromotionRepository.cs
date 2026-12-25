using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Promotions;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Promotions sur PostgreSQL (tables promo_visuals, promo_offers, promo_events, price_history ; migration AddPromotions).</summary>
    public class PromotionRepository : IPromotionStore
    {
        private readonly MimiarteDatabaseContext _db;

        public PromotionRepository(MimiarteDatabaseContext db) => _db = db;

        // ------------------------------------------------------------------ visuels

        public async Task<IReadOnlyList<PromoVisualData>> ListVisualsAsync(CancellationToken ct = default)
            => (await _db.PromoVisuals.AsNoTracking().OrderByDescending(v => v.IsShown).ThenByDescending(v => v.UpdatedAtUtc).ToListAsync(ct)).Select(ToModel).ToList();

        public async Task<PromoVisualData?> GetVisualAsync(int id, CancellationToken ct = default)
        {
            var row = await _db.PromoVisuals.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, ct);
            return row is null ? null : ToModel(row);
        }

        public async Task<PromoVisualData> SaveVisualAsync(PromoVisualData visual, CancellationToken ct = default)
        {
            var row = visual.Id == 0 ? null : await _db.PromoVisuals.FirstOrDefaultAsync(v => v.Id == visual.Id, ct);
            if (row is null) { row = new PromoVisualRow(); _db.PromoVisuals.Add(row); }
            row.Title = visual.Title;
            row.MediaKind = visual.MediaKind;
            row.DesktopUrl = visual.DesktopUrl;
            row.MobileUrl = visual.MobileUrl;
            row.PosterUrl = visual.PosterUrl;
            row.MobilePosterUrl = visual.MobilePosterUrl;
            row.Width = visual.Width;
            row.Height = visual.Height;
            row.MobileWidth = visual.MobileWidth;
            row.MobileHeight = visual.MobileHeight;
            row.TextsJson = JsonSerializer.Serialize(visual.Texts);
            row.StartsAtUtc = Utc(visual.StartsAtUtc);
            row.EndsAtUtc = Utc(visual.EndsAtUtc);
            row.IsVisible = visual.IsVisible;
            row.CreatedAtUtc = Utc(visual.CreatedAtUtc);
            row.UpdatedAtUtc = Utc(visual.UpdatedAtUtc);
            await _db.SaveChangesAsync(ct);
            visual.Id = row.Id;
            visual.IsShown = row.IsShown;
            return visual;
        }

        public async Task<bool> DeleteVisualAsync(int id, CancellationToken ct = default)
            => await _db.PromoVisuals.Where(v => v.Id == id).ExecuteDeleteAsync(ct) > 0;

        public async Task ShowVisualAsync(int? id, CancellationToken ct = default)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await _db.PromoVisuals.Where(v => v.IsShown && v.Id != id).ExecuteUpdateAsync(s => s.SetProperty(v => v.IsShown, false), ct);
            if (id is int show)
                await _db.PromoVisuals.Where(v => v.Id == show).ExecuteUpdateAsync(s => s.SetProperty(v => v.IsShown, true), ct);
            await tx.CommitAsync(ct);
        }

        // ------------------------------------------------------------------ offres

        public async Task<IReadOnlyList<PromoOffer>> ListOffersAsync(CancellationToken ct = default)
            => (await _db.PromoOffers.AsNoTracking().OrderBy(o => o.Id).ToListAsync(ct)).Select(ToModel).ToList();

        public async Task<PromoOffer?> GetOfferAsync(int id, CancellationToken ct = default)
        {
            var row = await _db.PromoOffers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct);
            return row is null ? null : ToModel(row);
        }

        public async Task<PromoOffer> SaveOfferAsync(PromoOffer offer, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var row = offer.Id == 0 ? null : await _db.PromoOffers.FirstOrDefaultAsync(o => o.Id == offer.Id, ct);
            if (row is null) { row = new PromoOfferRow { CreatedAtUtc = now }; _db.PromoOffers.Add(row); }
            row.Name = offer.Name.Trim();
            row.Mention = offer.Mention.Trim();
            row.MentionsJson = JsonSerializer.Serialize((offer.Mentions ?? new Dictionary<string, string>())
                .Where(m => !string.IsNullOrWhiteSpace(m.Value)).ToDictionary(m => m.Key, m => m.Value.Trim()));
            row.Kind = offer.Kind;
            row.Value = offer.Value;
            row.Target = offer.Target;
            row.TargetKeysJson = JsonSerializer.Serialize(offer.TargetKeys);
            row.StartsAtUtc = Utc(offer.StartsAtUtc);
            row.EndsAtUtc = Utc(offer.EndsAtUtc);
            row.Enabled = offer.Enabled;
            row.ShowCountdown = offer.ShowCountdown;
            row.ActivatedAtUtc = Utc(offer.ActivatedAtUtc);
            row.BannerTextsJson = JsonSerializer.Serialize((offer.BannerTexts ?? new Dictionary<string, string>())
                .Where(m => !string.IsNullOrWhiteSpace(m.Value)).ToDictionary(m => m.Key, m => m.Value.Trim()));
            row.ShowInBanner = offer.ShowInBanner;
            row.UpdatedAtUtc = now;
            await _db.SaveChangesAsync(ct);
            return ToModel(row);
        }

        public async Task<bool> DeleteOfferAsync(int id, CancellationToken ct = default)
            => await _db.PromoOffers.Where(o => o.Id == id).ExecuteDeleteAsync(ct) > 0;

        // ------------------------------------------------------------------ historique

        public async Task AddEventAsync(PromoEvent e, CancellationToken ct = default)
        {
            _db.PromoEvents.Add(new PromoEventRow
            {
                AtUtc = Utc(e.AtUtc), By = e.By, Entity = e.Entity, EntityId = e.EntityId, Action = e.Action, Details = e.Details,
            });
            await _db.SaveChangesAsync(ct);
        }

        public async Task<IReadOnlyList<PromoEvent>> ListEventsAsync(int limit, CancellationToken ct = default)
            => (await _db.PromoEvents.AsNoTracking().OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Take(limit).ToListAsync(ct))
                .Select(e => new PromoEvent(e.AtUtc, e.By, e.Entity, e.EntityId, e.Action, e.Details)).ToList();

        public async Task<(IReadOnlyList<PromoEvent> Items, int Total)> PageEventsAsync(int page, int pageSize, CancellationToken ct = default)
        {
            var total = await _db.PromoEvents.CountAsync(ct);
            var rows = await _db.PromoEvents.AsNoTracking().OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id)
                .Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize).ToListAsync(ct);
            return (rows.Select(e => new PromoEvent(e.AtUtc, e.By, e.Entity, e.EntityId, e.Action, e.Details)).ToList(), total);
        }

        public Task<int> ClearEventsAsync(CancellationToken ct = default) => _db.PromoEvents.ExecuteDeleteAsync(ct);

        public async Task<IReadOnlyDictionary<(int ArtworkId, string Variant), IReadOnlyList<PricePoint>>> PriceHistoryAsync(IReadOnlyCollection<int> artworkIds, CancellationToken ct = default)
        {
            var rows = await _db.PriceHistory.AsNoTracking().Where(p => artworkIds.Contains(p.ArtworkId)).OrderBy(p => p.AtUtc).ToListAsync(ct);
            return rows.GroupBy(r => (r.ArtworkId, r.Variant))
                .ToDictionary(g => g.Key, g => (IReadOnlyList<PricePoint>)g.Select(r => new PricePoint(r.AtUtc, r.Price)).ToList());
        }

        public async Task AddPricePointsAsync(IReadOnlyList<(int ArtworkId, string Variant, PricePoint Point)> points, CancellationToken ct = default)
        {
            if (points.Count == 0) return;
            _db.PriceHistory.AddRange(points.Select(p => new PriceHistoryRow { ArtworkId = p.ArtworkId, Variant = p.Variant, Price = p.Point.Price, AtUtc = Utc(p.Point.AtUtc) }));
            await _db.SaveChangesAsync(ct);
        }

        // ------------------------------------------------------------------ conversions

        private static PromoVisualData ToModel(PromoVisualRow r) => new()
        {
            Id = r.Id, Title = r.Title, MediaKind = r.MediaKind, DesktopUrl = r.DesktopUrl, MobileUrl = r.MobileUrl,
            PosterUrl = r.PosterUrl, MobilePosterUrl = r.MobilePosterUrl, Width = r.Width, Height = r.Height,
            MobileWidth = r.MobileWidth, MobileHeight = r.MobileHeight,
            Texts = JsonSerializer.Deserialize<Dictionary<string, PromoVisualText>>(r.TextsJson) ?? new(),
            StartsAtUtc = r.StartsAtUtc, EndsAtUtc = r.EndsAtUtc, IsShown = r.IsShown, IsVisible = r.IsVisible,
            CreatedAtUtc = r.CreatedAtUtc, UpdatedAtUtc = r.UpdatedAtUtc,
        };

        private static PromoOffer ToModel(PromoOfferRow r) => new(
            r.Id, r.Name, r.Mention, r.Kind, r.Value, r.Target,
            JsonSerializer.Deserialize<List<string>>(r.TargetKeysJson) ?? new List<string>(),
            r.StartsAtUtc, r.EndsAtUtc, r.Enabled, r.ShowCountdown, r.ActivatedAtUtc,
            JsonSerializer.Deserialize<Dictionary<string, string>>(string.IsNullOrWhiteSpace(r.MentionsJson) ? "{}" : r.MentionsJson) ?? new Dictionary<string, string>(),
            JsonSerializer.Deserialize<Dictionary<string, string>>(string.IsNullOrWhiteSpace(r.BannerTextsJson) ? "{}" : r.BannerTextsJson) ?? new Dictionary<string, string>(),
            r.ShowInBanner);

        private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
        private static DateTime? Utc(DateTime? d) => d is null ? null : Utc(d.Value);
    }
}
