using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Services.Reviews;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Reviews;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>Formulaire « Donner votre avis » (multipart : champs + nouvelles photos).</summary>
    public class ReviewFormRequest
    {
        public int Rating { get; set; }
        public string? Title { get; set; }
        public string? Body { get; set; }
        public string? City { get; set; }
        public bool Consent { get; set; }
        /// <summary>Photos déjà envoyées à garder (modification).</summary>
        public List<int>? KeepPhotoIds { get; set; }
        /// <summary>Nouvelles photos (WebP préparé par le navigateur).</summary>
        public List<IFormFile>? Photos { get; set; }
    }

    public record ReviewReportRequest(string? Reason, string? Details, string? Email);

    /// <summary>
    /// AVIS CLIENTS, CÔTÉ SITE : liste publique (avis publiés), signalement, et dépôt d'un avis par un acheteur livré —
    /// par le lien signé de l'e-mail (/avis/:jeton) ou depuis l'espace client (/account/commandes/:numero/avis).
    /// </summary>
    [ApiController]
    public class ReviewsController : Controller
    {
        private const long MaxRequestBytes = 35L * 1024 * 1024;   // 3 photos de 10 Mo au plus, et le texte

        private readonly ReviewService _service;
        private readonly IReviewRepository _reviews;
        private readonly IOrderRepository _orders;
        private readonly ICustomerRepository _customers;

        public ReviewsController(ReviewService service, IReviewRepository reviews, IOrderRepository orders, ICustomerRepository customers)
        {
            _service = service;
            _reviews = reviews;
            _orders = orders;
            _customers = customers;
        }

        // ------------------------------------------------------------------ public

        /// <param name="rating">Filtre : 1 à 5 étoiles.</param>
        /// <param name="photos">Filtre : avec photos seulement.</param>
        /// <param name="artwork">Identifiant d'une œuvre (avis de cette œuvre seulement).</param>
        /// <param name="sort">recent (défaut), best, worst.</param>
        [HttpGet("api/reviews")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Avis publiés : résumé (moyenne, répartition), page d'avis, politique de modération")]
        public async Task<IActionResult> List([FromQuery] int? rating, [FromQuery] bool photos = false, [FromQuery] int? artwork = null,
            [FromQuery] string? sort = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 10)
        {
            var result = await _reviews.SearchPublishedAsync(new PublicReviewSearch(rating, photos, artwork, sort ?? "recent", page, pageSize), DateTime.UtcNow);
            var artworks = await _reviews.ArtworksAsync(result.Items.Select(r => r.ArtworkId));
            return Ok(new
            {
                summary = ReviewViews.Summary(result.Summary),
                items = result.Items.Select(r => ReviewViews.Public(r, artworks)),
                found = result.Found,
                page = Math.Max(1, page),
                pageSize = Math.Clamp(pageSize, 1, 50),
                policy = ReviewViews.Policy(),
                reportReasons = ReviewViews.ReportReasons(),
            });
        }

        [HttpPost("api/reviews/{id:int}/report")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Signalement enregistré")]
        [SwaggerResponse(400, "Raison manquante ou message trop long")]
        [SwaggerResponse(404, "Avis introuvable")]
        public async Task<IActionResult> Report(int id, [FromBody] ReviewReportRequest r)
        {
            var result = await _service.ReportAsync(id, r.Reason, r.Details, r.Email);
            return result.Status switch
            {
                OperationStatus.Success => Ok(new { message = "Merci, votre signalement a été transmis à l’équipe Mimiarte." }),
                OperationStatus.NotFound => NotFound(new { message = result.Message }),
                _ => BadRequest(new { message = result.Message }),
            };
        }

        // ------------------------------------------------------------------ lien signé de l'e-mail

        [HttpGet("api/reviews/order/{token}")]
        [AllowAnonymous]
        [SwaggerResponse(200, "Les œuvres de la commande et les avis déjà déposés")]
        [SwaggerResponse(404, "Lien invalide")]
        public async Task<IActionResult> FormByToken(string token)
        {
            NoStore();
            var order = await _service.FindByTokenAsync(token);
            if (order == null) return NotFound(new { message = "Ce lien d’avis n’est pas valide." });
            return Ok(ReviewViews.Form(order, await _service.ItemsAsync(order)));
        }

        [HttpPost("api/reviews/order/{token}/artworks/{artworkId:int}")]
        [AllowAnonymous]
        [RequestSizeLimit(MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
        [SwaggerResponse(200, "Avis enregistré (en attente de relecture)")]
        [SwaggerResponse(400, "Formulaire incomplet ou photo refusée")]
        [SwaggerResponse(404, "Lien invalide ou œuvre absente de la commande")]
        [SwaggerResponse(409, "Commande pas encore livrée")]
        public async Task<IActionResult> SubmitByToken(string token, int artworkId, [FromForm] ReviewFormRequest form)
        {
            NoStore();
            var order = await _service.FindByTokenAsync(token);
            if (order == null) return NotFound(new { message = "Ce lien d’avis n’est pas valide." });
            return await SubmitAsync(order, artworkId, form, "client (lien de l’e-mail)");
        }

        // ------------------------------------------------------------------ espace client

        [HttpGet("api/account/orders/{number}/reviews")]
        [Authorize]
        [SwaggerResponse(200, "Les œuvres de la commande et les avis déjà déposés")]
        [SwaggerResponse(404, "Commande introuvable (ou d'un autre client)")]
        public async Task<IActionResult> MineForm(string number)
        {
            NoStore();
            var order = await OwnOrderAsync(number);
            if (order == null) return NotFound(new { message = "Commande introuvable." });
            return Ok(ReviewViews.Form(order, await _service.ItemsAsync(order)));
        }

        [HttpPost("api/account/orders/{number}/reviews/artworks/{artworkId:int}")]
        [Authorize]
        [RequestSizeLimit(MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
        [SwaggerResponse(200, "Avis enregistré (en attente de relecture)")]
        [SwaggerResponse(400, "Formulaire incomplet ou photo refusée")]
        [SwaggerResponse(404, "Commande introuvable")]
        [SwaggerResponse(409, "Commande pas encore livrée")]
        public async Task<IActionResult> MineSubmit(string number, int artworkId, [FromForm] ReviewFormRequest form)
        {
            NoStore();
            var order = await OwnOrderAsync(number);
            if (order == null) return NotFound(new { message = "Commande introuvable." });
            return await SubmitAsync(order, artworkId, form, "client (espace client)");
        }

        // ------------------------------------------------------------------ outils

        private async Task<IActionResult> SubmitAsync(Order order, int artworkId, ReviewFormRequest form, string author)
        {
            var input = new ReviewInput(form.Rating, form.Title, form.Body, form.City, form.Consent);
            var result = await _service.SubmitAsync(order, artworkId, input, form.KeepPhotoIds ?? new List<int>(),
                form.Photos ?? new List<IFormFile>(), author);
            return result.Status switch
            {
                OperationStatus.Success => Ok(new
                {
                    message = "Merci, votre avis sera publié après relecture.",
                    review = ReviewViews.Author(result.Value!),
                }),
                OperationStatus.NotFound => NotFound(new { message = result.Message }),
                OperationStatus.Conflict => Conflict(new { message = result.Message }),
                _ => BadRequest(new { message = result.Message }),
            };
        }

        /// <summary>Commande du client connecté (mêmes règles que « Mes commandes »), ou null.</summary>
        private async Task<Order?> OwnOrderAsync(string number)
        {
            var identity = User.ToCustomerIdentity();
            if (identity == null) return null;
            var order = await _orders.GetByNumberAsync(number);
            if (order == null) return null;
            var customer = await _customers.SyncAsync(identity);
            var owns = order.UserId == identity.UserId || (order.CustomerId != null && order.CustomerId == customer.Id)
                || (identity.EmailVerified && string.Equals(order.Email, identity.Email, StringComparison.OrdinalIgnoreCase));
            return owns && order.Status != OrderStatuses.PendingPayment ? order : null;
        }

        private void NoStore()
        {
            Response.Headers.CacheControl = "no-store";
            Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        }
    }
}
