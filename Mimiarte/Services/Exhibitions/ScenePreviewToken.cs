using System.Security.Cryptography;
using System.Text;

namespace Mimiarte.Api.Services.Exhibitions
{
    /// <summary>
    /// Jeton du lien de scène d'un aperçu (admin) : le moteur télécharge le GLB sans connexion (fetch « credentials: omit »),
    /// donc la scène d'une exposition NON publiée n'est servie que par un lien signé, propre à un code et un fichier,
    /// et limité dans le temps. Format : « {expiration unix}-{HMAC-SHA256 en hexadécimal, 32 caractères} ».
    /// Clé tirée au hasard au démarrage : un redémarrage de l'Api invalide les aperçus ouverts (il suffit de recharger).
    /// </summary>
    public static class ScenePreviewToken
    {
        private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

        public static string Create(string code, string file, DateTime expiresUtc)
        {
            var exp = new DateTimeOffset(DateTime.SpecifyKind(expiresUtc, DateTimeKind.Utc)).ToUnixTimeSeconds();
            return $"{exp}-{Sign(code, file, exp)}";
        }

        public static bool IsValid(string? token, string code, string file, DateTime nowUtc)
        {
            var parts = (token ?? string.Empty).Split('-');
            if (parts.Length != 2 || !long.TryParse(parts[0], out var exp)) return false;
            if (DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime <= nowUtc) return false;
            var expected = Encoding.ASCII.GetBytes(Sign(code, file, exp));
            var given = Encoding.ASCII.GetBytes(parts[1]);
            return CryptographicOperations.FixedTimeEquals(expected, given);
        }

        private static string Sign(string code, string file, long exp)
        {
            var mac = HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes($"{code}/{file}/{exp}"));
            return Convert.ToHexString(mac, 0, 16).ToLowerInvariant();
        }
    }
}
