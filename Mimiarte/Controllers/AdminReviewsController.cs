using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Reviews;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Reviews;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    public record ReviewRejectRequest(string? Reason, string? Note);
    public record ReviewReplyRequest(string? Text);
    public record ReviewPhotoRequest(bool Hidden);
    public record ReviewReportResolveRequest(string? Resolution);

    /// <summary>
    /// Admin · Avis (droit « avis ») : chiffres, liste filtrée, fiche, et modération — publier, refuser avec un motif de
    /// la liste (jamais parce que l'avis est négatif), répondre publiquement, masquer une photo, traiter un signalement.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Avis)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Droit « Avis » requis")]
    [Route("api/admin/reviews")]
    public class AdminReviewsController : Controller
    {
        private readonly IReviewRepository _reviews;
        private readonly IOrderRepository _orders;
        private readonly ReviewService _service;

        public AdminReviewsController(IReviewRepository reviews, IOrderRepository orders, ReviewService service)
        {
            _reviews = reviews;
            _orders = orders;
            _service = service;
        }

        /// <param name="status">en_attente, publie, refuse, signale (absent : tous).</param>
        /// <param name="rating">1 à 5.</param>
        /// <param name="q">N° de commande, e-mail, prénom, œuvre, texte ou ville.</param>
        [HttpGet]
        [SwaggerResponse(200, "Une page d'avis, le nombre trouvé, les chiffres d'ensemble et les motifs de refus")]
        public async Task<IActionResult> Search([FromQuery] string? status, [FromQuery] int? rating, [FromQuery] string? q,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 30)
        {
            var result = await _reviews.SearchAdminAsync(new AdminReviewSearch(status, rating, q, page, pageSize), DateTime.UtcNow);
            var s = result.Stats;
            return Ok(new
            {
                items = result.Items.Select(ReviewViews.AdminRow),
                found = result.Found,
                page = Math.Max(1, page),
                pageSize = Math.Clamp(pageSize, 1, 200),
                stats = new { average = s.Average, published = s.Published, pending = s.Pending, reported = s.Reported, rejected = s.Rejected },
                rejectReasons = ReviewViews.RejectReasons(),
            });
        }

        [HttpGet("counts")]
        [SwaggerResponse(200, "Compteur du menu : avis à modérer et signalés")]
        public async Task<IActionResult> Counts()
        {
            var (pending, reported) = await _reviews.CountToModerateAsync();
            return Ok(new { pending, reported, toModerate = pending + reported });
        }

        [HttpGet("{id:int}")]
        [SwaggerResponse(200, "Fiche complète de l'avis")]
        [SwaggerResponse(404, "Avis introuvable")]
        public async Task<IActionResult> Get(int id)
        {
            var review = await _reviews.GetByIdAsync(id);
            if (review == null) return NotFound(new { message = "Avis introuvable." });
            return Ok(await ViewAsync(review));
        }

        [HttpPost("{id:int}/publish")]
        [SwaggerResponse(200, "Avis publié")]
        public Task<IActionResult> Publish(int id) => Act(_service.PublishAsync(id, User.Author()));

        [HttpPost("{id:int}/reject")]
        [SwaggerResponse(200, "Avis non publié, motif communiqué à l'auteur")]
        public Task<IActionResult> Reject(int id, [FromBody] ReviewRejectRequest r) => Act(_service.RejectAsync(id, r.Reason, r.Note, User.Author()));

        [HttpPut("{id:int}/reply")]
        [SwaggerResponse(200, "Réponse publique enregistrée (vide : retirée)")]
        public Task<IActionResult> Reply(int id, [FromBody] ReviewReplyRequest r) => Act(_service.ReplyAsync(id, r.Text, User.Author()));

        [HttpPut("{id:int}/photos/{photoId:int}")]
        [SwaggerResponse(200, "Photo masquée ou réaffichée")]
        public Task<IActionResult> Photo(int id, int photoId, [FromBody] ReviewPhotoRequest r) => Act(_service.SetPhotoHiddenAsync(id, photoId, r.Hidden, User.Author()));

        [HttpPost("{id:int}/reports/{reportId:int}/resolve")]
        [SwaggerResponse(200, "Signalement traité")]
        public Task<IActionResult> Resolve(int id, int reportId, [FromBody] ReviewReportResolveRequest r)
            => Act(_service.ResolveReportAsync(id, reportId, r.Resolution, User.Author()));

        private async Task<object> ViewAsync(Review r)
        {
            var order = await _orders.GetByIdAsync(r.OrderId);
            return new { review = ReviewViews.Admin(r, order), rejectReasons = ReviewViews.RejectReasons() };
        }

        private async Task<IActionResult> Act(Task<OperationResult<Review>> action)
        {
            var result = await action;
            return result.Status switch
            {
                OperationStatus.Success => Ok(await ViewAsync(result.Value!)),
                OperationStatus.NotFound => NotFound(new { message = result.Message }),
                _ => BadRequest(new { message = result.Message }),
            };
        }
    }
}
