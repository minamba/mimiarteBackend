using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Mimiarte.Api.Services.PrintFiles
{
    public interface IPrintFileLinkService
    {
        /// <summary>Lien public temporaire vers le fichier HD d'une œuvre (pour le fournisseur d'impression).</summary>
        string CreateUrl(int artworkId, TimeSpan lifetime);

        /// <summary>Vérifie un jeton (signature + date d'expiration). Null s'il est invalide ou expiré.</summary>
        int? Validate(string token);
    }

    /// <summary>
    /// Liens signés HMAC-SHA256 : « {id}.{expiration}.{signature} ». Sans la clé, impossible de forger un lien,
    /// de deviner celui d'une autre œuvre ou de prolonger sa durée.
    /// Clé : PrintFiles:SigningKey (secret, au moins 32 caractères). Adresse publique : PrintFiles:PublicBaseUrl.
    /// </summary>
    public class PrintFileLinkService : IPrintFileLinkService
    {
        private static readonly byte[] DevKey = RandomNumberGenerator.GetBytes(32);   // dev sans clé : valable jusqu'au redémarrage

        private readonly byte[] _key;
        private readonly string _baseUrl;

        public PrintFileLinkService(IConfiguration config, IWebHostEnvironment env, ILogger<PrintFileLinkService> logger)
        {
            var key = config["PrintFiles:SigningKey"];
            if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
            {
                if (!env.IsDevelopment())
                    throw new InvalidOperationException("PrintFiles:SigningKey manquante ou trop courte (32 caractères minimum).");
                logger.LogWarning("PrintFiles:SigningKey absente : clé temporaire de développement (liens invalides après redémarrage).");
                _key = DevKey;
            }
            else _key = Encoding.UTF8.GetBytes(key);
            _baseUrl = (config["PrintFiles:PublicBaseUrl"] ?? string.Empty).TrimEnd('/');
        }

        public string CreateUrl(int artworkId, TimeSpan lifetime)
        {
            var expires = DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds();
            var payload = $"{artworkId}.{expires}";
            return $"{_baseUrl}/api/print-files/{payload}.{Sign(payload)}";
        }

        public int? Validate(string token)
        {
            var parts = token.Split('.');
            if (parts.Length != 3 || !int.TryParse(parts[0], out var id) || !long.TryParse(parts[1], out var expires)) return null;
            var expected = Encoding.ASCII.GetBytes(Sign($"{parts[0]}.{parts[1]}"));
            var given = Encoding.ASCII.GetBytes(parts[2]);
            if (!CryptographicOperations.FixedTimeEquals(expected, given)) return null;
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() <= expires ? id : null;
        }

        private string Sign(string payload)
        {
            using var hmac = new HMACSHA256(_key);
            return WebEncoders.Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
        }
    }
}
