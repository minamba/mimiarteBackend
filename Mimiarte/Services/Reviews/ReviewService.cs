using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Reviews;

namespace Mimiarte.Api.Services.Reviews
{
    /// <summary>Réglages des avis (section « Reviews »). Aucun secret.</summary>
    public class ReviewOptions
    {
        public const string Section = "Reviews";

        /// <summary>Prévenir l'équipe (EmailSettings:RecipientEmail) quand un avis attend la modération ou est signalé.</summary>
        public bool NotifyTeam { get; set; } = true;
    }

    /// <summary>Une œuvre de la commande à noter, et l'avis déjà déposé (ou null).</summary>
    public record ReviewableItem(OrderItem Item, Review? Review);

    /// <summary>
    /// LES AVIS CLIENTS (art. L111-7-2 et D111-16 s. du Code de la consommation) :
    /// - seul un VRAI ACHETEUR dépose un avis : commande LIVRÉE, ouverte par le lien signé de l'e-mail ou par l'espace client ;
    /// - un avis par œuvre et par commande ; l'auteur le modifie quand il veut, et une modification le REPASSE EN MODÉRATION ;
    /// - MODÉRATION AVANT PUBLICATION, refus seulement pour un motif de la liste (jamais parce que l'avis est négatif),
    ///   motif communiqué à l'auteur sur sa page d'avis ;
    /// - aucune contrepartie : rien n'est offert contre un avis.
    /// </summary>
    public class ReviewService
    {
        public const string PhotoFolder = "avis";

        private readonly IReviewRepository _reviews;
        private readonly IOrderRepository _orders;
        private readonly IFileStorageService _files;
        private readonly IEmailService _email;
        private readonly SiteUrls _urls;
        private readonly ReviewOptions _options;
        private readonly ILogger<ReviewService> _logger;
        private readonly Mimiarte.Api.Services.Notifications.TeamNotifications? _team;

        public ReviewService(IReviewRepository reviews, IOrderRepository orders, IFileStorageService files, IEmailService email,
            SiteUrls urls, IOptions<ReviewOptions> options, ILogger<ReviewService> logger,
            Mimiarte.Api.Services.Notifications.TeamNotifications? team = null)
        {
            _team = team;   // groupe Telegram « Avis » (facultatif pour les tests)
            _reviews = reviews;
            _orders = orders;
            _files = files;
            _email = email;
            _urls = urls;
            _options = options.Value;
            _logger = logger;
        }

        // ================================================================== accès de l'auteur

        /// <summary>La commande d'un lien « Donner mon avis », ou null si le jeton est faux, abîmé ou d'une autre commande.</summary>
        public async Task<Order?> FindByTokenAsync(string? token)
        {
            var number = ReviewLinks.OrderNumberOf(token);
            if (number == null) return null;
            var order = await _orders.GetByNumberAsync(number);
            if (order == null || !ReviewLinks.Matches(token, order.Number, order.TrackingToken)) return null;
            return order;
        }

        /// <summary>Les œuvres de la commande (une par œuvre, même achetée en deux finitions) et leur avis.</summary>
        public async Task<IReadOnlyList<ReviewableItem>> ItemsAsync(Order order, CancellationToken ct = default)
        {
            var reviews = await _reviews.ListForOrderAsync(order.Id, ct);
            return order.Items
                .GroupBy(i => i.ArtworkId)
                .Select(g => new ReviewableItem(g.First(), reviews.FirstOrDefault(r => r.ArtworkId == g.Key)))
                .ToList();
        }

