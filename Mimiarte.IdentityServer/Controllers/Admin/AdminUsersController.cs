using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;
using Mimiarte.Security;
using IdentityRoles = Mimiarte.IdentityServer.Security.Roles;

namespace Mimiarte.IdentityServer.Controllers.Admin
{
    /// <summary>
    /// Gestion des comptes depuis l'admin : fiche d'accès, création, modification, mot de passe, rôle,
    /// bannissement (avec durée et historique), déverrouillage, suppression. Chaque geste est inscrit au journal d'audit.
    /// Protections (super-admin, soi-même, équipe) : Mimiarte.Security.AccountRules.
    /// </summary>
    [Route("identity-api/admin/users")]
    public class AdminUsersController : AdminApiControllerBase
    {
        private readonly MimiarteIdentityDbContext _db;
        private readonly UserManager<ApplicationUser> _users;
        private readonly AccountEmailSender _emails;
        private readonly IConfiguration _config;
        private readonly ILogger<AdminUsersController> _logger;

        public AdminUsersController(AdminAccessService access, MimiarteIdentityDbContext db, UserManager<ApplicationUser> users,
            AccountEmailSender emails, IConfiguration config, ILogger<AdminUsersController> logger)
            : base(access)
        {
            _db = db;
            _users = users;
            _emails = emails;
            _config = config;
            _logger = logger;
        }

        public record CreateUserRequest(string? Email, string? FirstName, string? LastName, string? Password, int? RoleId);
        public record UpdateUserRequest(string? Email, string? FirstName, string? LastName);
        public record PasswordRequest(string? Password, string? Confirm);
        public record RoleRequest(int? RoleId);
        public record BanRequest(string? Reason, DateTime? Until);

        // ---------------------------------------------------------------- Lecture

        /// <summary>Fiche d'accès d'un compte : rôle, verrouillage, bannissement et historique, journal, gestes permis.</summary>
        [HttpGet("{id}")]
        public async Task<IActionResult> Get(string id)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.Clients);
            if (denied != null) return denied;

            var user = await Access.FindUserAsync(id);
            if (user == null) return NotFound(new { message = "Compte introuvable." });

            var target = await Access.TargetAsync(user);
            var now = DateTime.UtcNow;
            var bans = await Access.BanHistoryAsync(user.Email, user.Id);
            var active = bans.FirstOrDefault(b => BanRules.IsActive(b.LiftedAt, b.ExpiresAt, now));
            var audit = await _db.UserAuditLog.AsNoTracking()
                .Where(a => a.TargetUserId == user.Id)
                .OrderByDescending(a => a.At).Take(50).ToListAsync();

            var actions = Enum.GetValues<AccountAction>().Where(a => a != AccountAction.Create);
            var refusals = actions.ToDictionary(a => Key(a), a => AccountRules.Check(actor!, target, a));

