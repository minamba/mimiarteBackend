using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;
using Mimiarte.Security;

namespace Mimiarte.IdentityServer.Controllers.Admin
{
    /// <summary>
    /// Rôles de l'admin (super-admin uniquement) : rôles système (Client, Administrateur, Super-admin : ni supprimables
    /// ni modifiables) et rôles personnalisés avec leurs droits par section. Supprimer un rôle repasse ses comptes en client.
    /// </summary>
    [Route("identity-api/admin/roles")]
    public class AdminRolesController : AdminApiControllerBase
    {
        private readonly MimiarteIdentityDbContext _db;
        private readonly UserManager<ApplicationUser> _users;

        public AdminRolesController(AdminAccessService access, MimiarteIdentityDbContext db, UserManager<ApplicationUser> users)
            : base(access)
        {
            _db = db;
            _users = users;
        }

        public record RoleRequest(string? Name, string? Description, string[]? Permissions);

        /// <summary>Rôles, nombre de comptes de chacun et catalogue des droits.</summary>
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var (_, denied) = await ActorAsync(superAdminOnly: true);
            if (denied != null) return denied;

            var roles = await _db.AdminRoles.AsNoTracking().ToListAsync();
            var counts = await _db.Users.GroupBy(u => u.AdminRoleId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
            var superEmail = Access.SuperAdminNormalizedEmail;
            var superExists = superEmail != null && await _db.Users.AnyAsync(u => u.NormalizedEmail == superEmail);
            var superRoleId = superExists ? await _db.Users.Where(u => u.NormalizedEmail == superEmail).Select(u => u.AdminRoleId).FirstOrDefaultAsync() : null;

            int Accounts(AdminRole r)
            {
                if (r.SystemKey == SystemRoles.SuperAdmin) return superExists ? 1 : 0;
                // Un compte sans rôle est un client ; le super-admin n'est compté que dans « Super-admin ».
                var key = r.SystemKey == SystemRoles.Customer ? null : (int?)r.Id;
                var n = counts.Where(c => c.Key == key).Sum(c => c.Count);
                if (superExists && superRoleId == key) n--;
                return Math.Max(0, n);
            }

            var order = new Dictionary<string, int> { [SystemRoles.SuperAdmin] = 0, [SystemRoles.Admin] = 1, [SystemRoles.Customer] = 3 };
            return Ok(new
            {
                roles = roles
                    .OrderBy(r => r.SystemKey != null && order.TryGetValue(r.SystemKey, out var o) ? o : 2)
                    .ThenBy(r => r.Name)
                    .Select(r => Dto(r, Accounts(r))),
                permissions = AdminPermissions.All.Select(p => new { key = p.Key, label = p.Label, group = p.Group, parent = p.Parent, description = p.Description }),
            });
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] RoleRequest request)
        {
            var (actor, denied) = await ActorAsync(superAdminOnly: true);
            if (denied != null) return denied;

            var others = await _db.AdminRoles.Select(r => r.Name).ToListAsync();
            var error = SystemRoles.ValidateName(request.Name, others);
            if (error != null) return BadRequest(new { message = error });

            var role = new AdminRole
            {
                Name = request.Name!.Trim(),
                Description = Clean(request.Description, 300),
                Permissions = AdminPermissions.ToCsv(request.Permissions),
                CreatedAt = DateTime.UtcNow,
            };
            _db.AdminRoles.Add(role);
            await _db.SaveChangesAsync();

            await Access.AuditAsync(actor, null, null, AuditActions.RoleCreated, $"{role.Name} : {Labels(role.Permissions)}");
            return StatusCode(201, Dto(role, 0));
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] RoleRequest request)
        {
            var (actor, denied) = await ActorAsync(superAdminOnly: true);
            if (denied != null) return denied;

            var role = await _db.AdminRoles.FindAsync(id);
            if (role == null) return NotFound(new { message = "Rôle introuvable." });
            if (!SystemRoles.HasEditableSections(role.SystemKey)) return BadRequest(new { message = "Ce rôle système ne peut pas être modifié." });

            // Administrateur : seules ses sections se règlent (nom et description fixes) ; il garde au moins une section.
            if (role.SystemKey == SystemRoles.Admin)
            {
                var sections = AdminPermissions.ToCsv(request.Permissions);
                if (string.IsNullOrWhiteSpace(sections))
                    return BadRequest(new { message = "L’Administrateur doit garder au moins une section." });
                var previous = $"{role.Name} : {Labels(role.Permissions, adminRole: true)}";
                role.Permissions = sections;
                role.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                await Access.AuditAsync(actor, null, null, AuditActions.RoleUpdated, $"{previous} → {role.Name} : {Labels(role.Permissions, adminRole: true)}");
                return Ok(Dto(role, await _db.Users.CountAsync(u => u.AdminRoleId == id)));
            }

            var others = await _db.AdminRoles.Where(r => r.Id != id).Select(r => r.Name).ToListAsync();
            var error = SystemRoles.ValidateName(request.Name, others);
            if (error != null) return BadRequest(new { message = error });

            var opensBefore = SystemRoles.OpensAdmin(null, role.Permissions);
            var before = $"{role.Name} : {Labels(role.Permissions)}";
            role.Name = request.Name!.Trim();
            role.Description = Clean(request.Description, 300);
            role.Permissions = AdminPermissions.ToCsv(request.Permissions);
            role.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            // Le rôle ouvre ou ferme désormais l'admin : claim « Admin » de ses comptes mis à jour.
            var opensAfter = SystemRoles.OpensAdmin(null, role.Permissions);
            if (opensBefore != opensAfter)
            {
                foreach (var user in await _db.Users.Where(u => u.AdminRoleId == id).ToListAsync())
                    await Access.SyncAdminClaimAsync(user, opensAfter);
            }

            await Access.AuditAsync(actor, null, null, AuditActions.RoleUpdated, $"{before} → {role.Name} : {Labels(role.Permissions)}");
            var count = await _db.Users.CountAsync(u => u.AdminRoleId == id);
            return Ok(Dto(role, count));
        }

        /// <summary>Supprime un rôle personnalisé : ses comptes redeviennent de simples clients.</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var (actor, denied) = await ActorAsync(superAdminOnly: true);
            if (denied != null) return denied;

            var role = await _db.AdminRoles.FindAsync(id);
            if (role == null) return NotFound(new { message = "Rôle introuvable." });
            if (role.SystemKey != null) return BadRequest(new { message = "Un rôle système ne peut pas être supprimé." });

            var members = await _db.Users.Where(u => u.AdminRoleId == id).ToListAsync();
            foreach (var user in members)
            {
                user.AdminRoleId = null;
                await _users.UpdateAsync(user);
                await Access.SyncAdminClaimAsync(user, false);
            }
            _db.AdminRoles.Remove(role);
            await _db.SaveChangesAsync();

            await Access.AuditAsync(actor, null, null, AuditActions.RoleDeleted,
                $"{role.Name} · {members.Count} compte{(members.Count > 1 ? "s" : "")} repassé{(members.Count > 1 ? "s" : "")} en client");
            return Ok(new { message = "Rôle supprimé.", accounts = members.Count });
        }

        private static object Dto(AdminRole r, int accounts) => new
        {
            id = r.Id,
            name = r.Name,
            description = r.Description,
            systemKey = r.SystemKey,
            isSystem = r.SystemKey != null,
            editable = SystemRoles.HasEditableSections(r.SystemKey),
            allSections = r.SystemKey == SystemRoles.Admin && string.IsNullOrWhiteSpace(r.Permissions),
            assignable = SystemRoles.IsAssignable(r.SystemKey),
            opensAdmin = SystemRoles.OpensAdmin(r.SystemKey, r.Permissions),
            permissions = SystemRoles.EffectivePermissions(r.SystemKey, r.Permissions),
            accounts,
        };

        private static string Labels(string csv, bool adminRole = false)
        {
            if (adminRole && string.IsNullOrWhiteSpace(csv)) return "toutes les sections (par défaut)";
            var keys = AdminPermissions.FromCsv(csv);
            return keys.Count == 0 ? "aucun droit" : string.Join(", ", AdminPermissions.All.Where(p => keys.Contains(p.Key)).Select(p => p.Label));
        }

        private static string? Clean(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var t = value.Trim();
            return t.Length > max ? t[..max] : t;
        }
    }

    /// <summary>Journal d'audit des comptes : tout le journal pour le super-admin, celui d'un compte avec le droit Clients.</summary>
    [Route("identity-api/admin/audit")]
    public class AdminAuditController : AdminApiControllerBase
    {
        private readonly MimiarteIdentityDbContext _db;

        public AdminAuditController(AdminAccessService access, MimiarteIdentityDbContext db) : base(access) => _db = db;

        [HttpGet]
        public async Task<IActionResult> List([FromQuery] string? userId, [FromQuery] string? action,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            var (_, denied) = string.IsNullOrEmpty(userId)
                ? await ActorAsync(superAdminOnly: true)
                : await ActorAsync(AdminPermissions.Clients);
            if (denied != null) return denied;

            var query = _db.UserAuditLog.AsNoTracking();
            if (!string.IsNullOrEmpty(userId)) query = query.Where(a => a.TargetUserId == userId);
            if (!string.IsNullOrEmpty(action)) query = query.Where(a => a.Action == action);

            var size = Math.Clamp(pageSize, 1, 200);
            var current = Math.Max(1, page);
            var found = await query.CountAsync();
            var items = await query.OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
                .Skip((current - 1) * size).Take(size).ToListAsync();
            return Ok(new { items = items.Select(AdminUsersController.AuditDto), found, page = current, pageSize = size });
        }
    }
}
