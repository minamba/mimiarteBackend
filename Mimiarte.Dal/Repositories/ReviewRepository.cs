using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Reviews;
using Npgsql;
using ReviewModel = Mimiarte.Domain.Reviews.Review;
using ReviewPhotoModel = Mimiarte.Domain.Reviews.ReviewPhoto;
using ReviewReportModel = Mimiarte.Domain.Reviews.ReviewReport;
using ReviewEventModel = Mimiarte.Domain.Reviews.ReviewEvent;
using Review = Mimiarte.Dal.Entities.Review;
using ReviewPhoto = Mimiarte.Dal.Entities.ReviewPhoto;
using ReviewReport = Mimiarte.Dal.Entities.ReviewReport;
using ReviewEvent = Mimiarte.Dal.Entities.ReviewEvent;

namespace Mimiarte.Dal.Repositories
{
    public class ReviewRepository : IReviewRepository
    {
        private readonly MimiarteDatabaseContext _context;

        public ReviewRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        // ------------------------------------------------------------------ lecture

        public async Task<IReadOnlyList<ReviewModel>> ListForOrderAsync(int orderId, CancellationToken ct = default)
        {
            var list = await _context.Reviews.AsNoTracking()
                .Include(r => r.Photos)
                .Where(r => r.OrderId == orderId)
                .OrderBy(r => r.Id)
                .ToListAsync(ct);
            return list.Select(ToModel).ToList();
        }

        public async Task<ReviewModel?> GetByIdAsync(int id, CancellationToken ct = default)
        {
            var e = await _context.Reviews.AsNoTracking()
                .Include(r => r.Photos)
                .Include(r => r.Reports)
                .Include(r => r.Events)
                .AsSplitQuery()
                .FirstOrDefaultAsync(r => r.Id == id, ct);
            return e == null ? null : ToModel(e);
        }

        // ------------------------------------------------------------------ écriture

        public async Task<ReviewModel?> CreateAsync(ReviewModel review, CancellationToken ct = default)
        {
            var entity = ToEntity(review);
            entity.Photos = review.Photos.Select(ToEntity).ToList();
            entity.Events = review.Events.Select(ToEntity).ToList();
            _context.Reviews.Add(entity);
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Un avis existe déjà pour cette œuvre dans cette commande (envoi en double) : rien n'est créé.
                _context.ChangeTracker.Clear();
                return null;
            }
            return ToModel(entity);
        }

        public async Task UpdateAsync(ReviewModel review, CancellationToken ct = default)
        {
            var e = await _context.Reviews
                .Include(r => r.Photos)
                .Include(r => r.Reports)
                .AsSplitQuery()
                .FirstOrDefaultAsync(r => r.Id == review.Id, ct)
                ?? throw new InvalidOperationException($"Avis {review.Id} introuvable.");

            Copy(review, e);

            // Photos : retirées, modifiées (masquée, ordre), ajoutées.
            var kept = review.Photos.Where(p => p.Id > 0).ToDictionary(p => p.Id);
            foreach (var p in e.Photos.ToList())
            {
                if (!kept.TryGetValue(p.Id, out var m)) { _context.ReviewPhotos.Remove(p); continue; }
                p.Hidden = m.Hidden;
                p.SortOrder = m.SortOrder;
            }
            foreach (var p in review.Photos.Where(p => p.Id == 0)) e.Photos.Add(ToEntity(p));

            // Signalements : seuls leur traitement change.
            var reports = review.Reports.Where(r => r.Id > 0).ToDictionary(r => r.Id);
            foreach (var r in e.Reports)
            {
                if (!reports.TryGetValue(r.Id, out var m)) continue;
                r.HandledAt = m.HandledAt;
                r.HandledBy = m.HandledBy;
                r.Resolution = m.Resolution;
            }

            foreach (var ev in review.Events.Where(x => x.Id == 0))
                _context.ReviewEvents.Add(new ReviewEvent { ReviewId = e.Id, CreatedAt = ev.CreatedAt, Action = ev.Action, Message = ev.Message, Author = ev.Author });

            await _context.SaveChangesAsync(ct);
        }

        public async Task AddReportAsync(ReviewReportModel report, ReviewEventModel log, CancellationToken ct = default)
        {
            _context.ReviewReports.Add(ToEntity(report));
            _context.ReviewEvents.Add(ToEntity(log));
            await _context.SaveChangesAsync(ct);
        }

        // ------------------------------------------------------------------ recherche publique