            return Ok(new
            {
                id = user.Id,
                email = user.Email,
                emailConfirmed = user.EmailConfirmed,
                firstName = user.FirstName,
                lastName = user.LastName,
                createdAt = user.CreatedAt,
                lastLoginAt = user.LastLoginAt,
                lockedUntil = user.LockoutEnd is { } end && end > DateTimeOffset.UtcNow ? end.UtcDateTime : (DateTime?)null,
                accessFailedCount = user.AccessFailedCount,
                hasPassword = user.PasswordHash != null,
                role = RoleDto(user, target.IsSuperAdmin),
                isSuperAdmin = target.IsSuperAdmin,
                isTeam = target.IsTeam,
                isSelf = user.Id == actor!.UserId,
                ban = active == null ? null : BanDto(active, now),
                bans = bans.Select(b => BanDto(b, now)),
                audit = audit.Select(AuditDto),
                can = refusals.ToDictionary(r => r.Key, r => r.Value == null),
                refusals = refusals.Where(r => r.Value != null).ToDictionary(r => r.Key, r => r.Value),
            });
        }

        // ---------------------------------------------------------------- Création

        /// <summary>
        /// Ajoute un compte : adresse confirmée d'office ; mot de passe facultatif (sinon un e-mail invite à le choisir).
        /// Rôle facultatif (client par défaut) ; seul le super-admin crée un membre de l'équipe.
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateUserRequest request)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.Utilisateurs);
            if (denied != null) return denied;

            var email = request.Email?.Trim() ?? string.Empty;
            var error = ValidateIdentity(email, request.FirstName, request.LastName);
            if (error != null) return BadRequest(new { message = error });

            var role = request.RoleId is int roleId ? await _db.AdminRoles.FindAsync(roleId) : null;
            if (request.RoleId != null && role == null) return BadRequest(new { message = "Rôle introuvable." });
            var opensAdmin = role != null && SystemRoles.OpensAdmin(role.SystemKey, role.Permissions);
            var refused = AccountRules.CheckCreate(actor!, role?.SystemKey, opensAdmin);
            if (refused != null) return Forbidden(refused);

            if (await Access.IsBannedAsync(email))
                return Conflict(new { message = "Cette adresse est bannie : levez d’abord le bannissement." });
            if (await _users.FindByEmailAsync(email) != null)
                return Conflict(new { message = "Un compte existe déjà avec cette adresse." });

            var password = string.IsNullOrEmpty(request.Password) ? null : request.Password;
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FirstName = Clean(request.FirstName),
                LastName = Clean(request.LastName),
                CreatedAt = DateTime.UtcNow,
                LockoutEnabled = true,
                AdminRoleId = role?.SystemKey == SystemRoles.Customer ? null : role?.Id,
            };

            var result = password == null ? await _users.CreateAsync(user) : await _users.CreateAsync(user, password);
            if (!result.Succeeded) return BadRequest(new { message = Errors(result) });

            await _users.AddToRoleAsync(user, IdentityRoles.Customer);
            if (opensAdmin) await _users.AddToRoleAsync(user, IdentityRoles.Admin);

            var emailSent = false;
            if (password == null)
            {
                try
                {
                    await _emails.SendSetPasswordLinkAsync(user, PublicUrl());
                    emailSent = true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "E-mail « choisir mon mot de passe » non envoyé au compte {UserId}.", user.Id);
                }
            }

            var roleName = role?.Name ?? SystemRoles.CustomerName;
            await Access.AuditAsync(actor, user.Id, user.Email, AuditActions.Created,
                $"Rôle : {roleName} · " + (password != null ? "mot de passe défini par l’équipe" : emailSent ? "lien « choisir mon mot de passe » envoyé" : "lien non envoyé (e-mail en échec)"));

            return StatusCode(201, new { id = user.Id, email = user.Email, emailSent, opensAdmin });
        }

        // ---------------------------------------------------------------- Modification

        [HttpPut("{id}")]
        public async Task<IActionResult> Update(string id, [FromBody] UpdateUserRequest request)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.Utilisateurs);
            if (denied != null) return denied;
            var (user, target, refused) = await LoadTargetAsync(id, actor!, AccountAction.Edit);
            if (refused != null) return refused;

            var email = request.Email?.Trim() ?? string.Empty;
            var error = ValidateIdentity(email, request.FirstName, request.LastName);
            if (error != null) return BadRequest(new { message = error });

            var changes = new List<string>();
            var emailChanged = !string.Equals(email, user!.Email, StringComparison.OrdinalIgnoreCase);
            if (emailChanged)
            {
                if (target!.IsSuperAdmin)
                    return BadRequest(new { message = "L’adresse du super-admin est fixée par la configuration du serveur." });
                if (await Access.IsBannedAsync(email))
                    return Conflict(new { message = "Cette adresse est bannie." });
                var other = await _users.FindByEmailAsync(email);
                if (other != null && other.Id != user.Id)
                    return Conflict(new { message = "Un autre compte utilise déjà cette adresse." });
                changes.Add($"e-mail : {user.Email} → {email}");
                user.Email = email;
                user.UserName = email;
                user.EmailConfirmed = true;   // changée par l'équipe : considérée comme vérifiée
            }
            else if (email != user.Email)
            {
                user.Email = email;           // simple changement de casse
                user.UserName = email;
            }

            var first = Clean(request.FirstName);
            var last = Clean(request.LastName);
            if (first != user.FirstName) changes.Add($"prénom : {user.FirstName ?? "—"} → {first ?? "—"}");
            if (last != user.LastName) changes.Add($"nom : {user.LastName ?? "—"} → {last ?? "—"}");
            user.FirstName = first;
            user.LastName = last;

            var result = await _users.UpdateAsync(user);
            if (!result.Succeeded) return BadRequest(new { message = Errors(result) });

            if (changes.Count > 0)
                await Access.AuditAsync(actor, user.Id, user.Email, AuditActions.Updated, string.Join(" · ", changes));
            return Ok(new { id = user.Id, email = user.Email, firstName = user.FirstName, lastName = user.LastName });
        }

        // ---------------------------------------------------------------- Mot de passe

        /// <summary>Nouveau mot de passe (règles habituelles : 12 caractères, chiffre, minuscule, caractère spécial). Sessions coupées.</summary>
        [HttpPost("{id}/password")]
        public async Task<IActionResult> SetPassword(string id, [FromBody] PasswordRequest request)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.UtilisateursMotDePasse);
            if (denied != null) return denied;
            var (user, _, refused) = await LoadTargetAsync(id, actor!, AccountAction.Password);
            if (refused != null) return refused;

            if (string.IsNullOrEmpty(request.Password)) return BadRequest(new { message = "Saisissez le nouveau mot de passe." });
            if (request.Password.Length > 128) return BadRequest(new { message = "Le mot de passe est trop long." });
            if (request.Password != request.Confirm) return BadRequest(new { message = "Les deux mots de passe ne sont pas identiques." });

            var token = await _users.GeneratePasswordResetTokenAsync(user!);
            var result = await _users.ResetPasswordAsync(user!, token, request.Password);
            if (!result.Succeeded) return BadRequest(new { message = Errors(result) });

            // Compte débloqué et toutes les sessions coupées.
            await _users.SetLockoutEndDateAsync(user!, null);
            await _users.ResetAccessFailedCountAsync(user!);
            await Access.RevokeSessionsAsync(user!);

            await Access.AuditAsync(actor, user!.Id, user.Email, AuditActions.PasswordChanged, "Sessions en cours fermées");
            return Ok(new { message = "Mot de passe modifié. Les sessions ouvertes ont été fermées." });
        }

        // ---------------------------------------------------------------- Rôle

        /// <summary>Change le rôle (super-admin uniquement). L'accès à l'admin suit au prochain renouvellement du jeton.</summary>
        [HttpPut("{id}/role")]
        public async Task<IActionResult> SetRole(string id, [FromBody] RoleRequest request)
        {
            var (actor, denied) = await ActorAsync(superAdminOnly: true);
            if (denied != null) return denied;

            var user = await Access.FindUserAsync(id);
            if (user == null) return NotFound(new { message = "Compte introuvable." });
            var target = await Access.TargetAsync(user);

            var role = request.RoleId is int roleId ? await _db.AdminRoles.FindAsync(roleId) : null;
            if (request.RoleId != null && role == null) return BadRequest(new { message = "Rôle introuvable." });
            var refused = AccountRules.CheckRoleAssignment(actor!, target, role?.SystemKey ?? SystemRoles.Customer);
            if (refused != null) return Forbidden(refused);

            var before = user.AdminRole?.Name ?? SystemRoles.CustomerName;
            var after = role?.Name ?? SystemRoles.CustomerName;
            var newRoleId = role?.SystemKey == SystemRoles.Customer ? null : role?.Id;
            if (newRoleId == user.AdminRoleId) return Ok(new { message = "Rôle inchangé.", opensAdminChanged = false });

            var opensBefore = target.IsTeam;
            var opensAfter = role != null && SystemRoles.OpensAdmin(role.SystemKey, role.Permissions);
            user.AdminRoleId = newRoleId;
            user.AdminRole = role?.SystemKey == SystemRoles.Customer ? null : role;
            await _users.UpdateAsync(user);
            await Access.SyncAdminClaimAsync(user, opensAfter);

            await Access.AuditAsync(actor, user.Id, user.Email, AuditActions.RoleChanged, $"{before} → {after}");
            return Ok(new
            {
                message = opensBefore == opensAfter
                    ? "Rôle modifié : les nouveaux droits s’appliquent tout de suite."
                    : opensAfter
                        ? "Rôle modifié : l’accès à l’administration s’ouvrira à la prochaine reconnexion de la personne (au plus tard dans l’heure)."
                        : "Rôle modifié : les droits sont retirés tout de suite ; le lien vers l’administration disparaîtra à sa prochaine reconnexion.",
                opensAdminChanged = opensBefore != opensAfter,
            });
        }

        // ---------------------------------------------------------------- Bannissement

        /// <summary>Bannit l'adresse du compte (définitif ou jusqu'à une date) : connexion refusée, sessions coupées.</summary>
        [HttpPost("{id}/ban")]
        public async Task<IActionResult> Ban(string id, [FromBody] BanRequest request)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.UtilisateursBannir);
            if (denied != null) return denied;
            var (user, _, refused) = await LoadTargetAsync(id, actor!, AccountAction.Ban);
            if (refused != null) return refused;

            var now = DateTime.UtcNow;
            DateTime? until = request.Until is { } u
                ? (u.Kind == DateTimeKind.Local ? u.ToUniversalTime() : DateTime.SpecifyKind(u, DateTimeKind.Utc))
                : null;
            var error = BanRules.ValidateReason(request.Reason) ?? BanRules.ValidateUntil(until, now);
            if (error != null) return BadRequest(new { message = error });
            if (await Access.IsBannedAsync(user!.Email, user.Id))
                return Conflict(new { message = "Ce compte est déjà banni." });

            var ban = new EmailBan
            {
                Email = user.Email!,
                NormalizedEmail = BanRules.NormalizeEmail(user.Email),
                UserId = user.Id,
                Reason = request.Reason!.Trim(),
                BannedAt = now,
                BannedByUserId = actor!.UserId,
                BannedByEmail = actor.Email,
                ExpiresAt = until,
            };
            _db.EmailBans.Add(ban);
            await _db.SaveChangesAsync();
            await Access.RevokeSessionsAsync(user);

            await Access.AuditAsync(actor, user.Id, user.Email, AuditActions.Banned,
                $"{ban.Reason} · {(until == null ? "définitif" : $"jusqu’au {until.Value:yyyy-MM-dd HH:mm} UTC")}");
            return Ok(BanDto(ban, now));
        }

        /// <summary>Lève le bannissement en cours (gardé dans l'historique, avec la date et l'auteur de la levée).</summary>
        [HttpPost("{id}/unban")]
        public async Task<IActionResult> Unban(string id)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.UtilisateursBannir);
            if (denied != null) return denied;
            var (user, _, refused) = await LoadTargetAsync(id, actor!, AccountAction.Ban);
            if (refused != null) return refused;

            var now = DateTime.UtcNow;
            var normalized = BanRules.NormalizeEmail(user!.Email);
            var active = await _db.EmailBans
                .Where(b => (b.NormalizedEmail == normalized || b.UserId == user.Id) && b.LiftedAt == null && (b.ExpiresAt == null || b.ExpiresAt > now))
                .ToListAsync();
            if (active.Count == 0) return Conflict(new { message = "Ce compte n’est pas banni." });

            foreach (var ban in active)
            {
                ban.LiftedAt = now;
                ban.LiftedByUserId = actor!.UserId;
                ban.LiftedByEmail = actor.Email;
            }
            await _db.SaveChangesAsync();

            await Access.AuditAsync(actor, user.Id, user.Email, AuditActions.Unbanned, active[0].Reason);
            return Ok(new { message = "Bannissement levé : la personne peut de nouveau se connecter." });
        }

        // ---------------------------------------------------------------- Déverrouillage

        /// <summary>Débloque un compte verrouillé après trop d'essais de mot de passe.</summary>
        [HttpPost("{id}/unlock")]
        public async Task<IActionResult> Unlock(string id)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.Utilisateurs);
            if (denied != null) return denied;
            var (user, _, refused) = await LoadTargetAsync(id, actor!, AccountAction.Unlock);
            if (refused != null) return refused;

            await _users.SetLockoutEndDateAsync(user!, null);
            await _users.ResetAccessFailedCountAsync(user!);
            await Access.AuditAsync(actor, user!.Id, user.Email, AuditActions.Unlocked);
            return Ok(new { message = "Compte déverrouillé." });
        }

        // ---------------------------------------------------------------- Suppression

        /// <summary>Supprime définitivement le compte (sessions coupées). Un bannissement éventuel reste en place.</summary>
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(string id)
        {
            var (actor, denied) = await ActorAsync(AdminPermissions.UtilisateursSupprimer);
            if (denied != null) return denied;
            var (user, _, refused) = await LoadTargetAsync(id, actor!, AccountAction.Delete);
            if (refused != null) return refused;

            await Access.RevokeSessionsAsync(user!);
            var result = await _users.DeleteAsync(user!);
            if (!result.Succeeded) return BadRequest(new { message = Errors(result) });

            await Access.AuditAsync(actor, user!.Id, user.Email, AuditActions.Deleted,
                string.Join(' ', new[] { user.FirstName, user.LastName }.Where(s => !string.IsNullOrWhiteSpace(s))));
            return Ok(new { message = "Compte supprimé." });
        }

        // ---------------------------------------------------------------- Outils

        /// <summary>Charge le compte visé et applique les protections ; renvoie la réponse d'erreur s'il y a lieu.</summary>
        private async Task<(ApplicationUser? User, AccountTarget? Target, IActionResult? Refused)> LoadTargetAsync(
            string id, AccessProfile actor, AccountAction action)
        {
            var user = await Access.FindUserAsync(id);
            if (user == null) return (null, null, NotFound(new { message = "Compte introuvable." }));
            var target = await Access.TargetAsync(user);
            var refused = AccountRules.Check(actor, target, action);
            return refused == null ? (user, target, null) : (user, target, Forbidden(refused));
        }

        private static string? ValidateIdentity(string email, string? firstName, string? lastName)
        {
            if (email.Length == 0) return "L’e-mail est obligatoire.";
            if (email.Length > 256 || !new EmailAddressAttribute().IsValid(email)) return "L’e-mail n’est pas valide.";
            if ((firstName?.Trim().Length ?? 0) > 100) return "Le prénom est trop long.";
            if ((lastName?.Trim().Length ?? 0) > 100) return "Le nom est trop long.";
            return null;
        }

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string Errors(IdentityResult result) => string.Join(" ", result.Errors.Select(e => e.Description));

        private string PublicUrl()
        {
            var issuer = _config["OpenIddict:Issuer"];
            return string.IsNullOrWhiteSpace(issuer) ? $"{Request.Scheme}://{Request.Host}{Request.PathBase}" : issuer.TrimEnd('/');
        }

        private static string Key(AccountAction a) => a switch
        {
            AccountAction.Edit => "edit",
            AccountAction.Password => "password",
            AccountAction.Role => "role",
            AccountAction.Ban => "ban",
            AccountAction.Delete => "delete",
            AccountAction.Unlock => "unlock",
            _ => a.ToString().ToLowerInvariant(),
        };

        private static object RoleDto(ApplicationUser user, bool isSuperAdmin)
        {
            if (isSuperAdmin) return new { id = user.AdminRoleId, name = SystemRoles.SuperAdminName, systemKey = SystemRoles.SuperAdmin, opensAdmin = true };
            var role = user.AdminRole;
            if (role == null) return new { id = (int?)null, name = SystemRoles.CustomerName, systemKey = SystemRoles.Customer, opensAdmin = false };
            return new { id = (int?)role.Id, name = role.Name, systemKey = role.SystemKey, opensAdmin = SystemRoles.OpensAdmin(role.SystemKey, role.Permissions) };
        }

        internal static object BanDto(EmailBan b, DateTime now) => new
        {
            id = b.Id,
            email = b.Email,
            reason = b.Reason,
            bannedAt = b.BannedAt,
            bannedByEmail = b.BannedByEmail,
            expiresAt = b.ExpiresAt,
            liftedAt = b.LiftedAt,
            liftedByEmail = b.LiftedByEmail,
            status = b.LiftedAt != null ? "leve" : BanRules.IsActive(b.LiftedAt, b.ExpiresAt, now) ? "actif" : "echu",
        };

        internal static object AuditDto(UserAuditEntry a) => new
        {
            id = a.Id,
            at = a.At,
            actorEmail = a.ActorEmail,
            targetUserId = a.TargetUserId,
            targetEmail = a.TargetEmail,
            action = a.Action,
            details = a.Details,
        };
    }
}
