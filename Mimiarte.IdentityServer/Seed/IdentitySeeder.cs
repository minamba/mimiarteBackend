using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Security;

namespace Mimiarte.IdentityServer.Seed
{
    /// <summary>
    /// Exécuté à chaque démarrage :
    /// 1. applique les migrations du schéma « identity » ;
    /// 2. crée les rôles manquants ;
    /// 3. crée le compte super admin s'il n'existe pas encore (premier lancement).
    /// Le mot de passe n'est jamais dans le code : SuperAdmin:Password (user-secrets en dev,
    /// variable SuperAdmin__Password en prod). Un compte existant n'est jamais modifié.
    /// </summary>
    public static class IdentitySeeder
    {
        public static async Task SeedAsync(IServiceProvider services, IConfiguration config, ILogger logger)
        {
            using var scope = services.CreateScope();
            var sp = scope.ServiceProvider;

            var db = sp.GetRequiredService<MimiarteIdentityDbContext>();
            await db.Database.MigrateAsync();

            var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
            foreach (var role in Roles.All)
            {
                if (!await roleManager.RoleExistsAsync(role))
                    await roleManager.CreateAsync(new IdentityRole(role));
            }

            var email = config["SuperAdmin:Email"];
            var password = config["SuperAdmin:Password"];
            if (string.IsNullOrWhiteSpace(email))
            {
                logger.LogWarning("SuperAdmin:Email absent : aucun super admin créé.");
                return;
            }

            var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByEmailAsync(email);

            if (user == null)
            {
                if (string.IsNullOrWhiteSpace(password))
                {
                    logger.LogWarning("SuperAdmin:Password absent : le super admin {Email} n'a pas été créé.", email);
                    return;
                }

                user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    LockoutEnabled = true,
                };

                var result = await userManager.CreateAsync(user, password);
                if (!result.Succeeded)
                {
                    logger.LogError("Création du super admin impossible : {Errors}",
                        string.Join(" ", result.Errors.Select(e => e.Description)));
                    return;
                }

                logger.LogInformation("Compte super admin {Email} créé.", email);
            }

            // Garantit les rôles du super admin, sans toucher à son mot de passe.
            foreach (var role in new[] { Roles.SuperAdmin, Roles.Admin })
            {
                if (!await userManager.IsInRoleAsync(user, role))
                    await userManager.AddToRoleAsync(user, role);
            }
        }
    }
}
