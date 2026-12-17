using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Mimiarte.IdentityServer.Data;
using Mimiarte.Security;
using IdentityRoles = Mimiarte.IdentityServer.Security.Roles;

namespace Mimiarte.IdentityServer.Seed
{
    /// <summary>
    /// Exécuté à chaque démarrage, après IdentitySeeder :
    /// 1. crée les rôles système manquants (Client, Administrateur, Super-admin) ;
    /// 2. rattache le compte de la configuration (SuperAdmin:Email) au rôle Super-admin, et lui seul ;
    /// 3. rattache au rôle Administrateur les comptes qui avaient déjà le rôle Admin sans rôle de l'admin
    ///    (comptes créés avant l'arrivée des rôles).
    /// Ne touche jamais à un mot de passe.
    /// </summary>
    public static class AdminRoleSeeder
    {
        public static async Task SeedAsync(IServiceProvider services, IConfiguration config, ILogger logger)
        {
            using var scope = services.CreateScope();
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<MimiarteIdentityDbContext>();
            var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

            var existing = await db.AdminRoles.Where(r => r.SystemKey != null).ToListAsync();
            foreach (var (key, name) in SystemRoles.All)
            {
                if (existing.Any(r => r.SystemKey == key)) continue;
                // Un rôle personnalisé porterait déjà ce nom : il est renommé pour libérer le nom système.
                var clash = await db.AdminRoles.FirstOrDefaultAsync(r => r.SystemKey == null && r.Name == name);
                if (clash != null) clash.Name = $"{name} (ancien)";
                var role = new AdminRole { Name = name, SystemKey = key, Permissions = string.Empty, CreatedAt = DateTime.UtcNow };
                db.AdminRoles.Add(role);
                existing.Add(role);
                logger.LogInformation("Rôle système « {Name} » créé.", name);
            }
            await db.SaveChangesAsync();

            var superRole = existing.First(r => r.SystemKey == SystemRoles.SuperAdmin);
            var adminRole = existing.First(r => r.SystemKey == SystemRoles.Admin);

            // Super-admin unique, défini par la configuration.
            var email = config["SuperAdmin:Email"];
            if (!string.IsNullOrWhiteSpace(email))
            {
                var normalized = BanRules.NormalizeEmail(email);
                var owner = await userManager.FindByEmailAsync(email);
                if (owner != null && owner.AdminRoleId != superRole.Id)
                {
                    owner.AdminRoleId = superRole.Id;
                    await userManager.UpdateAsync(owner);
                }

                foreach (var other in await userManager.GetUsersInRoleAsync(IdentityRoles.SuperAdmin))
                {
                    if (other.NormalizedEmail == normalized) continue;
                    await userManager.RemoveFromRoleAsync(other, IdentityRoles.SuperAdmin);
                    logger.LogWarning("Rôle SuperAdmin retiré du compte {UserId} : le super-admin est fixé par SuperAdmin:Email.", other.Id);
                }
                foreach (var other in await db.Users.Where(u => u.AdminRoleId == superRole.Id && u.NormalizedEmail != normalized).ToListAsync())
                {
                    other.AdminRoleId = adminRole.Id;
                    await userManager.UpdateAsync(other);
                }
            }

            // Anciens comptes Admin : rôle Administrateur (même accès qu'avant).
            foreach (var admin in await userManager.GetUsersInRoleAsync(IdentityRoles.Admin))
            {
                if (admin.AdminRoleId != null) continue;
                admin.AdminRoleId = adminRole.Id;
                await userManager.UpdateAsync(admin);
                logger.LogInformation("Compte {UserId} rattaché au rôle Administrateur.", admin.Id);
            }
        }
    }
}