        public async Task<PublicReviewPage> SearchPublishedAsync(PublicReviewSearch s, DateTime nowUtc, CancellationToken ct = default)
        {
            var since = ReviewRules.VisibleSince(nowUtc);
            var visible = _context.Reviews.AsNoTracking()
                .Where(r => r.Status == ReviewStatuses.Published && r.CreatedAt >= since);
            if (s.ArtworkId is int artworkId) visible = visible.Where(r => r.ArtworkId == artworkId);

            // Résumé : sur tous les avis visibles (avant les filtres de note et de photos).
            var counts = await visible.GroupBy(r => r.Rating).Select(g => new { Rating = g.Key, Count = g.Count() }).ToListAsync(ct);
            var summary = ReviewRules.Summarize(counts.SelectMany(c => Enumerable.Repeat(c.Rating, c.Count)));

            var query = visible;
            if (s.Rating is int rating and >= 1 and <= 5) query = query.Where(r => r.Rating == rating);
            if (s.WithPhotos) query = query.Where(r => r.Photos.Any(p => !p.Hidden));

            query = s.Sort switch
            {
                "best" => query.OrderByDescending(r => r.Rating).ThenByDescending(r => r.CreatedAt),
                "worst" => query.OrderBy(r => r.Rating).ThenByDescending(r => r.CreatedAt),
                _ => query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id),
            };

