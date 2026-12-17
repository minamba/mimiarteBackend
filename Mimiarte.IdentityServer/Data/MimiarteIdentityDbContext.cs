using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Mimiarte.IdentityServer.Data
{
    /// <summary>
    /// Comptes utilisateurs (ASP.NET Core Identity) + tables OpenIddict (clients, scopes,
    /// autorisations, jetons) + clés de protection des données. Même base PostgreSQL que l'Api
    /// (mimiarte_db) mais dans un schéma séparé « identity », avec son propre
    /// historique de migrations : les deux applications ne se marchent pas dessus.
    /// </summary>
    public class MimiarteIdentityDbContext : IdentityDbContext<ApplicationUser>, IDataProtectionKeyContext
    {
        public const string Schema = "identity";

        public MimiarteIdentityDbContext(DbContextOptions<MimiarteIdentityDbContext> options)
            : base(options)
        {
        }

        /// <summary>
        /// Clés qui chiffrent le cookie de session et les liens envoyés par e-mail (confirmation, mot de passe).
        /// Gardées en base : un redémarrage ou un redéploiement ne déconnecte personne et n'invalide aucun lien.
        /// </summary>
        public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

        /// <summary>Rôles de l'admin et leurs droits par section.</summary>
        public DbSet<AdminRole> AdminRoles { get; set; } = null!;

        /// <summary>Adresses e-mail bannies (historique conservé).</summary>
        public DbSet<EmailBan> EmailBans { get; set; } = null!;

        /// <summary>Journal d'audit des comptes.</summary>
        public DbSet<UserAuditEntry> UserAuditLog { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.HasDefaultSchema(Schema);

            builder.Entity<ApplicationUser>(entity =>
            {
                entity.Property(u => u.FirstName).HasMaxLength(100);
                entity.Property(u => u.LastName).HasMaxLength(100);

                // Supprimer un rôle repasse ses comptes en simple client.
                entity.HasOne(u => u.AdminRole)
                      .WithMany()
                      .HasForeignKey(u => u.AdminRoleId)
                      .OnDelete(DeleteBehavior.SetNull);
            });

            builder.Entity<AdminRole>(entity =>
            {
                entity.ToTable("AdminRoles");
                entity.Property(r => r.Name).HasMaxLength(60).IsRequired();
                entity.Property(r => r.Permissions).HasMaxLength(1000).IsRequired();
                entity.Property(r => r.SystemKey).HasMaxLength(30);
                entity.Property(r => r.Description).HasMaxLength(300);
                entity.HasIndex(r => r.Name).IsUnique();
                entity.HasIndex(r => r.SystemKey).IsUnique();
            });

            builder.Entity<EmailBan>(entity =>
            {
                entity.ToTable("EmailBans");
                entity.Property(b => b.Email).HasMaxLength(256).IsRequired();
                entity.Property(b => b.NormalizedEmail).HasMaxLength(256).IsRequired();
                entity.Property(b => b.UserId).HasMaxLength(450);
                entity.Property(b => b.Reason).HasMaxLength(500).IsRequired();
                entity.Property(b => b.BannedByUserId).HasMaxLength(450);
                entity.Property(b => b.BannedByEmail).HasMaxLength(256);
                entity.Property(b => b.LiftedByUserId).HasMaxLength(450);
                entity.Property(b => b.LiftedByEmail).HasMaxLength(256);
                entity.HasIndex(b => b.NormalizedEmail);
                entity.HasIndex(b => b.UserId);
            });

            builder.Entity<UserAuditEntry>(entity =>
            {
                entity.ToTable("UserAuditLog");
                entity.Property(a => a.ActorUserId).HasMaxLength(450);
                entity.Property(a => a.ActorEmail).HasMaxLength(256);
                entity.Property(a => a.TargetUserId).HasMaxLength(450);
                entity.Property(a => a.TargetEmail).HasMaxLength(256);
                entity.Property(a => a.Action).HasMaxLength(40).IsRequired();
                entity.Property(a => a.Details).HasMaxLength(1000);
                entity.HasIndex(a => a.At);
                entity.HasIndex(a => new { a.TargetUserId, a.At });
            });
        }
    }
}
