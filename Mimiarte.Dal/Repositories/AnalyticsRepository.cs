using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Analytics;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Dal.Repositories
{
    /// <summary>Mesure d'audience maison : enregistrement des pages vues / événements et calcul des chiffres.</summary>
    public class AnalyticsRepository : IAnalyticsRepository
    {
        private const int TopPages = 15;
        private const int TopItems = 10;
        private const int TopReferrers = 15;

        private readonly MimiarteDatabaseContext _context;

        public AnalyticsRepository(MimiarteDatabaseContext context) => _context = context;

        public async Task AddAsync(AnalyticsEvent e, CancellationToken ct = default)
        {
            _context.AnalyticsHits.Add(new AnalyticsHit
            {
                OccurredAt = DateTime.SpecifyKind(e.OccurredAt, DateTimeKind.Utc),
                Day = e.Day,
                Kind = e.Kind,
                Name = e.Name,
                Path = e.Path,
                ArtworkSlug = e.ArtworkSlug,
                ExhibitionSlug = e.ExhibitionSlug,
                Channel = e.Channel,
                ReferrerDomain = e.ReferrerDomain,
                UtmSource = e.UtmSource,
                UtmMedium = e.UtmMedium,
                UtmCampaign = e.UtmCampaign,
                Country = e.Country,
                Device = e.Device,
                Language = e.Language,
                VisitorHash = e.VisitorHash,
                SessionId = e.SessionId,
                Value = e.Value,
            });
            await _context.SaveChangesAsync(ct);
        }

        private IQueryable<AnalyticsHit> Period(DateOnly from, DateOnly to) =>
            _context.AnalyticsHits.AsNoTracking().Where(h => h.Day >= from && h.Day <= to);

        private IQueryable<AnalyticsHit> Pages(DateOnly from, DateOnly to) =>
            Period(from, to).Where(h => h.Kind == AnalyticsKinds.Page);

        public async Task<AnalyticsTotals> GetTotalsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
        {
            var pages = Pages(from, to);
            return new AnalyticsTotals
            {
                Pageviews = await pages.CountAsync(ct),
                Visitors = await pages.Select(h => h.VisitorHash).Distinct().CountAsync(ct),
                Visits = await pages.Select(h => h.SessionId).Distinct().CountAsync(ct),
                Bounces = await pages.GroupBy(h => h.SessionId).Select(g => g.Count()).Where(c => c == 1).CountAsync(ct),
            };
        }

        public async Task<AnalyticsReport> GetReportAsync(DateOnly from, DateOnly to, CancellationToken ct = default, string timeZone = "Europe/Paris")
        {
            var pages = Pages(from, to);
            var report = new AnalyticsReport { From = from, To = to, Totals = await GetTotalsAsync(from, to, ct) };

            report.Days = (await pages.GroupBy(h => h.Day)
                    .Select(g => new { g.Key, Visitors = g.Select(h => h.VisitorHash).Distinct().Count(), Pageviews = g.Count() })
                    .ToListAsync(ct))
                .Select(d => new AnalyticsDay(d.Key, d.Visitors, d.Pageviews))
                .OrderBy(d => d.Day).ToList();

            report.Channels = await CountByAsync(pages, h => h.Channel, null, ct);
            report.Referrers = await CountByAsync(pages.Where(h => h.ReferrerDomain != null), h => h.ReferrerDomain, TopReferrers, ct);
            report.Countries = await CountByAsync(pages, h => h.Country, null, ct);
            report.Devices = await CountByAsync(pages, h => h.Device, null, ct);
            report.Campaigns = await CountByAsync(pages.Where(h => h.UtmCampaign != null), h => h.UtmCampaign, TopReferrers, ct);

            report.Pages = (await pages.GroupBy(h => h.Path)
                    .Select(g => new { g.Key, Views = g.Count(), Visitors = g.Select(h => h.VisitorHash).Distinct().Count() })
                    .OrderByDescending(g => g.Views).ThenBy(g => g.Key).Take(TopPages).ToListAsync(ct))
                .Select(p => new AnalyticsPage(p.Key, p.Views, p.Visitors)).ToList();

            var artworks = await pages.Where(h => h.ArtworkSlug != null).GroupBy(h => h.ArtworkSlug!)
                .Select(g => new { g.Key, Views = g.Count(), Visitors = g.Select(h => h.VisitorHash).Distinct().Count() })
                .OrderByDescending(g => g.Views).ThenBy(g => g.Key).Take(TopItems).ToListAsync(ct);
            var artworkSlugs = artworks.Select(a => a.Key).ToList();
            var artworkTitles = await _context.Artworks.AsNoTracking()
                .Where(a => a.Slug != null && artworkSlugs.Contains(a.Slug))
                .Select(a => new { a.Slug, a.Title }).ToListAsync(ct);
            report.Artworks = artworks
                .Select(a => new AnalyticsItem(a.Key, artworkTitles.FirstOrDefault(t => t.Slug == a.Key)?.Title, a.Views, a.Visitors))
                .ToList();

            var exhibitions = await pages.Where(h => h.ExhibitionSlug != null).GroupBy(h => h.ExhibitionSlug!)
                .Select(g => new { g.Key, Views = g.Count(), Visitors = g.Select(h => h.VisitorHash).Distinct().Count() })
                .OrderByDescending(g => g.Views).ThenBy(g => g.Key).Take(TopItems).ToListAsync(ct);
            var exhibitionSlugs = exhibitions.Select(a => a.Key).ToList();
            var collectionNames = await _context.Collections.AsNoTracking()
                .Where(c => c.Slug != null && exhibitionSlugs.Contains(c.Slug))
                .Select(c => new { c.Slug, c.Name }).ToListAsync(ct);
            report.Exhibitions = exhibitions
                .Select(a => new AnalyticsItem(a.Key, collectionNames.FirstOrDefault(t => t.Slug == a.Key)?.Name, a.Views, a.Visitors))
                .ToList();

            // Entonnoir : visites (sessions) ayant atteint chaque étape. Pages vues et événements seulement : une ligne
            // « exclu » (robot, équipe, admin) n'y entre jamais, quel que soit son Name (remarque d'Omar, 23/12/2026).
            var all = Period(from, to).Where(h => h.Kind != AnalyticsKinds.Excluded);
            report.Funnel = new AnalyticsFunnel
            {
                ArtworkViews = await all
                    .Where(h => (h.Kind == AnalyticsKinds.Page && h.ArtworkSlug != null) || h.Name == AnalyticsEventNames.ArtworkView)
                    .Select(h => h.SessionId).Distinct().CountAsync(ct),
                AddToCart = await SessionsWithAsync(all, AnalyticsEventNames.AddToCart, ct),
                BeginCheckout = await SessionsWithAsync(all, AnalyticsEventNames.BeginCheckout, ct),
                Purchases = await SessionsWithAsync(all, AnalyticsEventNames.Purchase, ct),
                Revenue = await all.Where(h => h.Name == AnalyticsEventNames.Purchase).SumAsync(h => h.Value ?? 0m, ct),
            };
            await AddHoursAndVisitsAsync(report, pages, timeZone, ct);
            report.Excluded = await GetExcludedAsync(from, to, ct);
            return report;
        }

        /// <summary>Compteur à part des pages vues non comptées (robots, équipe, administration).</summary>
        public async Task<AnalyticsExcluded> GetExcludedAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
        {
            var excluded = Period(from, to).Where(h => h.Kind == AnalyticsKinds.Excluded);
            var reasons = (await excluded.GroupBy(h => h.Name)
                    .Select(g => new { g.Key, Pageviews = g.Count(), Visitors = g.Select(h => h.VisitorHash).Distinct().Count() })
                    .ToListAsync(ct))
                .Select(r => new AnalyticsExcludedReason(r.Key ?? AnalyticsExclusion.Robot, r.Pageviews, r.Visitors))
                .OrderByDescending(r => r.Pageviews).ThenBy(r => r.Reason).ToList();
            return new AnalyticsExcluded
            {
                Pageviews = reasons.Sum(r => r.Pageviews),
                Visitors = await excluded.Select(h => h.VisitorHash).Distinct().CountAsync(ct),
                Reasons = reasons,
            };
        }

        private const int RecentVisitCount = 50;

        /// <summary>
        /// Heures de visite (heure de Paris) et dernières visites. Calculées en mémoire à partir de l'heure et de la visite
        /// de chaque page vue (deux colonnes seulement : rapide même sur un an d'une petite boutique).
        /// </summary>
        private static async Task AddHoursAndVisitsAsync(AnalyticsReport report, IQueryable<AnalyticsHit> pages, string timeZone, CancellationToken ct)
        {
            TimeZoneInfo zone;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone); } catch { zone = TimeZoneInfo.Utc; }
            var hits = await pages.Select(h => new { h.OccurredAt, h.SessionId }).ToListAsync(ct);
            var pageviews = new int[24];
            var visits = new int[24];
            foreach (var h in hits) pageviews[LocalHour(h.OccurredAt, zone)]++;
            foreach (var s in hits.GroupBy(h => h.SessionId)) visits[LocalHour(s.Min(h => h.OccurredAt), zone)]++;
            report.Hours = Enumerable.Range(0, 24).Select(i => new AnalyticsHour(i, visits[i], pageviews[i])).ToList();

            // Dernières visites : les pages des visites les plus récentes.
            var recentSessions = hits.GroupBy(h => h.SessionId)
                .Select(g => new { g.Key, Last = g.Max(h => h.OccurredAt) })
                .OrderByDescending(g => g.Last).Take(RecentVisitCount).Select(g => g.Key).ToList();
            var detail = await pages.Where(h => recentSessions.Contains(h.SessionId))
                .Select(h => new { h.SessionId, h.OccurredAt, h.Path, h.Country, h.Device, h.Channel, h.ReferrerDomain })
                .ToListAsync(ct);
            report.RecentVisits = detail.GroupBy(h => h.SessionId)
                .Select(g =>
                {
                    var first = g.OrderBy(h => h.OccurredAt).First();
                    return new AnalyticsVisit(first.OccurredAt, g.Max(h => h.OccurredAt), g.Count(), first.Path, first.Country, first.Device,
                        first.Channel, first.ReferrerDomain);
                })
                .OrderByDescending(v => v.StartedAt).ToList();
        }

        private static int LocalHour(DateTime utc, TimeZoneInfo zone)
            => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).Hour;

        private static Task<int> SessionsWithAsync(IQueryable<AnalyticsHit> q, string name, CancellationToken ct) =>
            q.Where(h => h.Name == name).Select(h => h.SessionId).Distinct().CountAsync(ct);

        private static async Task<IReadOnlyList<AnalyticsCount>> CountByAsync(IQueryable<AnalyticsHit> q,
            System.Linq.Expressions.Expression<Func<AnalyticsHit, string?>> key, int? take, CancellationToken ct)
        {
            var grouped = q.GroupBy(key)
                .Select(g => new { g.Key, Visitors = g.Select(h => h.VisitorHash).Distinct().Count(), Visits = g.Select(h => h.SessionId).Distinct().Count() })
                .OrderByDescending(g => g.Visitors).ThenByDescending(g => g.Visits);
            var rows = take.HasValue ? await grouped.Take(take.Value).ToListAsync(ct) : await grouped.ToListAsync(ct);
            return rows.Select(r => new AnalyticsCount(r.Key, r.Visitors, r.Visits)).ToList();
        }

        public Task<int> PurgeBeforeAsync(DateTime beforeUtc, CancellationToken ct = default)
        {
            var limit = DateTime.SpecifyKind(beforeUtc, DateTimeKind.Utc);
            return _context.AnalyticsHits.Where(h => h.OccurredAt < limit).ExecuteDeleteAsync(ct);
        }

        public async Task<byte[]> GetOrCreateDailySaltAsync(DateOnly day, CancellationToken ct = default)
        {
            var existing = await _context.AnalyticsSalts.AsNoTracking().FirstOrDefaultAsync(s => s.Day == day, ct);
            if (existing != null) return existing.Salt;

            // Les sels des jours passés sont détruits : les empreintes d'hier ne peuvent plus être recalculées.
            await _context.AnalyticsSalts.Where(s => s.Day < day).ExecuteDeleteAsync(ct);
            var salt = new AnalyticsSalt { Day = day, Salt = RandomNumberGenerator.GetBytes(32) };
            _context.AnalyticsSalts.Add(salt);
            try
            {
                await _context.SaveChangesAsync(ct);
                return salt.Salt;
            }
            catch (DbUpdateException)
            {
                // Créé au même instant par une autre requête : on relit celui-là.
                _context.Entry(salt).State = EntityState.Detached;
                var row = await _context.AnalyticsSalts.AsNoTracking().FirstAsync(s => s.Day == day, ct);
                return row.Salt;
            }
        }
    }
}
