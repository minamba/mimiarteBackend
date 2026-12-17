using Mimiarte.Api.Services.Reviews;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Reviews;

namespace Mimiarte.Api.ViewModels
{
    /// <summary>Ce que le site et l'admin reçoivent des avis. Jamais d'e-mail ni de nom complet côté public.</summary>
    public static class ReviewViews
    {
        /// <summary>Note moyenne, nombre et répartition 5 → 1.</summary>
        public static object Summary(ReviewSummary s) => new
        {
            average = s.Average,
            count = s.Count,
            distribution = new[] { 5, 4, 3, 2, 1 }.Select(n => new { stars = n, count = s.Distribution.TryGetValue(n, out var c) ? c : 0 }),
        };

        /// <summary>La politique affichée (« Comment les avis sont-ils collectés et modérés ? »).</summary>
        public static object Policy() => new
        {
            moderationDays = ReviewRules.ModerationBusinessDays,
            retentionYears = ReviewRules.RetentionYears,
            minBody = ReviewRules.MinBody,
            maxBody = ReviewRules.MaxBody,
            maxTitle = ReviewRules.MaxTitle,
            maxPhotos = ReviewRules.MaxPhotos,
        };

        /// <summary>Un avis publié, tel que le public le voit.</summary>
        public static object Public(Review r, IReadOnlyDictionary<int, ReviewArtworkRef> artworks)
        {
            artworks.TryGetValue(r.ArtworkId, out var art);
            return new
            {
                id = r.Id,
                rating = r.Rating,
                title = r.Title,
                body = r.Body,
                author = r.AuthorDisplay,
                city = r.City,
                createdAt = r.CreatedAt,
                updatedAt = r.UpdatedAt,
                experienceAt = r.ExperienceAt,
                verified = true,
                artwork = new
                {
                    id = r.ArtworkId,
                    slug = art?.Published == true ? art.Slug : null,
                    title = art?.Title ?? r.ArtworkTitle,
                    image = art?.Image ?? r.ArtworkImage,
                },
                finishLabel = r.FinishLabel,
                photos = r.Photos.Where(p => !p.Hidden).Select(p => new { id = p.Id, url = p.Url }),
                reply = r.Reply == null ? null : new { text = r.Reply, at = r.ReplyAt },
            };
        }

        /// <summary>Son propre avis, pour l'auteur (statut et motif de refus compris).</summary>
        public static object Author(Review r) => new
        {
            id = r.Id,
            status = r.Status,
            statusLabel = ReviewStatuses.Label(r.Status),
            rating = r.Rating,
            title = r.Title,
            body = r.Body,
            city = r.City,
            author = r.AuthorDisplay,
            createdAt = r.CreatedAt,
            updatedAt = r.UpdatedAt,
            publishedAt = r.PublishedAt,
            rejectReason = r.Status == ReviewStatuses.Rejected ? ReviewRejectReasons.Find(r.RejectReason)?.AuthorText ?? ReviewRejectReasons.Label(r.RejectReason) : null,
            rejectNote = r.Status == ReviewStatuses.Rejected ? r.RejectNote : null,
            photos = r.Photos.Select(p => new { id = p.Id, url = p.Url, hidden = p.Hidden }),
            reply = r.Reply == null ? null : new { text = r.Reply, at = r.ReplyAt },
        };

        /// <summary>La page « Donner votre avis » d'une commande : une entrée par œuvre.</summary>
        public static object Form(Order o, IReadOnlyList<ReviewableItem> items)
        {
            var why = ReviewRules.CannotReview(o);
            return new
            {
                orderNumber = o.Number,
                firstName = o.FirstName,
                author = ReviewRules.DisplayName(o.FirstName, ReviewRules.Initial(o.LastName)),
                city = o.City,
                deliveredAt = o.DeliveredAt,
                canReview = why == null,
                reason = why,
                items = items.Select(x => new
                {
                    artworkId = x.Item.ArtworkId,
                    slug = x.Item.ArtworkSlug,
                    title = x.Item.ArtworkTitle,
                    image = x.Item.ArtworkImage,
                    finishLabel = x.Item.FinishLabel,
                    sizeLabel = x.Item.SizeLabel,
                    review = x.Review == null ? null : Author(x.Review),
                }),
                policy = Policy(),
            };
        }

        /// <summary>Ligne de la liste admin.</summary>
        public static object AdminRow(Review r) => new
        {
            id = r.Id,
            status = r.Status,
            statusLabel = ReviewStatuses.Label(r.Status),
            rating = r.Rating,
            title = r.Title,
            excerpt = r.Body.Length > 180 ? r.Body[..180] + "…" : r.Body,
            author = r.AuthorDisplay,
            email = r.Email,
            city = r.City,
            orderId = r.OrderId,
            orderNumber = r.OrderNumber,
            artworkTitle = r.ArtworkTitle,
            artworkImage = r.ArtworkImage,
            photoCount = r.Photos.Count,
            openReports = r.OpenReports,
            hasReply = r.Reply != null,
            createdAt = r.CreatedAt,
            updatedAt = r.UpdatedAt,
        };

        /// <summary>Fiche complète pour l'équipe : texte, photos, commande et client, signalements, historique.</summary>
        public static object Admin(Review r, Order? o) => new
        {
            id = r.Id,
            status = r.Status,
            statusLabel = ReviewStatuses.Label(r.Status),
            rating = r.Rating,
            title = r.Title,
            body = r.Body,
            author = r.AuthorDisplay,
            city = r.City,
            consent = r.PublicationConsent,
            consentAt = r.ConsentAt,
            createdAt = r.CreatedAt,
            updatedAt = r.UpdatedAt,
            publishedAt = r.PublishedAt,
            experienceAt = r.ExperienceAt,
            moderatedAt = r.ModeratedAt,
            moderatedBy = r.ModeratedBy,
            rejectReason = r.RejectReason,
            rejectReasonLabel = r.RejectReason == null ? null : ReviewRejectReasons.Label(r.RejectReason),
            rejectNote = r.RejectNote,
            reply = r.Reply == null ? null : new { text = r.Reply, at = r.ReplyAt, by = r.ReplyBy },
            artwork = new { id = r.ArtworkId, slug = r.ArtworkSlug, title = r.ArtworkTitle, image = r.ArtworkImage, finishLabel = r.FinishLabel, sizeLabel = r.SizeLabel },
            order = new
            {
                id = r.OrderId,
                number = r.OrderNumber,
                status = o?.Status,
                statusLabel = o == null ? null : OrderStatuses.Label(o.Status),
                deliveredAt = o?.DeliveredAt,
            },
            customer = new
            {
                id = r.CustomerId,
                email = r.Email,
                name = o?.FullName,
                guest = r.UserId == null,
            },
            photos = r.Photos.Select(p => new { id = p.Id, url = p.Url, hidden = p.Hidden }),
            reports = r.Reports.Select(x => new
            {
                id = x.Id,
                reason = x.Reason,
                reasonLabel = ReviewReportReasons.Label(x.Reason),
                details = x.Details,
                email = x.Email,
                createdAt = x.CreatedAt,
                handledAt = x.HandledAt,
                handledBy = x.HandledBy,
                resolution = x.Resolution,
            }),
            events = r.Events.Select(e => new { id = e.Id, createdAt = e.CreatedAt, action = e.Action, message = e.Message, author = e.Author }),
        };

        public static object RejectReasons() => ReviewRejectReasons.All.Select(r => new { code = r.Code, label = r.Label });

        public static object ReportReasons() => ReviewReportReasons.All.Select(r => new { code = r.Code, label = r.Label });
    }
}