        /// <summary>
        /// Dépose ou modifie l'avis d'une œuvre de la commande. <paramref name="keepPhotoIds"/> : photos déjà envoyées à garder ;
        /// <paramref name="newPhotos"/> : nouvelles photos (WebP préparé par le navigateur ; le format réel est vérifié ici).
        /// </summary>
        public async Task<OperationResult<Review>> SubmitAsync(Order order, int artworkId, ReviewInput input,
            IReadOnlyCollection<int> keepPhotoIds, IReadOnlyList<IFormFile> newPhotos, string author, CancellationToken ct = default)
        {
            if (ReviewRules.CannotReview(order) is { } why) return OperationResult<Review>.Conflict(why);
            var item = order.Items.FirstOrDefault(i => i.ArtworkId == artworkId);
            if (item == null) return OperationResult<Review>.NotFound("Cette œuvre ne fait pas partie de la commande.");

            var (clean, error) = ReviewRules.Validate(input);
            if (clean == null) return OperationResult<Review>.Invalid(error!);

            var existing = (await _reviews.ListForOrderAsync(order.Id, ct)).FirstOrDefault(r => r.ArtworkId == artworkId);
            var kept = existing?.Photos.Where(p => keepPhotoIds.Contains(p.Id)).ToList() ?? new List<ReviewPhoto>();
            if (kept.Count + newPhotos.Count > ReviewRules.MaxPhotos)
                return OperationResult<Review>.Invalid($"Vous pouvez joindre {ReviewRules.MaxPhotos} photos au plus.");

            // Nouvelles photos : format réel vérifié (JPEG, PNG, WebP), 10 Mo au plus, enregistrées hors de l'Api.
            var saved = new List<string>();
            try
            {
                foreach (var f in newPhotos) saved.Add(await _files.SaveImageAsync(f, PhotoFolder));
            }
            catch (ImageValidationException ex)
            {
                saved.ForEach(_files.DeleteImage);
                return OperationResult<Review>.Invalid($"Photo refusée : {ex.Message}");
            }

            var now = DateTime.UtcNow;
            var order_ = 0;
            var photos = kept.Select(p => { p.SortOrder = order_++; return p; }).ToList();
            photos.AddRange(saved.Select(url => new ReviewPhoto { Url = url, SortOrder = order_++, CreatedAt = now }));

            Review result;
            if (existing == null)
            {
                var review = new Review
                {
                    OrderId = order.Id,
                    OrderNumber = order.Number,
                    CustomerId = order.CustomerId,
                    UserId = order.UserId,
                    Email = order.Email,
                    ArtworkId = item.ArtworkId,
                    ArtworkSlug = item.ArtworkSlug,
                    ArtworkTitle = item.ArtworkTitle,
                    ArtworkImage = item.ArtworkImage,
                    FinishLabel = item.FinishLabel,
                    SizeLabel = item.SizeLabel,
                    AuthorFirstName = Truncate(order.FirstName.Trim(), 100),
                    AuthorLastInitial = ReviewRules.Initial(order.LastName),
                    ExperienceAt = order.DeliveredAt,
                    CreatedAt = now,
                    Status = ReviewStatuses.Pending,
                    Photos = photos,
                };
                Apply(review, clean, now);
                review.Events.Add(Log(0, now, "depose", $"Avis déposé ({Stars(clean.Rating)}){PhotoNote(saved.Count)}.", author));
                var created = await _reviews.CreateAsync(review, ct);
                if (created == null)
                {
                    saved.ForEach(_files.DeleteImage);
                    return OperationResult<Review>.Conflict("Un avis existe déjà pour cette œuvre : rechargez la page pour le modifier.");
                }
                result = created;
            }
            else
            {
                var removed = existing.Photos.Where(p => !keepPhotoIds.Contains(p.Id)).ToList();
                var wasPublished = existing.Status == ReviewStatuses.Published;
                Apply(existing, clean, now);
                existing.Photos = photos;
                existing.UpdatedAt = now;
                // MODIFIÉ = RELU À NOUVEAU : un avis publié disparaît du site jusqu'à la nouvelle relecture.
                existing.Status = ReviewRules.StatusAfterAuthorEdit(existing.Status);
                existing.RejectReason = null;
                existing.RejectNote = null;
                existing.Events.Add(Log(existing.Id, now, "modifie", wasPublished
                    ? "Avis modifié par l’auteur après publication : repassé en modération."
                    : $"Avis modifié par l’auteur ({Stars(clean.Rating)}).", author));
                await _reviews.UpdateAsync(existing, ct);
                removed.ForEach(p => _files.DeleteImage(p.Url));
                result = (await _reviews.GetByIdAsync(existing.Id, ct))!;
            }

            await NotifyTeamAsync(
                existing == null ? $"Nouvel avis à modérer — {result.ArtworkTitle}" : $"Avis modifié à relire — {result.ArtworkTitle}",
                result, existing == null ? "Un client a déposé un avis : il attend votre relecture." : "Un client a modifié son avis : il attend une nouvelle relecture.");
            return OperationResult<Review>.Ok(result);
        }

        private static void Apply(Review r, ReviewInput clean, DateTime now)
        {
            r.Rating = clean.Rating;
            r.Title = clean.Title;
            r.Body = clean.Body!;
            r.City = clean.City;
            r.PublicationConsent = true;
            r.ConsentAt = now;
        }

        // ================================================================== public

