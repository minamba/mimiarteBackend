using System.Data;
using System.Data.Common;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Dal.Entities;
using Mimiarte.Security;
using Npgsql;

namespace Mimiarte.Api.Security
{
    /// <summary>Droits de l'admin et bannissements, lus dans les tables du serveur d'identité (même base).</summary>
    public interface IAdminAccessReader
    {
        /// <summary>Droits de la personne connectée (null : compte introuvable).</summary>
        Task<AccessProfile?> GetProfileAsync(ClaimsPrincipal user, CancellationToken ct = default);

        /// <summary>L'adresse ou le compte est-il banni en ce moment ?</summary>
        Task<bool> IsBannedAsync(string? email, string? userId, CancellationToken ct = default);

        /// <summary>Le site est-il en maintenance ? (cache 15 s ; en cas d'erreur de lecture : non, rien n'est bloqué)</summary>
        Task<bool> IsMaintenanceAsync(CancellationToken ct = default);

        /// <summary>Vide les caches (appelé après un changement de rôle, un bannissement ou une levée).</summary>
        void Invalidate();
    }

    /// <summary>
    /// Lecture par SQL brut des tables du schéma « identity » (AspNetUsers, AdminRoles, EmailBans), écrites
    /// par Mimiarte.IdentityServer. Caches courts : droits 15 s par compte, liste des bannis 30 s ;
    /// <see cref="Invalidate"/> les vide tout de suite.
    /// Si les tables n'existent pas encore (serveur d'identité pas encore redémarré après la migration),
    /// les droits retombent sur le rôle du jeton (comportement d'avant) et personne n'est considéré banni.
    /// </summary>
    public class AdminAccessReader : IAdminAccessReader
    {
        private static readonly TimeSpan ProfileTtl = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan BansTtl = TimeSpan.FromSeconds(30);

        /// <summary>Génération des caches : l'incrémenter rend toutes les entrées obsolètes.</summary>
        private static long _generation;

        private readonly MimiarteDatabaseContext _db;
        private readonly IMemoryCache _cache;
        private readonly ILogger<AdminAccessReader> _logger;
        private readonly Mimiarte.Domain.Repositories.ISiteModeRepository _modes;

        public AdminAccessReader(MimiarteDatabaseContext db, IMemoryCache cache, ILogger<AdminAccessReader> logger,
            Mimiarte.Domain.Repositories.ISiteModeRepository modes)
        {
            _modes = modes;
            _db = db;
            _cache = cache;
            _logger = logger;
        }

        public void Invalidate() => Interlocked.Increment(ref _generation);

        private static string Key(string name) => $"admin-access:{Interlocked.Read(ref _generation)}:{name}";

