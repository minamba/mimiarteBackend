using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Mimiarte.IdentityServer.Data;
using Mimiarte.Security;
using OpenIddict.Abstractions;
using IdentityRoles = Mimiarte.IdentityServer.Security.Roles;

namespace Mimiarte.IdentityServer.Services
{
    /// <summary>
    /// Droits de l'admin lus en base (rôle de la personne + configuration du super-admin), bannissements,
    /// journal d'audit et coupure des sessions. Utilisé par les endpoints de gestion des comptes.
    /// </summary>
    public class AdminAccessService
    {
        private readonly MimiarteIdentityDbContext _db;
        private readonly UserManager<ApplicationUser> _users;
        private readonly IOpenIddictTokenManager _tokens;
        private readonly IOpenIddictAuthorizationManager _authorizations;
        private readonly IConfiguration _config;
        private readonly ILogger<AdminAccessService> _logger;
        private readonly SiteModeProvider _siteMode;

        public AdminAccessService(MimiarteIdentityDbContext db, UserManager<ApplicationUser> users,
            IOpenIddictTokenManager tokens, IOpenIddictAuthorizationManager authorizations,
            IConfiguration config, ILogger<AdminAccessService> logger, SiteModeProvider siteMode,
            Mimiarte.Telegram.ITelegramNotifier? telegram = null)
        {
            _telegram = telegram;
            _siteMode = siteMode;
            _db = db;
            _users = users;
            _tokens = tokens;
            _authorizations = authorizations;
            _config = config;
            _logger = logger;
        }

        /// <summary>E-mail du super-admin (configuration SuperAdmin:Email), normalisé ; null s'il n'est pas configuré.</summary>
        public string? SuperAdminNormalizedEmail =>
            string.IsNullOrWhiteSpace(_config["SuperAdmin:Email"]) ? null : BanRules.NormalizeEmail(_config["SuperAdmin:Email"]);

        /// <summary>Le super-admin est le compte de la configuration (à défaut : le rôle SuperAdmin d'Identity).</summary>
        public async Task<bool> IsSuperAdminAsync(ApplicationUser user)
        {
            var configured = SuperAdminNormalizedEmail;
            if (configured != null) return string.Equals(user.NormalizedEmail, configured, StringComparison.Ordinal);
            return await _users.IsInRoleAsync(user, IdentityRoles.SuperAdmin);
        }

        public async Task<ApplicationUser?> FindUserAsync(string userId) =>
            await _db.Users.Include(u => u.AdminRole).FirstOrDefaultAsync(u => u.Id == userId);

        /// <summary>Droits de la personne connectée (null : compte introuvable).</summary>
        public async Task<AccessProfile?> GetProfileAsync(string? userId)
        {
            if (string.IsNullOrEmpty(userId)) return null;
            var user = await FindUserAsync(userId);
            if (user == null) return null;
            return AccessProfile.Create(user.Id, user.Email, await IsSuperAdminAsync(user),
                user.AdminRoleId, user.AdminRole?.Name, user.AdminRole?.SystemKey, user.AdminRole?.Permissions);
        }

        /// <summary>Le compte visé par un geste (super-admin ? membre de l'équipe ?).</summary>
        public async Task<AccountTarget> TargetAsync(ApplicationUser user)
        {
            var isSuper = await IsSuperAdminAsync(user);
            var isTeam = isSuper || SystemRoles.OpensAdmin(user.AdminRole?.SystemKey, user.AdminRole?.Permissions);
            return new AccountTarget(user.Id, isSuper, isTeam);
        }

        /// <summary>
        /// Met le rôle « Admin » d'Identity (claim role du jeton, accès grossier à l'admin) en accord avec le rôle de l'admin.
        /// Effet au prochain renouvellement du jeton de la personne.
        /// </summary>
        public async Task SyncAdminClaimAsync(ApplicationUser user, bool opensAdmin)
        {
            if (await IsSuperAdminAsync(user)) opensAdmin = true;
            var has = await _users.IsInRoleAsync(user, IdentityRoles.Admin);
            if (opensAdmin && !has) await _users.AddToRoleAsync(user, IdentityRoles.Admin);
            if (!opensAdmin && has) await _users.RemoveFromRoleAsync(user, IdentityRoles.Admin);
        }

        /// <summary>Membre de l'équipe : super-admin, rôle qui ouvre l'admin, ou rôle Admin/SuperAdmin d'Identity.</summary>
        public async Task<bool> IsTeamAsync(ApplicationUser user)
        {
            if (user.AdminRoleId != null && user.AdminRole == null)
                user.AdminRole = await _db.AdminRoles.FindAsync(user.AdminRoleId);
            if ((await TargetAsync(user)).IsTeam) return true;
            return await _users.IsInRoleAsync(user, IdentityRoles.Admin) || await _users.IsInRoleAsync(user, IdentityRoles.SuperAdmin);
        }

        // ---------------------------------------------------------------- Maintenance

        /// <summary>Mode du site (Api), avec cache.</summary>
        public Task<SiteModeRead> SiteModeAsync() => _siteMode.GetAsync();

