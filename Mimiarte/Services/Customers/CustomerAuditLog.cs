using System.Security.Claims;
using Mimiarte.Api.Security;
using Mimiarte.Dal.Entities;
using Customer = Mimiarte.Domain.Models.Customer;
using Mimiarte.Security;
using Npgsql;

namespace Mimiarte.Api.Services.Customers
{
    /// <summary>
    /// Trace des modifications d'une fiche client par l'équipe. Écrit dans le journal d'audit des comptes
    /// (identity."UserAuditLog", même base, affiché dans « Accès et sécurité » de la fiche) et dans le journal applicatif.
    /// Une écriture d'audit impossible (table absente, base indisponible) ne bloque jamais la modification : elle est signalée dans le journal applicatif.
    /// </summary>
    public interface ICustomerAuditLog
    {
        Task RecordAsync(ClaimsPrincipal actor, Customer target, string details, CancellationToken ct = default);
    }

    public class CustomerAuditLog : ICustomerAuditLog
    {
        private readonly MimiarteDatabaseContext _db;
        private readonly IAdminAccessReader _access;
        private readonly ILogger<CustomerAuditLog> _logger;

        public CustomerAuditLog(MimiarteDatabaseContext db, IAdminAccessReader access, ILogger<CustomerAuditLog> logger)
        {
            _db = db;
            _access = access;
            _logger = logger;
        }

        public async Task RecordAsync(ClaimsPrincipal actor, Customer target, string details, CancellationToken ct = default)
        {
            var profile = await _access.GetProfileAsync(actor, ct);
            var actorId = profile?.UserId ?? actor.FindFirstValue("sub");
            var actorEmail = profile?.Email ?? actor.FindFirstValue("email");
            details = details.Length > 1000 ? details[..1000] : details;

            _logger.LogInformation("Fiche client {CustomerId} modifiée par {Actor} : {Details}", target.Id, actorEmail ?? actorId, details);

            try
            {
                await using var lease = await ConnectionLease.OpenAsync(_db, ct);
                await using var cmd = lease.Connection.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO identity."UserAuditLog" ("At", "ActorUserId", "ActorEmail", "TargetUserId", "TargetEmail", "Action", "Details")
                    VALUES (@at, @actorId, @actorEmail, @targetId, @targetEmail, @action, @details)
                    """;
                AdminAccessReader.AddParameter(cmd, "at", DateTime.UtcNow);
                AdminAccessReader.AddParameter(cmd, "actorId", actorId);
                AdminAccessReader.AddParameter(cmd, "actorEmail", actorEmail);
                AdminAccessReader.AddParameter(cmd, "targetId", string.IsNullOrEmpty(target.UserId) ? null : target.UserId);
                AdminAccessReader.AddParameter(cmd, "targetEmail", target.Email);
                AdminAccessReader.AddParameter(cmd, "action", AuditActions.CustomerUpdated);
                AdminAccessReader.AddParameter(cmd, "details", details);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            catch (Exception ex) when (ex is PostgresException or NpgsqlException or InvalidOperationException)
            {
                _logger.LogWarning("Journal d'audit indisponible ({Message}) : modification de la fiche {CustomerId} tracée seulement ici.", ex.Message, target.Id);
            }
        }
    }
}
