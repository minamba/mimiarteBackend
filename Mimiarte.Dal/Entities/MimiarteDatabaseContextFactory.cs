using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace Mimiarte.Dal.Entities
{
    /// <summary>
    /// Utilisée uniquement par les outils `dotnet ef` (design-time), jamais en production.
    /// La chaîne de connexion locale est lue dans les user-secrets du projet Api
    /// (id "mimiarte-api-secrets") ou dans la variable d'environnement
    /// ConnectionStrings__DefaultConnection, pour ne jamais écrire de mot de passe dans le code.
    /// </summary>
    public class MimiarteDatabaseContextFactory : IDesignTimeDbContextFactory<MimiarteDatabaseContext>
    {
        private const string FallbackConnection =
            "Host=localhost;Port=5432;Database=mimiarte_db;Username=postgres";

        public MimiarteDatabaseContext CreateDbContext(string[] args)
        {
            var config = new ConfigurationBuilder()
                .AddUserSecrets("mimiarte-api-secrets")
                .AddEnvironmentVariables()
                .Build();

            var connectionString = config.GetConnectionString("DefaultConnection") ?? FallbackConnection;

            var optionsBuilder = new DbContextOptionsBuilder<MimiarteDatabaseContext>();
            optionsBuilder.UseNpgsql(connectionString);
            return new MimiarteDatabaseContext(optionsBuilder.Options);
        }
    }
}