        /// <summary>Site en maintenance (ou mode illisible) et compte hors de l'équipe : connexion refusée.</summary>
        public async Task<bool> BlockedByMaintenanceAsync(ApplicationUser user)
        {
            var read = await _siteMode.GetAsync();
            if (!MaintenanceRules.BlocksSignIn(read, isTeam: false)) return false;   // site ouvert : rien à vérifier
            return MaintenanceRules.BlocksSignIn(read, await IsTeamAsync(user));
        }

        // ---------------------------------------------------------------- Bannissements

        private static IQueryable<EmailBan> Active(IQueryable<EmailBan> bans, DateTime now) =>
            bans.Where(b => b.LiftedAt == null && (b.ExpiresAt == null || b.ExpiresAt > now));

        /// <summary>Bannissement en cours pour cette adresse (ou ce compte), sinon null.</summary>
        public async Task<EmailBan?> GetActiveBanAsync(string? email, string? userId = null)
        {
            var normalized = BanRules.NormalizeEmail(email);
            if (normalized.Length == 0 && string.IsNullOrEmpty(userId)) return null;
            var now = DateTime.UtcNow;
            return await Active(_db.EmailBans, now)
                .Where(b => b.NormalizedEmail == normalized || (userId != null && b.UserId == userId))
                .OrderByDescending(b => b.BannedAt)
                .FirstOrDefaultAsync();
        }

        public async Task<bool> IsBannedAsync(string? email, string? userId = null) =>
            await GetActiveBanAsync(email, userId) != null;

        /// <summary>Historique complet (en cours, levés, échus) pour une adresse ou un compte.</summary>
        public async Task<List<EmailBan>> BanHistoryAsync(string? email, string? userId)
        {
            var normalized = BanRules.NormalizeEmail(email);
            return await _db.EmailBans.AsNoTracking()
                .Where(b => b.NormalizedEmail == normalized || (userId != null && b.UserId == userId))
                .OrderByDescending(b => b.BannedAt)
                .ToListAsync();
        }

        // ---------------------------------------------------------------- Sessions

        /// <summary>
        /// Coupe toutes les sessions : jetons et autorisations OpenIddict révoqués (le renouvellement échoue),
        /// tampon de sécurité changé (le cookie du serveur d'identité n'est plus accepté).
        /// </summary>
        public async Task RevokeSessionsAsync(ApplicationUser user)
        {
            await _users.UpdateSecurityStampAsync(user);
            try
            {
                await _tokens.RevokeBySubjectAsync(user.Id);
                await _authorizations.RevokeBySubjectAsync(user.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Révocation des jetons impossible pour le compte {UserId}.", user.Id);
            }
        }

        // ---------------------------------------------------------------- Journal d'audit

        private readonly Mimiarte.Telegram.ITelegramNotifier? _telegram;

        // Actions sur les comptes signalées au groupe Telegram « Users » (tout ce qui concerne les clients).
        // PAS les simples modifications d'informations (compte ou fiche client) : choix de l'utilisateur, 2026-12-17.
        // Elles restent dans le journal d'audit du compte.
        private static readonly Dictionary<string, (string Emoji, string Title)> UserEvents = new()
        {
            [AuditActions.Created] = ("➕", "Compte créé par l’équipe"),
            [AuditActions.PasswordChanged] = ("🔑", "Mot de passe changé par l’équipe"),
            [AuditActions.RoleChanged] = ("🎖️", "Rôle changé"),
            [AuditActions.Banned] = ("⛔", "Client banni"),
            [AuditActions.Unbanned] = ("✅", "Bannissement levé"),
            [AuditActions.Unlocked] = ("🔓", "Compte déverrouillé"),
            [AuditActions.Deleted] = ("🗑️", "Compte supprimé"),
        };

        public async Task AuditAsync(AccessProfile? actor, string? targetUserId, string? targetEmail, string action, string? details = null)
        {
            if (_telegram != null && UserEvents.TryGetValue(action, out var ev))
            {
                var target = targetUserId == null ? null : await _users.FindByIdAsync(targetUserId);
                _telegram.Notify(Mimiarte.Telegram.TelegramChannels.Users,
                    Mimiarte.Telegram.Tg.Title(ev.Emoji, ev.Title)
                    + Mimiarte.Telegram.Tg.Line("Client", target == null ? null : $"{target.FirstName} {target.LastName}".Trim())
                    + Mimiarte.Telegram.Tg.Line("E-mail", targetEmail ?? target?.Email)
                    + Mimiarte.Telegram.Tg.Line("Pays", target?.Country == null ? null : Mimiarte.IdentityServer.Pages.Account.Countries.Name(target.Country))
                    + Mimiarte.Telegram.Tg.Line("Par", actor?.Email)
                    + Mimiarte.Telegram.Tg.Line("Détail", details)
                    + Mimiarte.Telegram.Tg.Line("Date", Mimiarte.Telegram.Tg.Date(DateTime.UtcNow)));
            }
            _db.UserAuditLog.Add(new UserAuditEntry
            {
                At = DateTime.UtcNow,
                ActorUserId = actor?.UserId,
                ActorEmail = actor?.Email,
                TargetUserId = targetUserId,
                TargetEmail = targetEmail,
                Action = action,
                Details = details is { Length: > 1000 } ? details[..1000] : details,
            });
            await _db.SaveChangesAsync();
        }
    }
}
