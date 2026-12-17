using System.Globalization;
using System.Security.Claims;
using Mimiarte.Domain.Models;

namespace Mimiarte.Api.Utils
{
    /// <summary>Le client connecté, d'après les claims du jeton d'accès (même lecture que AccountController).</summary>
    public static class CustomerClaims
    {
        public static CustomerIdentity? ToCustomerIdentity(this ClaimsPrincipal user)
        {
            if (user.Identity?.IsAuthenticated != true) return null;
            var userId = user.FindFirstValue("sub");
            var email = user.FindFirstValue("email");
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(email)) return null;

            var optIn = DateTime.TryParse(user.FindFirstValue("offers_optin"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : (DateTime?)null;

            return new CustomerIdentity(
                userId,
                email,
                string.Equals(user.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase),
                user.FindFirstValue("given_name"),
                user.FindFirstValue("family_name"),
                optIn,
                user.FindFirstValue("country"));
        }

        /// <summary>Auteur d'une action de l'admin (journal).</summary>
        public static string Author(this ClaimsPrincipal user)
            => user.FindFirstValue("email") ?? user.FindFirstValue("name") ?? user.Identity?.Name ?? "admin";
    }
}
