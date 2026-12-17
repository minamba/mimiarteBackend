using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Mimiarte.IdentityServer.Data
{
    /// <summary>Utilisée uniquement par `dotnet ef` (design-time). Lit la chaîne dans les user-secrets.</summary>
    public class MimiarteIdentityDbContextFactory : IDesignTimeDbContextFactory<MimiarteIdentityDbContext>
    {
        public MimiarteIdentityDbContext CreateDbContext(string[] args)
        {
            var config = new ConfigurationBuilder()
                .AddUserSecrets("mimiarte-identity-secrets")
                .AddEnvironmentVariables()
                .Build();

            var connectionString = config.GetConnectionString("DefaultConnection")
                ?? "Host=localhost;Port=5432;Database=mimiarte_db;Username=postgres";

            var options = new DbContextOptionsBuilder<MimiarteIdentityDbContext>()
                .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__EFMigrationsHistory", MimiarteIdentityDbContext.Schema))
                .UseOpenIddict()
                .Options;

            return new MimiarteIdentityDbContext(options);
        }
    }
}