        /// <summary>Signalement d'un avis publié par un visiteur (visible dans l'admin).</summary>
        public async Task<OperationResult<bool>> ReportAsync(int reviewId, string? reason, string? details, string? email, CancellationToken ct = default)
        {
            var review = await _reviews.GetByIdAsync(reviewId, ct);
            if (review == null || review.Status != ReviewStatuses.Published) return OperationResult<bool>.NotFound("Avis introuvable.");
            if (!ReviewReportReasons.IsKnown(reason)) return OperationResult<bool>.Invalid("Choisissez la raison du signalement.");
            var text = ReviewRules.Normalize(details);
            if (text.Length > ReviewRules.MaxReportDetails) return OperationResult<bool>.Invalid($"Votre message ne peut pas dépasser {ReviewRules.MaxReportDetails} caractères.");
            if (reason == "autre" && text.Length < 5) return OperationResult<bool>.Invalid("Précisez la raison du signalement.");
            var mail = (email ?? string.Empty).Trim();
            if (mail.Length > 0 && (mail.Length > 256 || !mail.Contains('@') || mail.Contains(' ')))
                return OperationResult<bool>.Invalid("Adresse e-mail invalide.");

            var now = DateTime.UtcNow;
            await _reviews.AddReportAsync(
                new ReviewReport { ReviewId = reviewId, Reason = reason!, Details = text.Length == 0 ? null : text, Email = mail.Length == 0 ? null : mail, CreatedAt = now },
                Log(reviewId, now, "signale", $"Avis signalé : {ReviewReportReasons.Label(reason)}.", "visiteur"), ct);
            await NotifyTeamAsync($"Avis signalé — {review.ArtworkTitle}", review, $"Un visiteur a signalé cet avis : {ReviewReportReasons.Label(reason)}.");
            return OperationResult<bool>.Ok(true);
        }

        // ================================================================== modération (admin)

        public Task<OperationResult<Review>> PublishAsync(int id, string author) => ModerateAsync(id, r =>
        {
            if (r.Status == ReviewStatuses.Published) return "Cet avis est déjà publié.";
            if (!r.PublicationConsent) return "L’auteur n’a pas donné son consentement à la publication.";
            var now = DateTime.UtcNow;
            r.Status = ReviewStatuses.Published;
            r.PublishedAt = now;
            r.ModeratedAt = now;
            r.ModeratedBy = author;
            r.RejectReason = null;
            r.RejectNote = null;
            r.Events.Add(Log(r.Id, now, "publie", "Avis publié.", author));
            return null;
        });

        /// <summary>Refus : UNIQUEMENT pour un motif de la liste (jamais parce que l'avis est négatif).</summary>
        public Task<OperationResult<Review>> RejectAsync(int id, string? reason, string? note, string author) => ModerateAsync(id, r =>
        {
            var found = ReviewRejectReasons.Find(reason);
            if (found == null) return "Choisissez un motif de refus dans la liste. Un avis ne peut jamais être refusé parce qu’il est négatif.";
            var text = ReviewRules.Normalize(note);
            if (text.Length > 500) return "La précision ne peut pas dépasser 500 caractères.";
            var now = DateTime.UtcNow;
            r.Status = ReviewStatuses.Rejected;
            r.RejectReason = found.Code;
            r.RejectNote = text.Length == 0 ? null : text;
            r.ModeratedAt = now;
            r.ModeratedBy = author;
            r.Events.Add(Log(r.Id, now, "refuse", $"Avis non publié : {found.Label}{(text.Length > 0 ? $" — {text}" : "")}.", author));
            return null;
        });

        /// <summary>Réponse publique de Mimiarte sous l'avis (vide : la réponse est retirée).</summary>
        public Task<OperationResult<Review>> ReplyAsync(int id, string? text, string author) => ModerateAsync(id, r =>
        {
            var reply = ReviewRules.Normalize(text);
            if (reply.Length > ReviewRules.MaxReply) return $"La réponse ne peut pas dépasser {ReviewRules.MaxReply} caractères.";
            var now = DateTime.UtcNow;
            if (reply.Length == 0)
            {
                if (r.Reply == null) return "Écrivez votre réponse.";
                r.Reply = null;
                r.ReplyAt = null;
                r.ReplyBy = null;
                r.Events.Add(Log(r.Id, now, "reponse", "Réponse de Mimiarte retirée.", author));
                return null;
            }
            r.Events.Add(Log(r.Id, now, "reponse", r.Reply == null ? "Réponse de Mimiarte publiée." : "Réponse de Mimiarte modifiée.", author));
            r.Reply = reply;
            r.ReplyAt = now;
            r.ReplyBy = author;
            return null;
        });

        public Task<OperationResult<Review>> SetPhotoHiddenAsync(int id, int photoId, bool hidden, string author) => ModerateAsync(id, r =>
        {
            var photo = r.Photos.FirstOrDefault(p => p.Id == photoId);
            if (photo == null) return "Photo introuvable.";
            if (photo.Hidden == hidden) return null;
            photo.Hidden = hidden;
            r.Events.Add(Log(r.Id, DateTime.UtcNow, hidden ? "photo_masquee" : "photo_affichee",
                hidden ? $"Photo {photo.SortOrder + 1} masquée." : $"Photo {photo.SortOrder + 1} de nouveau affichée.", author));
            return null;
        });