            var found = await query.CountAsync(ct);
            var size = Math.Clamp(s.PageSize, 1, 50);
            var page = Math.Max(1, s.Page);
            var items = await query.Include(r => r.Photos).Skip((page - 1) * size).Take(size).ToListAsync(ct);
            return new PublicReviewPage(items.Select(ToModel).ToList(), found, summary);
        }

        // ------------------------------------------------------------------ admin

        public async Task<AdminReviewPage> SearchAdminAsync(AdminReviewSearch s, DateTime nowUtc, CancellationToken ct = default)
        {
            var all = _context.Reviews.AsNoTracking();
            var since = ReviewRules.VisibleSince(nowUtc);
            var publishedRatings = await all.Where(r => r.Status == ReviewStatuses.Published && r.CreatedAt >= since)
                .GroupBy(r => r.Rating).Select(g => new { Rating = g.Key, Count = g.Count() }).ToListAsync(ct);
            var summary = ReviewRules.Summarize(publishedRatings.SelectMany(c => Enumerable.Repeat(c.Rating, c.Count)));
            var stats = new AdminReviewStats(
                summary.Average,
                await all.CountAsync(r => r.Status == ReviewStatuses.Published, ct),
                await all.CountAsync(r => r.Status == ReviewStatuses.Pending, ct),
                await all.CountAsync(r => r.Reports.Any(x => x.HandledAt == null), ct),
                await all.CountAsync(r => r.Status == ReviewStatuses.Rejected, ct));

            var query = all;
            query = s.Status switch
            {
                "signale" => query.Where(r => r.Reports.Any(x => x.HandledAt == null)),
                ReviewStatuses.Pending or ReviewStatuses.Published or ReviewStatuses.Rejected => query.Where(r => r.Status == s.Status),
                _ => query,
            };
            if (s.Rating is int rating and >= 1 and <= 5) query = query.Where(r => r.Rating == rating);

            var q = s.Query?.Trim();
            if (!string.IsNullOrEmpty(q))
            {
                // Chaque mot doit se retrouver quelque part (n° de commande, e-mail, prénom, œuvre, titre, texte, ville).
                foreach (var word in q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
                {
                    var like = "%" + word.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
                    query = query.Where(r =>
                        EF.Functions.ILike(r.OrderNumber, like) ||
                        EF.Functions.ILike(r.Email, like) ||
                        EF.Functions.ILike(r.AuthorFirstName, like) ||
                        EF.Functions.ILike(r.ArtworkTitle, like) ||
                        EF.Functions.ILike(r.Title ?? "", like) ||
                        EF.Functions.ILike(r.Body, like) ||
                        EF.Functions.ILike(r.City ?? "", like));
                }
            }

            // En attente : la plus ancienne d'abord (premier arrivé, premier relu) ; sinon la plus récente.
            query = s.Status == ReviewStatuses.Pending
                ? query.OrderBy(r => r.UpdatedAt ?? r.CreatedAt).ThenBy(r => r.Id)
                : query.OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt).ThenByDescending(r => r.Id);

            var found = await query.CountAsync(ct);
            var size = Math.Clamp(s.PageSize, 1, 200);
            var page = Math.Max(1, s.Page);
            var items = await query.Include(r => r.Photos).Include(r => r.Reports).AsSplitQuery()
                .Skip((page - 1) * size).Take(size).ToListAsync(ct);
            return new AdminReviewPage(items.Select(ToModel).ToList(), found, stats);
        }

        public async Task<(int Pending, int Reported)> CountToModerateAsync(CancellationToken ct = default)
        {
            var pending = await _context.Reviews.CountAsync(r => r.Status == ReviewStatuses.Pending, ct);
            var reported = await _context.Reviews.CountAsync(r => r.Reports.Any(x => x.HandledAt == null), ct);
            return (pending, reported);
        }

        public async Task<IReadOnlyDictionary<int, ReviewArtworkRef>> ArtworksAsync(IEnumerable<int> artworkIds, CancellationToken ct = default)
        {
            var ids = artworkIds.Distinct().ToList();
            if (ids.Count == 0) return new Dictionary<int, ReviewArtworkRef>();
            var list = await _context.Artworks.AsNoTracking()
                .Where(a => ids.Contains(a.Id))
                .Select(a => new ReviewArtworkRef(a.Id, a.Slug, a.Title, a.ImagePath, a.IsPublished))
                .ToListAsync(ct);
            return list.ToDictionary(a => a.Id);
        }

        // ------------------------------------------------------------------ correspondances

        private static void Copy(ReviewModel m, Review e)
        {
            e.Rating = m.Rating;
            e.Title = m.Title;
            e.Body = m.Body;
            e.AuthorFirstName = m.AuthorFirstName;
            e.AuthorLastInitial = m.AuthorLastInitial;
            e.City = m.City;
            e.PublicationConsent = m.PublicationConsent;
            e.ConsentAt = m.ConsentAt;
            e.Status = m.Status;
            e.RejectReason = m.RejectReason;
            e.RejectNote = m.RejectNote;
            e.ModeratedAt = m.ModeratedAt;
            e.ModeratedBy = m.ModeratedBy;
            e.PublishedAt = m.PublishedAt;
            e.Reply = m.Reply;
            e.ReplyAt = m.ReplyAt;
            e.ReplyBy = m.ReplyBy;
            e.ExperienceAt = m.ExperienceAt;
            e.UpdatedAt = m.UpdatedAt;
        }

        private static Review ToEntity(ReviewModel m)
        {
            var e = new Review
            {
                OrderId = m.OrderId,
                OrderNumber = m.OrderNumber,
                CustomerId = m.CustomerId,
                UserId = m.UserId,
                Email = m.Email,
                ArtworkId = m.ArtworkId,
                ArtworkSlug = m.ArtworkSlug,
                ArtworkTitle = m.ArtworkTitle,
                ArtworkImage = m.ArtworkImage,
                FinishLabel = m.FinishLabel,
                SizeLabel = m.SizeLabel,
                CreatedAt = m.CreatedAt == default ? DateTime.UtcNow : m.CreatedAt,
            };
            Copy(m, e);
            return e;
        }

        private static ReviewPhoto ToEntity(ReviewPhotoModel p) => new()
        {
            Url = p.Url,
            Hidden = p.Hidden,
            SortOrder = p.SortOrder,
            CreatedAt = p.CreatedAt == default ? DateTime.UtcNow : p.CreatedAt,
        };

        private static ReviewReport ToEntity(ReviewReportModel r) => new()
        {
            ReviewId = r.ReviewId,
            Reason = r.Reason,
            Details = r.Details,
            Email = r.Email,
            CreatedAt = r.CreatedAt == default ? DateTime.UtcNow : r.CreatedAt,
        };

        private static ReviewEvent ToEntity(ReviewEventModel ev) => new()
        {
            ReviewId = ev.ReviewId,
            CreatedAt = ev.CreatedAt == default ? DateTime.UtcNow : ev.CreatedAt,
            Action = ev.Action,
            Message = ev.Message,
            Author = ev.Author,
        };

        private static ReviewModel ToModel(Review e) => new()
        {
            Id = e.Id,
            OrderId = e.OrderId,
            OrderNumber = e.OrderNumber,
            CustomerId = e.CustomerId,
            UserId = e.UserId,
            Email = e.Email,
            ArtworkId = e.ArtworkId,
            ArtworkSlug = e.ArtworkSlug,
            ArtworkTitle = e.ArtworkTitle,
            ArtworkImage = e.ArtworkImage,
            FinishLabel = e.FinishLabel,
            SizeLabel = e.SizeLabel,
            Rating = e.Rating,
            Title = e.Title,
            Body = e.Body,
            AuthorFirstName = e.AuthorFirstName,
            AuthorLastInitial = e.AuthorLastInitial,
            City = e.City,
            PublicationConsent = e.PublicationConsent,
            ConsentAt = e.ConsentAt,
            Status = e.Status,
            RejectReason = e.RejectReason,
            RejectNote = e.RejectNote,
            ModeratedAt = e.ModeratedAt,
            ModeratedBy = e.ModeratedBy,
            PublishedAt = e.PublishedAt,
            Reply = e.Reply,
            ReplyAt = e.ReplyAt,
            ReplyBy = e.ReplyBy,
            ExperienceAt = e.ExperienceAt,
            CreatedAt = e.CreatedAt,
            UpdatedAt = e.UpdatedAt,
            Photos = e.Photos.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
                .Select(p => new ReviewPhotoModel { Id = p.Id, ReviewId = p.ReviewId, Url = p.Url, Hidden = p.Hidden, SortOrder = p.SortOrder, CreatedAt = p.CreatedAt }).ToList(),
            Reports = e.Reports.OrderByDescending(r => r.CreatedAt)
                .Select(r => new ReviewReportModel { Id = r.Id, ReviewId = r.ReviewId, Reason = r.Reason, Details = r.Details, Email = r.Email, CreatedAt = r.CreatedAt, HandledAt = r.HandledAt, HandledBy = r.HandledBy, Resolution = r.Resolution }).ToList(),
            Events = e.Events.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                .Select(x => new ReviewEventModel { Id = x.Id, ReviewId = x.ReviewId, CreatedAt = x.CreatedAt, Action = x.Action, Message = x.Message, Author = x.Author }).ToList(),
        };
    }
}
