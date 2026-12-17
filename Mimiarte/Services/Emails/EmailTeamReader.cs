using System.Data.Common;
using Mimiarte.Api.Security;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Emails;
using Mimiarte.Security;
using Npgsql;

namespace Mimiarte.Api.Services.Emails
{
    /// <summary>
    /// Ne doit plus rien recevoir ? (School IA, IFiltreEnvoi) — UNE ADRESSE BANNIE NE REÇOIT PLUS RIEN : ni offre,
    /// ni information, ni message écrit à la main, ni test. Le contrôle est posé sur l'envoi lui-même.
    /// </summary>
    public interface IEmailRecipientFilter
    {
        Task<bool> IsBlockedAsync(string? email, string? userId, CancellationToken ct = default);
    }

    /// <summary>La liste des bannis du module Utilisateurs (identity."EmailBans", lue par <see cref="IAdminAccessReader"/>, cache 30 s).</summary>
    public class BannedEmailFilter : IEmailRecipientFilter
    {
        private readonly IAdminAccessReader _access;

        public BannedEmailFilter(IAdminAccessReader access) => _access = access;

        public Task<bool> IsBlockedAsync(string? email, string? userId, CancellationToken ct = default) =>
            _access.IsBannedAsync(email, userId, ct);
    }

    /// <summary>
    /// Les comptes de l'équipe (ceux qui ouvrent l'admin) et leur rôle, lus dans les tables du serveur d'identité
    /// (même base, schéma « identity »), comme <see cref="AdminAccessReader"/>. Sert aux signatures (« qui signe avec
    /// quoi ») et au groupe « L'équipe ». Tables absentes : liste vide, rien ne casse.
    /// </summary>
    public class EmailTeamReader
    {
        private readonly MimiarteDatabaseContext _db;
        private readonly ILogger<EmailTeamReader> _logger;

        public EmailTeamReader(MimiarteDatabaseContext db, ILogger<EmailTeamReader> logger)
        {
            _db = db;
            _logger = logger;
        }

        public sealed record TeamMember(string UserId, string? Email, bool EmailConfirmed, string? FirstName, string? LastName, AccessProfile Profile);

        public async Task<IReadOnlyList<TeamMember>> GetTeamAsync(CancellationToken ct = default)
        {
            try
            {
                return (await ReadAsync(null, ct)).Where(m => m.Profile.OpensAdmin).ToList();
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
            {
                _logger.LogWarning("Tables de l'équipe absentes ({Message}) : redémarrez le serveur d'identité.", ex.MessageText);
                return Array.Empty<TeamMember>();
            }
        }

        /// <summary>Un compte (même s'il n'ouvre pas l'admin), ou null.</summary>
        public async Task<TeamMember?> GetAsync(string userId, CancellationToken ct = default)
        {
            try
            {
                return (await ReadAsync(userId, ct)).FirstOrDefault();
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
            {
                _logger.LogWarning("Tables d'identité absentes ({Message}).", ex.MessageText);
                return null;
            }
        }

        private async Task<List<TeamMember>> ReadAsync(string? userId, CancellationToken ct)
        {
            await using var lease = await ConnectionLease.OpenAsync(_db, ct);
            await using var cmd = lease.Connection.CreateCommand();
            cmd.CommandText = """
                SELECT u."Id", u."Email", u."EmailConfirmed",
                       -- Nom : celui de la fiche (« Mes informations » ou carte Contact de l'admin), sinon celui du compte.
                       COALESCE(NULLIF(TRIM(c.first_name), ''), u."FirstName") AS first_name,
                       COALESCE(NULLIF(TRIM(c.last_name), ''), u."LastName") AS last_name,
                       u."AdminRoleId", r."Name", r."SystemKey", r."Permissions",
                       EXISTS (SELECT 1 FROM identity."AspNetUserRoles" ur JOIN identity."AspNetRoles" ar ON ar."Id" = ur."RoleId"
                               WHERE ur."UserId" = u."Id" AND ar."NormalizedName" = 'SUPERADMIN') AS is_super,
                       EXISTS (SELECT 1 FROM identity."AspNetUserRoles" ur JOIN identity."AspNetRoles" ar ON ar."Id" = ur."RoleId"
                               WHERE ur."UserId" = u."Id" AND ar."NormalizedName" = 'ADMIN') AS is_admin
                FROM identity."AspNetUsers" u
                LEFT JOIN identity."AdminRoles" r ON r."Id" = u."AdminRoleId"
                LEFT JOIN public.customers c ON c.user_id = u."Id"
                WHERE (@id IS NULL AND (u."AdminRoleId" IS NOT NULL
                          OR EXISTS (SELECT 1 FROM identity."AspNetUserRoles" ur JOIN identity."AspNetRoles" ar ON ar."Id" = ur."RoleId"
                                     WHERE ur."UserId" = u."Id" AND ar."NormalizedName" IN ('ADMIN', 'SUPERADMIN'))))
                   OR u."Id" = @id
                ORDER BY u."Email"
                """;
            var p = cmd.CreateParameter();
            p.ParameterName = "id";
            p.Value = (object?)userId ?? DBNull.Value;
            p.DbType = System.Data.DbType.String;
            cmd.Parameters.Add(p);

            var list = new List<TeamMember>();
            await using DbDataReader r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var id = r.GetString(0);
                var email = r.IsDBNull(1) ? null : r.GetString(1);
                int? roleId = r.IsDBNull(5) ? null : r.GetInt32(5);
                var systemKey = r.IsDBNull(7) ? null : r.GetString(7);
                // Compte « Admin » d'avant les rôles personnalisés : administrateur.
                if (roleId == null && systemKey == null && r.GetBoolean(10)) systemKey = SystemRoles.Admin;
                var profile = AccessProfile.Create(id, email, r.GetBoolean(9), roleId,
                    r.IsDBNull(6) ? null : r.GetString(6), systemKey, r.IsDBNull(8) ? null : r.GetString(8));
                list.Add(new TeamMember(id, email, r.GetBoolean(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), profile));
            }
            return list;
        }

        /// <summary>Le nom affiché sur la signature du super-admin : sa fonction plutôt que « Super-admin » (School IA).</summary>
        public const string SuperAdminFunction = "Fondateur de Mimiarte";

        public static EmailSignerIdentity Identity(TeamMember m) => new(
            m.FirstName, m.LastName,
            m.Profile.IsSuperAdmin ? SuperAdminFunction : m.Profile.RoleName,
            m.Email);

        /// <summary>
        /// L'identité signée, avec ce que le super-admin a saisi pour ce compte (Signatures › Qui signe avec quoi) :
        /// la fonction sous le nom (repli : le rôle) et l'adresse affichée (repli : <paramref name="defaultEmail"/>, sinon
        /// l'adresse du compte). <paramref name="defaultEmail"/> : l'adresse de la boîte personnelle quand on répond depuis elle.
        /// </summary>
        public static EmailSignerIdentity Identity(TeamMember m, string? customTitle, string? customEmail, string? defaultEmail = null)
        {
            var basic = Identity(m);
            return basic with
            {
                RoleName = Mimiarte.Domain.Emails.MailboxRules.ResolveTitle(customTitle, basic.RoleName),
                Email = Mimiarte.Domain.Emails.MailboxRules.ResolveEmail(customEmail, defaultEmail ?? basic.Email),
            };
        }
    }
}
