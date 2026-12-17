using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace Mimiarte.Api.Services.Mailboxes
{
    /// <summary>
    /// LA MESSAGERIE (section « Mailboxes ») : serveurs IMAP/SMTP du domaine, la boîte commune du Support, la clé qui
    /// chiffre les mots de passe des boîtes personnelles. AUCUN SECRET DANS UN FICHIER VERSIONNÉ : le mot de passe du
    /// Support et la clé de chiffrement viennent des user-secrets (développement) ou des variables d'environnement
    /// (Mailboxes__Support__Password, Mailboxes__EncryptionKey ou MIMIARTE_MAILBOX_KEY).
    /// </summary>
    public class MailboxOptions
    {
        public const string Section = "Mailboxes";

        /// <summary>Le seul domaine accepté pour « Ma boîte » (School IA : mimia.fr).</summary>
        public string Domain { get; set; } = "mimiarte.com";

        /// <summary>Serveur IMAP (réception) — 993 : TLS dès la connexion.</summary>
        public string ImapHost { get; set; } = "mail.mimiarte.com";
        public int ImapPort { get; set; } = 993;

        /// <summary>Serveur SMTP (envoi des réponses) ; vide : EmailSettings:SmtpHost. 465 : SSL dès la connexion, 587 : STARTTLS.</summary>
        public string? SmtpHost { get; set; }
        public int SmtpPort { get; set; } = 465;

        /// <summary>
        /// Phrase secrète du chiffrement des mots de passe des boîtes (la clé AES en est l'empreinte SHA-256). FACULTATIVE :
        /// sans elle, les mots de passe sont chiffrés par ASP.NET Core Data Protection (clés dans <see cref="KeysPath"/>).
        /// </summary>
        public string? EncryptionKey { get; set; }

        /// <summary>Dossier des clés Data Protection (vide : Storage:PrivatePath/.keys, sinon l'emplacement par défaut d'ASP.NET).</summary>
        public string? KeysPath { get; set; }

        /// <summary>Messages par page dans la liste de gauche (School IA : dix).</summary>
        public int PageSize { get; set; } = 10;

        /// <summary>Délai d'une connexion IMAP/SMTP (ms).</summary>
        public int TimeoutMs { get; set; } = 20000;

        public SupportMailboxOptions Support { get; set; } = new();
    }

    /// <summary>La boîte commune du Support : connectée d'office pour qui a le droit « Boîte Support ».</summary>
    public class SupportMailboxOptions
    {
        public string Address { get; set; } = "support@mimiarte.com";
        /// <summary>Le nom affiché sur les réponses (« Support Mimiarte »).</summary>
        public string Name { get; set; } = "Support Mimiarte";
        /// <summary>L'identifiant IMAP/SMTP s'il diffère de l'adresse.</summary>
        public string? User { get; set; }
        /// <summary>
        /// REPLI FACULTATIF (user-secrets ou variable Mailboxes__Support__Password) : le mot de passe saisi par le
        /// super-admin depuis l'écran (enregistré chiffré en base) PRIME ; celui-ci ne sert qu'en son absence.
        /// </summary>
        public string? Password { get; set; }
        /// <summary>La fonction affichée sous le nom, si aucune n'est saisie dans Signatures.</summary>
        public string DefaultTitle { get; set; } = "Service client";

        /// <summary>Un mot de passe de repli dans la configuration.</summary>
        public bool Configured => !string.IsNullOrWhiteSpace(Address) && !string.IsNullOrWhiteSpace(Password);
    }

    /// <summary>
    /// LE MOT DE PASSE DES BOÎTES PERSONNELLES, CHIFFRÉ — comme School IA (ChiffrementBoites) : AES-GCM authentifié,
    /// nonce aléatoire à chaque chiffrement, jamais haché ni gardé en clair (il faut le relire pour ouvrir la boîte).
    /// LA CLÉ VIT HORS DU CODE ET DE LA BASE : une copie de la base volée sans elle ne donne aucun mot de passe.
    /// Sans clé, la fonction est indisponible (rien n'est enregistré). Changer la clé rend les mots de passe gardés
    /// illisibles : chacun les ressaisit, rien d'autre ne casse.
    /// </summary>
    public interface IMailboxSecretProtector
    {
        bool Available { get; }
        string Protect(string plain);
        /// <summary>Null si le texte a été chiffré avec une autre clé, ou altéré.</summary>
        string? Unprotect(string protectedText);
    }

    /// <summary>
    /// Deux façons de chiffrer, la première disponible : (1) AES-GCM avec la clé Mailboxes:EncryptionKey (ou la variable
    /// MIMIARTE_MAILBOX_KEY) — exactement School IA ; (2) sinon ASP.NET Core Data Protection (AES-256-CBC + HMAC, clés
    /// tournantes conservées dans Mailboxes:KeysPath, protégées par DPAPI sous Windows). Les textes Data Protection portent
    /// le préfixe « dp: » : chacun se relit avec le bon moyen, même si une clé AES est posée plus tard.
    /// </summary>
    public class MailboxSecretProtector : IMailboxSecretProtector
    {
        public const string EnvironmentVariable = "MIMIARTE_MAILBOX_KEY";
        public const string DataProtectionPrefix = "dp:";
        public const string Purpose = "Mimiarte.Mailboxes.Password.v1";
        private const int NonceSize = 12;
        private const int TagSize = 16;
        private readonly byte[]? _key;
        private readonly IDataProtector? _dp;

        public MailboxSecretProtector(string? secret, IDataProtector? dataProtector = null)
        {
            if (!string.IsNullOrWhiteSpace(secret)) _key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
            _dp = dataProtector;
        }

        /// <summary>La clé AES depuis la configuration ou la variable d'environnement ; Data Protection sinon.</summary>
        public static MailboxSecretProtector FromConfiguration(IConfiguration config, IDataProtectionProvider? provider, ILogger logger)
        {
            var secret = config[$"{MailboxOptions.Section}:EncryptionKey"] ?? Environment.GetEnvironmentVariable(EnvironmentVariable);
            if (string.IsNullOrWhiteSpace(secret))
                logger.LogInformation("Messagerie : mots de passe des boîtes chiffrés par Data Protection (pas de Mailboxes:EncryptionKey).");
            return new MailboxSecretProtector(secret, provider?.CreateProtector(Purpose));
        }

        public bool Available => _key != null || _dp != null;

        public string Protect(string plain)
        {
            if (_key == null)
            {
                if (_dp == null) throw new InvalidOperationException("Aucun moyen de chiffrer les mots de passe des boîtes.");
                return DataProtectionPrefix + _dp.Protect(plain);
            }
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var data = Encoding.UTF8.GetBytes(plain);
            var cipher = new byte[data.Length];
            var tag = new byte[TagSize];
            using var aes = new AesGcm(_key, TagSize);
            aes.Encrypt(nonce, data, cipher, tag);
            return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
        }

        public string? Unprotect(string protectedText)
        {
            try
            {
                if (protectedText.StartsWith(DataProtectionPrefix, StringComparison.Ordinal))
                    return _dp?.Unprotect(protectedText[DataProtectionPrefix.Length..]);
                if (_key == null) return null;
                var all = Convert.FromBase64String(protectedText);
                if (all.Length < NonceSize + TagSize) return null;
                var plain = new byte[all.Length - NonceSize - TagSize];
                using var aes = new AesGcm(_key, TagSize);
                aes.Decrypt(all.AsSpan(0, NonceSize), all.AsSpan(NonceSize + TagSize), all.AsSpan(NonceSize, TagSize), plain);
                return Encoding.UTF8.GetString(plain);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return null;
            }
        }
    }
}
