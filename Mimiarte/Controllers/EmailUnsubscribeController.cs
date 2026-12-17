using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// LA DÉSINSCRIPTION DES OFFRES, SANS CONNEXION (School IA, Desabonnement) — route publique à jeton signé.
    /// OUVRIR LA PAGE NE DÉSINSCRIT PAS : c'est le bouton (les antivirus des messageries ouvrent les liens avant le client).
    /// Le lien « en un clic » des messageries (List-Unsubscribe-Post, RFC 8058) désinscrit directement.
    /// Chaque retrait est inscrit au journal des consentements avec la source « desinscription ».
    /// « Je me suis trompé » : réinscription possible 30 minutes, seulement depuis la page qui vient de désinscrire.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/emails/unsubscribe")]
    public class EmailUnsubscribeController : Controller
    {
        public record TokenRequest(string? Token);
        public record UndoRequest(string? Token, string? UndoToken);

        private static readonly TimeSpan UndoValidity = TimeSpan.FromMinutes(30);

        private readonly IEmailRepository _repo;
        private readonly UnsubscribeLinks _links;
        private readonly ILogger<EmailUnsubscribeController> _logger;
        private readonly Mimiarte.Api.Services.Notifications.TeamNotifications _team;

        public EmailUnsubscribeController(IEmailRepository repo, UnsubscribeLinks links, ILogger<EmailUnsubscribeController> logger,
            Mimiarte.Api.Services.Notifications.TeamNotifications team)
        {
            _team = team;
            _repo = repo;
            _links = links;
            _logger = logger;
        }

        /// <summary>L'état du client de ce lien (adresse masquée).</summary>
        [HttpGet]
        [SwaggerResponse(200, "État de l'inscription aux offres")]
        [SwaggerResponse(400, "Lien invalide")]
        public async Task<IActionResult> Get([FromQuery] string? token, CancellationToken ct)
        {
            var c = await ReadAsync(token, ct);
            if (c == null) return BadRequest(new { message = "Ce lien de désinscription n’est pas valide." });
            return Ok(new { subscribed = c.OffersEmail, email = Mask(c.Email) });
        }

        [HttpPost]
        public async Task<IActionResult> Unsubscribe([FromBody] TokenRequest r, CancellationToken ct)
        {
            var c = await ReadAsync(r?.Token, ct);
            if (c?.CustomerId is not int id) return BadRequest(new { message = "Ce lien de désinscription n’est pas valide." });
            await _repo.SetOffersEmailAsync(id, false, ConsentSources.Unsubscribe, ct);
            _logger.LogInformation("Client {Id} désinscrit des offres (lien d'e-mail).", id);
            if (c.OffersEmail) _team.OffersChanged(c.FirstName, c.LastName, c.Email, false, "lien de désinscription d’un e-mail", id);
            return Ok(new { subscribed = false, undoToken = _links.Tokens!.CreateUndo(id, DateTime.UtcNow, UndoValidity) });
        }

        /// <summary>« Je me suis trompé » : seulement avec le jeton d'annulation remis par la désinscription (30 min).</summary>
        [HttpPost("undo")]
        public async Task<IActionResult> Undo([FromBody] UndoRequest r, CancellationToken ct)
        {
            var c = await ReadAsync(r?.Token, ct);
            if (c?.CustomerId is not int id) return BadRequest(new { message = "Ce lien de désinscription n’est pas valide." });
            if (!_links.Tokens!.UndoIsValid(r!.UndoToken, id, DateTime.UtcNow))
                return StatusCode(403, new { message = "Le délai est dépassé : réinscrivez-vous depuis votre espace client (Préférences)." });
            await _repo.SetOffersEmailAsync(id, true, ConsentSources.Unsubscribe, ct);
            _team.OffersChanged(c.FirstName, c.LastName, c.Email, true, "« Je me suis trompé » après une désinscription", id);
            return Ok(new { subscribed = true });
        }

        /// <summary>Désinscription en un clic par la messagerie (List-Unsubscribe-Post). Toujours 200 : rien n'est révélé.</summary>
        [HttpPost("one-click")]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> OneClick([FromQuery] string? token, CancellationToken ct)
        {
            var c = await ReadAsync(token, ct);
            if (c?.CustomerId is int id)
            {
                await _repo.SetOffersEmailAsync(id, false, ConsentSources.Unsubscribe, ct);
                _logger.LogInformation("Client {Id} désinscrit des offres (en un clic, messagerie).", id);
                if (c.OffersEmail) _team.OffersChanged(c.FirstName, c.LastName, c.Email, false, "désinscription en un clic depuis sa messagerie", id);
            }
            return Ok();
        }

        private async Task<Mimiarte.Domain.Emails.EmailCandidate?> ReadAsync(string? token, CancellationToken ct)
        {
            if (_links.Tokens?.Read(token) is not int id) return null;
            return await _repo.GetCustomerAsync(id, ct);
        }

        /// <summary>« c•••••@exemple.fr » : la page confirme de quelle adresse il s'agit sans l'afficher en entier.</summary>
        public static string Mask(string email)
        {
            var at = email.IndexOf('@');
            if (at <= 0) return "•••";
            return email[0] + new string('•', Math.Clamp(at - 1, 2, 6)) + email[at..];
        }
    }
}
