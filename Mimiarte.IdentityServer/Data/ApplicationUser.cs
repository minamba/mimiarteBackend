using Microsoft.AspNetCore.Identity;

namespace Mimiarte.IdentityServer.Data
{
    public class ApplicationUser : IdentityUser
    {
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? LastLoginAt { get; set; }

        /// <summary>Pays du client (code ISO à 2 lettres), choisi à l'inscription (obligatoire depuis le 2026-12-16).</summary>
        public string? Country { get; set; }

        /// <summary>Langue du site à l'inscription, puis à la dernière connexion (fr, en, de, es, it, ar, zh) : e-mails du compte.</summary>
        public string? Language { get; set; }

        /// <summary>
        /// Date à laquelle le client a coché « recevoir les offres par e-mail » à l'inscription (null : non coché).
        /// Transmise une seule fois à l'Api (claim « offers_optin ») qui tient ensuite le consentement et son journal.
        /// </summary>
        public DateTime? OffersOptInAt { get; set; }

        /// <summary>Rôle de l'admin (table AdminRoles). Null : simple client.</summary>
        public int? AdminRoleId { get; set; }
        public AdminRole? AdminRole { get; set; }
    }
}
