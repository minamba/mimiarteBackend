using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Mimiarte.Emails;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// LES SIGNATURES (School IA, sous-onglet « Signatures ») : des modèles qui terminent les messages écrits à un client,
    /// attribués aux comptes de l'équipe ; le nom, le rôle et l'adresse sont ceux de la personne qui écrit.
    /// RÉSERVÉ AU SUPER-ADMIN, comme dans School IA : il décide de ce qui signe au nom de l'entreprise.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Réservé au super-admin")]
    [Route("api/admin/emails/signatures")]
    public class AdminEmailSignaturesController : Controller, IAsyncActionFilter
    {
        /// <param name="Title">Aperçu seulement : la fonction à afficher sous le nom (sinon la vôtre, ou votre rôle).</param>
        /// <param name="Email">Aperçu seulement : l'adresse à afficher (sinon la vôtre).</param>
        /// <param name="ForSupport">Aperçu seulement : au nom de la boîte Support plutôt qu'au vôtre.</param>
        /// <param name="UserId">Aperçu seulement : au nom de ce compte de l'équipe plutôt qu'au vôtre.</param>
        public record SignatureRequest(string? Name, string? Closing, string? FreeLine, string? Phone,
            bool ShowRole, bool ShowEmail, bool ShowSite, string? Color, bool IsDefault,
            string? Title = null, string? Email = null, bool ForSupport = false, string? UserId = null);
        public record AssignRequest(int? SignatureId);
        /// <summary>Ce que la signature affiche pour un compte ou la boîte Support : fonction et adresse (vides : valeurs par défaut).</summary>
        public record DisplayRequest(string? Title, string? Email);

        /// <summary>La clé de la boîte Support dans les routes (« support »), qui n'est l'identifiant d'aucun compte.</summary>
        public const string SupportRouteKey = "support";

        private readonly IEmailRepository _repo;
        private readonly EmailTeamReader _team;
        private readonly IAdminAccessReader _access;
        private readonly SiteUrls _urls;
        private readonly Mimiarte.Api.Services.Mailboxes.MailboxOptions _mailboxes;

        public AdminEmailSignaturesController(IEmailRepository repo, EmailTeamReader team, IAdminAccessReader access, SiteUrls urls,
            Microsoft.Extensions.Options.IOptions<Mimiarte.Api.Services.Mailboxes.MailboxOptions> mailboxes)
        {
            _repo = repo;
            _team = team;
            _access = access;
            _urls = urls;
            _mailboxes = mailboxes.Value;
        }

        /// <summary>Seul le super-admin passe (droits relus en base, comme [RequirePermission]).</summary>
        [NonAction]
        public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var profile = await _access.GetProfileAsync(User, HttpContext.RequestAborted);
            if (profile?.IsSuperAdmin != true)
            {
                context.Result = new ObjectResult(new { code = RequirePermissionAttribute.MissingCode, message = "Les signatures sont réservées au super-admin." })
                { StatusCode = StatusCodes.Status403Forbidden };
                return;
            }
            await next();
        }

        /// <summary>Les modèles, et les comptes de l'équipe à qui en attribuer un.</summary>
        [HttpGet]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            var models = await _repo.GetSignaturesAsync(ct);
            var details = (await _repo.GetAssignmentDetailsAsync(ct)).ToDictionary(a => a.Key);
            var team = await _team.GetTeamAsync(ct);
            var support = details.GetValueOrDefault(MailboxKinds.SupportSignatureKey);
            var s = _mailboxes.Support;
            return Ok(new
            {
                models,
                colors = EmailSignatureRenderer.Colors.Select(c => new { value = c.Value, name = c.Name }),
                titleMaxLength = MailboxRules.TitleMaxLength,
                signers = team.Select(m =>
                {
                    var d = details.GetValueOrDefault(m.UserId);
                    var basic = EmailTeamReader.Identity(m);
                    return new
                    {
                        userId = m.UserId, email = m.Email, firstName = m.FirstName, lastName = m.LastName,
                        roleName = m.Profile.IsSuperAdmin ? "Super-admin" : m.Profile.RoleName, isSuperAdmin = m.Profile.IsSuperAdmin,
                        signatureId = d?.SignatureId,
                        // Ce que la signature affiche : saisi (vide = défaut), et le défaut proposé en grisé.
                        title = d?.Title, defaultTitle = basic.RoleName,
                        displayEmail = d?.Email, defaultEmail = basic.Email,
                    };
                }),
                // LA BOÎTE SUPPORT A SA PROPRE SIGNATURE (demande du propriétaire) : ses réponses la portent.
                support = new
                {
                    address = s.Address, name = s.Name, configured = s.Configured,
                    signatureId = support?.SignatureId,
                    title = support?.Title, defaultTitle = s.DefaultTitle,
                    displayEmail = support?.Email, defaultEmail = s.Address,
                },
            });
        }

        [HttpPost]
        [SwaggerResponse(201, "Modèle créé")]
        public async Task<IActionResult> Create([FromBody] SignatureRequest r, CancellationToken ct)
        {
            var (model, error) = await _repo.SaveSignatureAsync(null, ToInput(r), ct);
            return model == null ? BadRequest(new { message = error ?? "Le modèle n’a pas pu être enregistré." }) : StatusCode(201, model);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] SignatureRequest r, CancellationToken ct)
        {
            var (model, error) = await _repo.SaveSignatureAsync(id, ToInput(r), ct);
            if (model != null) return Ok(model);
            return error == null ? NotFound(new { message = "Modèle introuvable." }) : BadRequest(new { message = error });
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id, CancellationToken ct)
        {
            var (done, error) = await _repo.DeleteSignatureAsync(id, ct);
            if (done) return NoContent();
            return error == null ? NotFound(new { message = "Modèle introuvable." }) : BadRequest(new { message = error });
        }

        /// <summary>Attribue un modèle à un compte, ou à la boîte Support (userId = « support ») ; null : le modèle par défaut.</summary>
        [HttpPut("assign/{userId}")]
        public async Task<IActionResult> Assign(string userId, [FromBody] AssignRequest r, CancellationToken ct)
        {
            var key = await KeyAsync(userId, ct);
            if (key == null) return NotFound(new { message = "Compte introuvable." });
            return await _repo.AssignSignatureAsync(key, r?.SignatureId, ct) ? NoContent() : NotFound(new { message = "Modèle introuvable." });
        }

        /// <summary>
        /// LA FONCTION ET L'ADRESSE AFFICHÉES (demande du propriétaire) : saisies pour un compte ou la boîte Support,
        /// 80 caractères pour la fonction, une adresse e-mail valide ; vides : le rôle et l'adresse du compte (ou du Support).
        /// </summary>
        [HttpPut("display/{userId}")]
        public async Task<IActionResult> Display(string userId, [FromBody] DisplayRequest r, CancellationToken ct)
        {
            var key = await KeyAsync(userId, ct);
            if (key == null) return NotFound(new { message = "Compte introuvable." });
            if (DisplayProblem(r?.Title, r?.Email) is { } problem) return BadRequest(new { message = problem });
            await _repo.SetSignatureDisplayAsync(key, r?.Title, r?.Email, ct);
            return NoContent();
        }

        /// <summary>Les règles de saisie de la fonction et de l'adresse affichées (sans serveur, testables).</summary>
        public static string? DisplayProblem(string? title, string? email)
        {
            if ((title?.Trim().Length ?? 0) > MailboxRules.TitleMaxLength) return $"La fonction tient en {MailboxRules.TitleMaxLength} caractères au plus.";
            if (!string.IsNullOrWhiteSpace(email) && !MailboxRules.IsValidAddress(email)) return "L’adresse affichée n’est pas une adresse e-mail valide.";
            return null;
        }

        /// <summary>La clé d'attribution : la boîte Support, ou un compte de l'équipe existant (sinon null).</summary>
        private async Task<string?> KeyAsync(string userId, CancellationToken ct)
        {
            if (string.Equals(userId, SupportRouteKey, StringComparison.OrdinalIgnoreCase)) return MailboxKinds.SupportSignatureKey;
            return await _team.GetAsync(userId, ct) == null ? null : userId;
        }

        /// <summary>L'aperçu d'un modèle (enregistré ou en cours de saisie), à VOTRE nom.</summary>
        [HttpPost("preview")]
        [Produces("text/html")]
        public async Task<IActionResult> Preview([FromBody] SignatureRequest r, CancellationToken ct)
        {
            if (DisplayProblem(r.Title, r.Email) is { } problem) return BadRequest(new { message = problem });
            EmailSignerIdentity signer;
            if (r.ForSupport)
            {
                var s = _mailboxes.Support;
                signer = EmailComposer.SupportIdentity(s.Name, s.Address, s.DefaultTitle, r.Title, r.Email);
            }
            else
            {
                var userId = string.IsNullOrWhiteSpace(r.UserId) ? User.FindFirst("sub")?.Value : r.UserId;
                var me = userId == null ? null : await _team.GetAsync(userId, ct);
                // L'aperçu « à votre nom » montre la fonction et l'adresse en cours de saisie, sinon celles enregistrées.
                var saved = userId == null ? null : await _repo.GetSignatureDisplayAsync(userId, ct);
                var title = r.Title ?? saved?.Title;
                var email = r.Email ?? saved?.Email;
                // Compte introuvable dans les tables d'identité (base différente, compte absent…) : le nom du jeton de connexion,
                // à défaut « Prénom Nom ». Signalé dans le journal : les autres outils de l'équipe en dépendent aussi.
                if (me == null && userId != null)
                    HttpContext.RequestServices.GetRequiredService<ILogger<AdminEmailSignaturesController>>()
                        .LogWarning("Signature : compte {UserId} introuvable dans identity.AspNetUsers (base de l'API) : nom repris du jeton.", userId);
                signer = me == null
                    ? new EmailSignerIdentity(
                        NonEmpty(User.FindFirst("given_name")?.Value) ?? "Prénom",
                        NonEmpty(User.FindFirst("family_name")?.Value) ?? (NonEmpty(User.FindFirst("given_name")?.Value) != null ? null : "Nom"),
                        MailboxRules.ResolveTitle(title, "Rôle"),
                        MailboxRules.ResolveEmail(email, User.FindFirst("email")?.Value ?? "adresse@mimiarte.com"))
                    : EmailTeamReader.Identity(me, title, email);
            }
            var model = new EmailSignatureModel(0, r.Name ?? string.Empty, r.Closing, r.FreeLine, r.Phone?.Trim(),
                r.ShowRole, r.ShowEmail, r.ShowSite, EmailSignatureRenderer.SafeColor(r.Color), false, 0);
            return Content(EmailLayout.InlineForPreview(EmailSignatureRenderer.Render(model, signer, _urls.Site)), "text/html; charset=utf-8");
        }

        private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        /// <summary>La signature d'un compte, telle que ses destinataires la verront.</summary>
        [HttpGet("signers/{userId}/preview")]
        [Produces("text/html")]
        public async Task<IActionResult> SignerPreview(string userId, CancellationToken ct)
        {
            string html;
            if (string.Equals(userId, SupportRouteKey, StringComparison.OrdinalIgnoreCase))
            {
                var s = _mailboxes.Support;
                var model = await _repo.GetSignatureForUserAsync(MailboxKinds.SupportSignatureKey, ct);
                var d = await _repo.GetSignatureDisplayAsync(MailboxKinds.SupportSignatureKey, ct);
                html = model == null ? EmailLayout.TeamSignOff()
                    : EmailSignatureRenderer.Render(model, EmailComposer.SupportIdentity(s.Name, s.Address, s.DefaultTitle, d?.Title, d?.Email), _urls.Site);
            }
            else
            {
                var member = await _team.GetAsync(userId, ct);
                if (member == null) return NotFound(new { message = "Compte introuvable." });
                var model = await _repo.GetSignatureForUserAsync(userId, ct);
                var d = await _repo.GetSignatureDisplayAsync(userId, ct);
                html = model == null ? EmailLayout.TeamSignOff() : EmailSignatureRenderer.Render(model, EmailTeamReader.Identity(member, d?.Title, d?.Email), _urls.Site);
            }
            return Content(EmailLayout.InlineForPreview(html), "text/html; charset=utf-8");
        }

        private static EmailSignatureInput ToInput(SignatureRequest r) =>
            new(r.Name, r.Closing, r.FreeLine, r.Phone, r.ShowRole, r.ShowEmail, r.ShowSite, r.Color, r.IsDefault);
    }
}