        public async Task<AccessProfile?> GetProfileAsync(ClaimsPrincipal user, CancellationToken ct = default)
        {
            var userId = user.FindFirstValue("sub");
            if (string.IsNullOrEmpty(userId)) return null;

            var key = Key("profile:" + userId);
            if (_cache.TryGetValue(key, out AccessProfile? cached)) return cached;

            AccessProfile? profile;
            try
            {
                profile = await LoadProfileAsync(userId, ct);
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
            {
                _logger.LogWarning("Tables des rôles absentes ({Message}) : droits déduits du jeton. Redémarrez le serveur d'identité.", ex.MessageText);
                profile = FromClaims(user, userId);
            }

            _cache.Set(key, profile, ProfileTtl);
            return profile;
        }

        public async Task<bool> IsBannedAsync(string? email, string? userId, CancellationToken ct = default)
        {
            var bans = await ActiveBansAsync(ct);
            var normalized = BanRules.NormalizeEmail(email);
            return (normalized.Length > 0 && bans.Emails.Contains(normalized))
                || (!string.IsNullOrEmpty(userId) && bans.UserIds.Contains(userId));
        }

        public async Task<bool> IsMaintenanceAsync(CancellationToken ct = default)
        {
            const string key = "admin-access:site-mode";
            if (_cache.TryGetValue(key, out bool cached)) return cached;
            bool maintenance;
            try
            {
                maintenance = (await _modes.GetCurrentAsync())?.Mode == MaintenanceRules.MaintenanceMode;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Mode du site illisible ({Message}) : aucune requête bloquée.", ex.Message);
                return false;
            }
            _cache.Set(key, maintenance, TimeSpan.FromSeconds(15));
            return maintenance;
        }

        private sealed record BanSet(HashSet<string> Emails, HashSet<string> UserIds);

        private async Task<BanSet> ActiveBansAsync(CancellationToken ct)
        {
            var key = Key("bans");
            if (_cache.TryGetValue(key, out BanSet? cached) && cached != null) return cached;

            var set = new BanSet(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
            try
            {
                await using var lease = await OpenAsync(ct);
                await using var cmd = lease.Connection.CreateCommand();
                cmd.CommandText = """
                    SELECT "NormalizedEmail", "UserId" FROM identity."EmailBans"
                    WHERE "LiftedAt" IS NULL AND ("ExpiresAt" IS NULL OR "ExpiresAt" > now())
                    """;
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    if (!reader.IsDBNull(0)) set.Emails.Add(reader.GetString(0));
                    if (!reader.IsDBNull(1)) set.UserIds.Add(reader.GetString(1));
                }
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
            {
                _logger.LogWarning("Table des bannissements absente ({Message}). Redémarrez le serveur d'identité.", ex.MessageText);
            }

            _cache.Set(key, set, BansTtl);
            return set;
        }

        private async Task<AccessProfile?> LoadProfileAsync(string userId, CancellationToken ct)
        {
            await using var lease = await OpenAsync(ct);
            await using var cmd = lease.Connection.CreateCommand();
            cmd.CommandText = """
                SELECT u."Email", u."AdminRoleId", r."Name", r."SystemKey", r."Permissions",
                       EXISTS (SELECT 1 FROM identity."AspNetUserRoles" ur
                               JOIN identity."AspNetRoles" ar ON ar."Id" = ur."RoleId"
                               WHERE ur."UserId" = u."Id" AND ar."NormalizedName" = 'SUPERADMIN') AS is_super
                FROM identity."AspNetUsers" u
                LEFT JOIN identity."AdminRoles" r ON r."Id" = u."AdminRoleId"
                WHERE u."Id" = @id
                """;
            AddParameter(cmd, "id", userId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;

            return AccessProfile.Create(
                userId,
                reader.IsDBNull(0) ? null : reader.GetString(0),
                reader.GetBoolean(5),
                reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4));
        }

        /// <summary>Repli si les tables n'existent pas encore : mêmes droits qu'avant (rôle du jeton).</summary>
        private static AccessProfile FromClaims(ClaimsPrincipal user, string userId)
        {
            var email = user.FindFirstValue("email");
            var roles = user.FindAll("role").Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
            if (roles.Contains("SuperAdmin")) return AccessProfile.Create(userId, email, true, null, null, SystemRoles.SuperAdmin, null);
            if (roles.Contains("Admin")) return AccessProfile.Create(userId, email, false, null, null, SystemRoles.Admin, null);
            return AccessProfile.Customer(userId, email);
        }

        internal static void AddParameter(DbCommand cmd, string name, object? value)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }

        /// <summary>Connexion d'EF ouverte le temps de la requête (refermée si c'est nous qui l'avons ouverte).</summary>
        internal async Task<ConnectionLease> OpenAsync(CancellationToken ct) => await ConnectionLease.OpenAsync(_db, ct);
    }

    /// <summary>Ouvre la connexion du DbContext si besoin, et ne la referme que si elle a été ouverte ici.</summary>
    public sealed class ConnectionLease : IAsyncDisposable
    {
        private readonly bool _opened;

        private ConnectionLease(DbConnection connection, bool opened)
        {
            Connection = connection;
            _opened = opened;
        }

        public DbConnection Connection { get; }

        public static async Task<ConnectionLease> OpenAsync(DbContext db, CancellationToken ct)
        {
            var connection = db.Database.GetDbConnection();
            var opened = false;
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(ct);
                opened = true;
            }
            return new ConnectionLease(connection, opened);
        }

        public async ValueTask DisposeAsync()
        {
            if (_opened) await Connection.CloseAsync();
        }
    }
}
