using System.Data.Common;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Utils;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Models;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Tous les comptes du site pour l'admin (clients et équipe), avec leur fiche client, leur rôle,
    /// leur bannissement éventuel et leur verrouillage. Lecture par SQL sur les tables du serveur d'identité
    /// (même base) : les gestes sur les comptes passent par le serveur d'identité (/identity-api/admin/users).
    /// Un compte sans fiche client (créé par l'équipe, ou jamais venu dans son espace) reçoit sa fiche ici.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Droit requis")]
    [Route("api/admin/users")]
    public class AdminUsersController : Controller
    {
        private const string TeamSql =
            "(a.is_super OR coalesce(a.role_key IN ('administrateur','superadmin'), false) OR (a.role_key IS NULL AND a.role_id IS NOT NULL AND a.role_permissions <> ''))";

        private readonly MimiarteDatabaseContext _db;
        private readonly IAdminAccessReader _access;
        private readonly ILogger<AdminUsersController> _logger;

        public AdminUsersController(MimiarteDatabaseContext db, IAdminAccessReader access, ILogger<AdminUsersController> logger)
        {
            _db = db;
            _access = access;
            _logger = logger;
        }

        /// <param name="q">Mots cherchés dans le nom, l'e-mail, la ville, le code postal ou le téléphone.</param>
        /// <param name="segment">clients (sans accès admin), equipe (accès admin), bannis ; absent : tous.</param>
        /// <param name="offers">true / false : inscrits ou non aux e-mails d'offres.</param>
        /// <param name="sort">recent (défaut), oldest, name, seen.</param>
        [HttpGet]
        [RequirePermission(AdminPermissions.Clients)]
        [SwaggerResponse(200, "Une page de comptes, le nombre trouvé et les chiffres d'ensemble")]
        public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] string? segment, [FromQuery] bool? offers,
            [FromQuery] string? sort, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            var size = Math.Clamp(pageSize, 1, 200);
            var current = Math.Max(1, page);
            var me = User.FindFirstValue("sub");

            await using var lease = await ConnectionLease.OpenAsync(_db, HttpContext.RequestAborted);
            var conn = lease.Connection;
            await EnsureCustomerRecordsAsync(conn, null);

            // Filtres
            var where = new StringBuilder("WHERE true");
            var parameters = new List<(string, object?)>();
            var words = (q ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5).ToArray();
            for (var i = 0; i < words.Length; i++)
            {
                var like = "%" + words[i].Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
                where.Append($" AND (a.email ILIKE @w{i} OR coalesce(a.first_name,'') ILIKE @w{i} OR coalesce(a.last_name,'') ILIKE @w{i}"
                    + $" OR coalesce(a.phone,'') ILIKE @w{i}"
                    + $" OR EXISTS (SELECT 1 FROM customer_addresses ca WHERE ca.customer_id = a.id AND (ca.city ILIKE @w{i} OR ca.postal_code ILIKE @w{i})))");
                parameters.Add(($"w{i}", like));
            }
            if (offers is bool o)
            {
                where.Append(" AND a.offers_email = @offers");
                parameters.Add(("offers", o));
            }
            switch (segment)
            {
                case "clients": where.Append($" AND NOT {TeamSql}"); break;
                case "equipe": where.Append($" AND {TeamSql}"); break;
                case "bannis": where.Append(" AND a.ban_reason IS NOT NULL"); break;
            }
            // Liste « Tri » de l'admin : comptes verrouillés seulement (demande de l'utilisateur, 23/12/2026).
            if (sort == "locked") where.Append(" AND a.lockout_end > now()");
            var order = sort switch
            {
                "name" => "a.last_name NULLS LAST, a.first_name NULLS LAST, a.email",
                "seen" => "coalesce(a.last_seen_at, a.created_at) DESC",
                "oldest" => "a.created_at",
                "locked" => "a.lockout_end DESC",
                "locked_first" => "(a.lockout_end IS NOT NULL AND a.lockout_end > now()) DESC, a.lockout_end DESC NULLS LAST, a.created_at DESC",
                _ => "a.created_at DESC",
            };

            // Chiffres d'ensemble (tous les comptes)
            object stats;
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = AccountsCte + $"""
                    SELECT count(*),
                           count(*) FILTER (WHERE a.offers_email),
                           count(*) FILTER (WHERE a.email_confirmed),
                           count(*) FILTER (WHERE a.created_at >= now() - interval '30 days'),
                           count(*) FILTER (WHERE a.last_seen_at >= now() - interval '30 days'),
                           count(*) FILTER (WHERE {TeamSql}),
                           count(*) FILTER (WHERE a.ban_reason IS NOT NULL),
                           count(*) FILTER (WHERE a.lockout_end > now())
                    FROM accounts a
                    """;
                await using var r = await cmd.ExecuteReaderAsync();
                await r.ReadAsync();
                stats = new
                {
                    total = r.GetInt64(0),
                    offersEmail = r.GetInt64(1),
                    emailConfirmed = r.GetInt64(2),
                    newLast30Days = r.GetInt64(3),
                    activeLast30Days = r.GetInt64(4),
                    team = r.GetInt64(5),
                    clients = r.GetInt64(0) - r.GetInt64(5),
                    banned = r.GetInt64(6),
                    locked = r.GetInt64(7),
                };
            }

            long found;
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = AccountsCte + $" SELECT count(*) FROM accounts a {where}";
                foreach (var (n, v) in parameters) AdminAccessReader.AddParameter(cmd, n, v);
                found = (long)(await cmd.ExecuteScalarAsync() ?? 0L);
            }

            var items = new List<object>();
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = AccountsCte + $"""
                     SELECT a.id, a.user_id, a.email, a.email_confirmed, a.first_name, a.last_name, a.city, a.country,
                            a.offers_email, a.created_at, a.last_seen_at, a.lockout_end,
                            a.role_id, a.role_name, a.role_key, a.role_permissions, a.is_super,
                            a.ban_reason, a.ban_expires, a.banned_at, {TeamSql} AS is_team
                     FROM accounts a {where}
                     ORDER BY {order}, a.id DESC
                     LIMIT @size OFFSET @skip
                     """;
                foreach (var (n, v) in parameters) AdminAccessReader.AddParameter(cmd, n, v);
                AdminAccessReader.AddParameter(cmd, "size", size);
                AdminAccessReader.AddParameter(cmd, "skip", (current - 1) * size);
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) items.Add(Row(r, me));
            }

            return Ok(new { items, found, page = current, pageSize = size, stats });
        }

        /// <summary>
        /// Met la fiche client d'un compte en accord avec le serveur d'identité, après un geste de l'admin :
        /// création de la fiche si besoin, e-mail recopié, nom et prénom recopiés si <paramref name="names"/>,
        /// fiche supprimée si le compte n'existe plus (les commandes restent, sans lien vers la fiche).
        /// </summary>
        [HttpPost("{userId}/sync")]
        [RequirePermission(AdminPermissions.Utilisateurs)]
        [SwaggerResponse(200, "Fiche à jour : { customerId } (null si le compte a été supprimé)")]
        public async Task<IActionResult> Sync(string userId, [FromQuery] bool names = false)
        {
            // La personne a peut-être changé de rôle ou été bannie : caches vidés.
            _access.Invalidate();

            await using var lease = await ConnectionLease.OpenAsync(_db, HttpContext.RequestAborted);
            var conn = lease.Connection;

            bool exists;
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """SELECT EXISTS (SELECT 1 FROM identity."AspNetUsers" WHERE "Id" = @id)""";
                AdminAccessReader.AddParameter(cmd, "id", userId);
                exists = (bool)(await cmd.ExecuteScalarAsync() ?? false);
            }

            if (!exists)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM customers WHERE user_id = @id";
                AdminAccessReader.AddParameter(cmd, "id", userId);
                var deleted = await cmd.ExecuteNonQueryAsync();
                _logger.LogInformation("Fiche client du compte supprimé {UserId} effacée ({Count}).", userId, deleted);
                return Ok(new { customerId = (int?)null });
            }

            await EnsureCustomerRecordsAsync(conn, userId);
            if (names)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE customers c SET first_name = u."FirstName", last_name = u."LastName", updated_at = now()
                    FROM identity."AspNetUsers" u WHERE u."Id" = c.user_id AND c.user_id = @id
                    """;
                AdminAccessReader.AddParameter(cmd, "id", userId);
                await cmd.ExecuteNonQueryAsync();
            }

            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id FROM customers WHERE user_id = @id";
                AdminAccessReader.AddParameter(cmd, "id", userId);
                var id = await cmd.ExecuteScalarAsync();
                return Ok(new { customerId = id as int? });
            }
        }

        // ---------------------------------------------------------------- SQL

        /// <summary>
        /// Comptes : fiche client + compte (schéma identity) + rôle + bannissement en cours.
        /// Le super-admin est le compte qui a le rôle SuperAdmin d'Identity (unique, fixé par le serveur d'identité).
        /// </summary>
        private const string AccountsCte = """
            WITH accounts AS (
              SELECT c.id, c.user_id, u."Email" AS email, u."EmailConfirmed" AS email_confirmed,
                     c.first_name, c.last_name, fav.city, fav.country, fav.postal_code, c.phone,
                     c.offers_email, c.created_at, c.last_seen_at, u."LockoutEnd" AS lockout_end,
                     r."Id" AS role_id, r."Name" AS role_name, r."SystemKey" AS role_key, coalesce(r."Permissions", '') AS role_permissions,
                     EXISTS (SELECT 1 FROM identity."AspNetUserRoles" ur JOIN identity."AspNetRoles" ar ON ar."Id" = ur."RoleId"
                             WHERE ur."UserId" = u."Id" AND ar."NormalizedName" = 'SUPERADMIN') AS is_super,
                     ban."Reason" AS ban_reason, ban."ExpiresAt" AS ban_expires, ban."BannedAt" AS banned_at
              FROM customers c
              JOIN identity."AspNetUsers" u ON u."Id" = c.user_id
              LEFT JOIN identity."AdminRoles" r ON r."Id" = u."AdminRoleId"
              -- Ville et pays affichés : ceux de l'adresse de livraison favorite (carnet d'adresses).
              LEFT JOIN customer_addresses fav ON fav.customer_id = c.id AND fav.kind = 'livraison' AND fav.is_default
              LEFT JOIN LATERAL (
                SELECT b."Reason", b."ExpiresAt", b."BannedAt" FROM identity."EmailBans" b
                WHERE (b."NormalizedEmail" = u."NormalizedEmail" OR b."UserId" = u."Id")
                  AND b."LiftedAt" IS NULL AND (b."ExpiresAt" IS NULL OR b."ExpiresAt" > now())
                ORDER BY b."BannedAt" DESC LIMIT 1
              ) ban ON true
            )
            """;

        /// <summary>
        /// Crée les fiches client manquantes (un seul compte, ou tous) avec le consentement donné à l'inscription,
        /// et recopie l'e-mail et sa confirmation depuis le serveur d'identité.
        /// </summary>
        private static async Task EnsureCustomerRecordsAsync(DbConnection conn, string? userId)
        {
            await using var cmd = conn.CreateCommand();
            var only = userId == null ? string.Empty : " AND u.\"Id\" = @id";
            cmd.CommandText = $"""
                WITH created AS (
                  INSERT INTO customers (user_id, email, email_confirmed, first_name, last_name,
                                         offers_email, offers_email_updated_at, created_at, last_seen_at)
                  SELECT u."Id", u."Email", u."EmailConfirmed", u."FirstName", u."LastName",
                         u."OffersOptInAt" IS NOT NULL, u."OffersOptInAt", u."CreatedAt", u."LastLoginAt"
                  FROM identity."AspNetUsers" u
                  WHERE u."Email" IS NOT NULL{only}
                    AND NOT EXISTS (SELECT 1 FROM customers c WHERE c.user_id = u."Id")
                  ON CONFLICT (user_id) DO NOTHING
                  RETURNING id, offers_email_updated_at
                )
                INSERT INTO customer_consents (customer_id, type, granted, source, created_at)
                SELECT id, @type, true, @source, offers_email_updated_at FROM created WHERE offers_email_updated_at IS NOT NULL;

                UPDATE customers c SET email = u."Email", email_confirmed = u."EmailConfirmed"
                FROM identity."AspNetUsers" u
                WHERE u."Id" = c.user_id{only} AND u."Email" IS NOT NULL
                  AND (c.email <> u."Email" OR c.email_confirmed <> u."EmailConfirmed");
                """;
            AdminAccessReader.AddParameter(cmd, "type", ConsentTypes.OffersEmail);
            AdminAccessReader.AddParameter(cmd, "source", ConsentSources.Signup);
            if (userId != null) AdminAccessReader.AddParameter(cmd, "id", userId);
            await cmd.ExecuteNonQueryAsync();
        }

        private static object Row(DbDataReader r, string? me)
        {
            string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
            DateTime? D(int i) => r.IsDBNull(i) ? null : DateTime.SpecifyKind(r.GetDateTime(i), DateTimeKind.Utc);

            var isSuper = r.GetBoolean(16);
            var roleKey = S(14);
            var lockout = r.IsDBNull(11) ? (DateTime?)null : r.GetFieldValue<DateTimeOffset>(11).UtcDateTime;
            var userId = r.GetString(1);
            var profile = AccessProfile.Create(userId, null, isSuper, r.IsDBNull(12) ? null : r.GetInt32(12), S(13), roleKey, S(15));
            return new
            {
                id = r.GetInt32(0),
                userId,
                email = r.GetString(2),
                emailConfirmed = r.GetBoolean(3),
                firstName = S(4),
                lastName = S(5),
                city = S(6),
                country = S(7),
                offersEmail = r.GetBoolean(8),
                createdAt = D(9),
                lastSeenAt = D(10),
                lockedUntil = lockout > DateTime.UtcNow ? lockout : null,
                role = new { id = profile.RoleId, name = profile.RoleName, systemKey = profile.RoleSystemKey, opensAdmin = profile.OpensAdmin },
                isSuperAdmin = isSuper,
                isTeam = r.GetBoolean(20),
                isSelf = userId == me,
                banned = r.IsDBNull(17) ? null : new { reason = r.GetString(17), until = D(18), since = D(19) },
            };
        }
    }

    /// <summary>Droits de la personne connectée (pour afficher le menu et les boutons permis) et vidage des caches.</summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [Route("api/admin/access")]
    public class AdminAccessController : Controller
    {
        private readonly IAdminAccessReader _access;

        public AdminAccessController(IAdminAccessReader access) => _access = access;

        [HttpGet("me")]
        [SwaggerResponse(200, "Rôle et droits de la personne connectée")]
        public async Task<IActionResult> Me()
        {
            var profile = await _access.GetProfileAsync(User, HttpContext.RequestAborted);
            if (profile == null) return Unauthorized(new { message = "Session invalide, reconnectez-vous." });
            return Ok(new
            {
                userId = profile.UserId,
                email = profile.Email,
                isSuperAdmin = profile.IsSuperAdmin,
                role = new { id = profile.RoleId, name = profile.RoleName, systemKey = profile.RoleSystemKey },
                permissions = profile.Permissions,
            });
        }

        /// <summary>Vide les caches de droits et de bannis (appelé par l'admin après un changement de rôle ou un bannissement).</summary>
        [HttpPost("refresh")]
        [SwaggerResponse(204, "Caches vidés")]
        public IActionResult Refresh()
        {
            _access.Invalidate();
            return NoContent();
        }
    }
}