        /// <summary>Signalement traité (l'avis est maintenu ; pour le retirer, le refuser avec un motif).</summary>
        public Task<OperationResult<Review>> ResolveReportAsync(int id, int reportId, string? resolution, string author) => ModerateAsync(id, r =>
        {
            var report = r.Reports.FirstOrDefault(x => x.Id == reportId);
            if (report == null) return "Signalement introuvable.";
            if (report.HandledAt != null) return "Ce signalement est déjà traité.";
            var text = ReviewRules.Normalize(resolution);
            if (text.Length > 500) return "La note ne peut pas dépasser 500 caractères.";
            var now = DateTime.UtcNow;
            report.HandledAt = now;
            report.HandledBy = author;
            report.Resolution = text.Length == 0 ? "Traité" : text;
            r.Events.Add(Log(r.Id, now, "signalement_traite", $"Signalement « {ReviewReportReasons.Label(report.Reason)} » traité : {report.Resolution}.", author));
            return null;
        });

        private async Task<OperationResult<Review>> ModerateAsync(int id, Func<Review, string?> change)
        {
            var review = await _reviews.GetByIdAsync(id);
            if (review == null) return OperationResult<Review>.NotFound("Avis introuvable.");
            var error = change(review);
            if (error != null) return OperationResult<Review>.Invalid(error);
            await _reviews.UpdateAsync(review);
            return OperationResult<Review>.Ok((await _reviews.GetByIdAsync(id))!);
        }

        // ================================================================== outils

        private async Task NotifyTeamAsync(string subject, Review r, string intro)
        {
            // Groupe Telegram « Avis » : tout le détail pour relire sans ouvrir l'admin.
            _team?.Send(Mimiarte.Telegram.TelegramChannels.Reviews,
                Mimiarte.Telegram.Tg.Title("⭐", subject)
                + Mimiarte.Telegram.Tg.Line("Note", Stars(r.Rating))
                + Mimiarte.Telegram.Tg.Line("Œuvre", $"{r.ArtworkTitle}{(r.FinishLabel != null ? $" — {r.FinishLabel}" : "")}{(r.SizeLabel != null ? $" · {r.SizeLabel}" : "")}")
                + Mimiarte.Telegram.Tg.Line("Auteur", $"{r.AuthorFirstName} {r.AuthorLastInitial}".Trim() + (r.City != null ? $" ({r.City})" : ""))
                + Mimiarte.Telegram.Tg.Line("E-mail", r.Email)
                + Mimiarte.Telegram.Tg.Line("Commande", r.OrderNumber)
                + Mimiarte.Telegram.Tg.Line("Photos", r.Photos.Count > 0 ? r.Photos.Count.ToString() : null)
                + Mimiarte.Telegram.Tg.Line("Date", Mimiarte.Telegram.Tg.Date(r.UpdatedAt ?? r.CreatedAt))
                + (string.IsNullOrWhiteSpace(r.Title) ? "" : $"\n\n<b>« {Mimiarte.Telegram.Tg.E(r.Title)} »</b>")
                + Mimiarte.Telegram.Tg.Block(r.Body, 1200)
                + Mimiarte.Telegram.Tg.Link("Relire et publier l’avis", $"{_urls.Site}/admin/avis/{r.Id}"));
            if (!_options.NotifyTeam) return;
            try
            {
                var rows = EmailService.Row("Avis", intro)
                    + EmailService.Row("Œuvre", r.ArtworkTitle)
                    + EmailService.Row("Note", Stars(r.Rating))
                    + EmailService.Row("Auteur", $"{r.AuthorDisplay} — commande {r.OrderNumber}")
                    + EmailService.Row("Extrait", r.Body.Length > 280 ? r.Body[..280] + "…" : r.Body)
                    + EmailService.RowLink("Admin", $"{_urls.Site}/admin/avis/{r.Id}", "Relire l’avis");
                await _email.SendEmailAsync(subject, EmailService.BuildHtml(subject, rows));
            }
            catch (Exception ex)
            {
                // Une notification qui échoue ne bloque jamais l'avis : il reste visible dans Admin › Avis.
                _logger.LogWarning(ex, "Notification d’avis non envoyée ({Subject}).", subject);
            }
        }

        private static ReviewEvent Log(int reviewId, DateTime at, string action, string message, string author) =>
            new() { ReviewId = reviewId, CreatedAt = at, Action = action, Message = Truncate(message, 1000), Author = Truncate(author, 256) };

        private static string Stars(int rating) => rating <= 1 ? "1 étoile" : $"{rating} étoiles";

        private static string PhotoNote(int count) => count switch { 0 => "", 1 => ", 1 photo", _ => $", {count} photos" };

        private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
    }
}
