using System.Security.Cryptography;
using System.Text;

namespace Mimiarte.Domain.Emails
{
    /// <summary>
    /// LES LIENS DE DÉSINSCRIPTION SIGNÉS (School IA, JetonDesabonnement) : sans compte ni connexion — demander de se
    /// connecter d'abord, c'est garantir que le client cliquera plutôt sur « Signaler comme spam ». Le jeton porte le
    /// numéro du client, signé (HMAC-SHA256) : personne ne peut en fabriquer un pour un autre.
    ///
    /// Le jeton d'ANNULATION (« Je me suis trompé ») porte une échéance et commence par « annulation. » : il ne peut
    /// jamais passer pour un lien de désinscription, et un vieux lien d'e-mail ne suffit pas à redonner un consentement.
    /// </summary>
    public sealed class UnsubscribeTokens
    {
        private const string Scope = "offres";
        private const string UndoPrefix = "annulation.";
        private readonly byte[] _key;

        public UnsubscribeTokens(byte[] key)
        {
            if (key == null || key.Length < 16) throw new ArgumentException("Clé de désinscription trop courte (16 octets au moins).", nameof(key));
            _key = key;
        }

        /// <summary>Le jeton d'un client (sans échéance : un lien d'e-mail doit marcher des mois plus tard).</summary>
        public string Create(int customerId) => Sign($"{customerId}.{Scope}");

        /// <summary>Le client d'un jeton, ou null s'il est faux, abîmé ou d'une autre nature.</summary>
        public int? Read(string? token)
        {
            var payload = Verify(token);
            if (payload == null || payload.StartsWith(UndoPrefix, StringComparison.Ordinal)) return null;
            var parts = payload.Split('.');
            return parts.Length == 2 && parts[1] == Scope && int.TryParse(parts[0], out var id) && id > 0 ? id : null;
        }

        /// <summary>Le jeton d'annulation, remis à la page qui VIENT de désinscrire, valable <paramref name="validity"/>.</summary>
        public string CreateUndo(int customerId, DateTime nowUtc, TimeSpan validity)
        {
            var expires = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc) + validity).ToUnixTimeSeconds();
            return Sign($"{UndoPrefix}{customerId}.{expires}");
        }

        public bool UndoIsValid(string? token, int customerId, DateTime nowUtc)
        {
            var payload = Verify(token);
            var expected = $"{UndoPrefix}{customerId}.";
            if (payload == null || !payload.StartsWith(expected, StringComparison.Ordinal)) return false;
            return long.TryParse(payload[expected.Length..], out var expires)
                && DateTimeOffset.FromUnixTimeSeconds(expires) > new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc));
        }

        private string Sign(string payload)
        {
            var bytes = Encoding.UTF8.GetBytes(payload);
            return $"{Base64Url(bytes)}.{Base64Url(Mac(bytes))}";
        }

        private string? Verify(string? token)
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 400) return null;
            var parts = token.Split('.');
            if (parts.Length != 2) return null;
            var payload = FromBase64Url(parts[0]);
            var signature = FromBase64Url(parts[1]);
            if (payload == null || signature == null) return null;
            // Comparaison à temps constant : le temps de réponse ne trahit pas la bonne signature.
            if (!CryptographicOperations.FixedTimeEquals(signature, Mac(payload))) return null;
            try { return Encoding.UTF8.GetString(payload); }
            catch (ArgumentException) { return null; }
        }

        private byte[] Mac(byte[] data)
        {
            using var h = new HMACSHA256(_key);
            return h.ComputeHash(data);
        }

        private static string Base64Url(byte[] data) =>
            Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[]? FromBase64Url(string s)
        {
            var b = s.Replace('-', '+').Replace('_', '/');
            switch (b.Length % 4) { case 2: b += "=="; break; case 3: b += "="; break; case 1: return null; }
            try { return Convert.FromBase64String(b); }
            catch (FormatException) { return null; }
        }
    }
}
