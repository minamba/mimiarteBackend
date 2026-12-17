namespace Mimiarte.IdentityServer.Data
{
    /// <summary>
    /// Rôle de l'admin (schéma « identity », table AdminRoles) : rôles système (Client, Administrateur,
    /// Super-admin) et rôles personnalisés créés par le super-admin, avec leurs droits par section.
    /// Les droits sont gardés en liste séparée par des virgules (clés de Mimiarte.Security.AdminPermissions).
    /// </summary>
    public class AdminRole
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        /// <summary>Clés des droits séparées par des virgules (ignoré pour les rôles système).</summary>
        public string Permissions { get; set; } = string.Empty;

        /// <summary>client, administrateur ou superadmin pour un rôle système ; null pour un rôle personnalisé.</summary>
        public string? SystemKey { get; set; }

        public string? Description { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }
    }

    /// <summary>
    /// Bannissement d'une adresse e-mail (table EmailBans). Jamais effacé : la levée est datée et signée,
    /// ce qui garde l'historique. Survit à la suppression du compte.
    /// </summary>
    public class EmailBan
    {
        public long Id { get; set; }
        public string Email { get; set; } = string.Empty;
        /// <summary>E-mail en majuscules (comme NormalizedEmail d'Identity) : sert aux recherches.</summary>
        public string NormalizedEmail { get; set; } = string.Empty;
        /// <summary>Compte visé au moment du bannissement (peut avoir été supprimé depuis).</summary>
        public string? UserId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public DateTime BannedAt { get; set; } = DateTime.UtcNow;
        public string? BannedByUserId { get; set; }
        public string? BannedByEmail { get; set; }
        /// <summary>Fin du bannissement ; null : définitif.</summary>
        public DateTime? ExpiresAt { get; set; }
        public DateTime? LiftedAt { get; set; }
        public string? LiftedByUserId { get; set; }
        public string? LiftedByEmail { get; set; }
    }

    /// <summary>Journal d'audit des comptes (table UserAuditLog) : qui a fait quoi, sur quel compte, quand.</summary>
    public class UserAuditEntry
    {
        public long Id { get; set; }
        public DateTime At { get; set; } = DateTime.UtcNow;
        public string? ActorUserId { get; set; }
        public string? ActorEmail { get; set; }
        public string? TargetUserId { get; set; }
        public string? TargetEmail { get; set; }
        /// <summary>Clé de Mimiarte.Security.AuditActions.</summary>
        public string Action { get; set; } = string.Empty;
        /// <summary>Précisions lisibles (ex. « Client → Préparateur commandes »). Jamais de mot de passe.</summary>
        public string? Details { get; set; }
    }
}
