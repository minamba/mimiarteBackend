namespace Mimiarte.Api.Services.Social
{
    /// <summary>
    /// Réglages Instagram (section <c>Social:Instagram</c>). Les secrets ne sont JAMAIS dans le dépôt :
    /// variables d'environnement IG_USER_ID, META_ACCESS_TOKEN, META_APP_ID, META_APP_SECRET, ou fichier secret
    /// du serveur (droits 600) pointé par <see cref="AccessTokenFile"/>.
    /// </summary>
    public sealed class InstagramOptions
    {
        public const string Section = "Social:Instagram";

        public string? IgUserId { get; set; }
        public string? AccessToken { get; set; }
        public string? AccessTokenFile { get; set; }
        public string? AppId { get; set; }
        public string? AppSecret { get; set; }
        public string GraphBaseUrl { get; set; } = "https://graph.facebook.com";
        public string GraphVersion { get; set; } = "v27.0";
        /// <summary>« essai » (défaut : rien n'est envoyé à Meta) ou « reel » (publication réelle, décidée par Min's).</summary>
        public string PublishMode { get; set; } = "essai";
        public int StatsCacheMinutes { get; set; } = 60;
        /// <summary>Hôtes autorisés pour les médias (ex. mimiarte.com). Vide = tout hôte HTTPS.</summary>
        public List<string> AllowedMediaHosts { get; set; } = new();
        /// <summary>Décalage UTC des heures de online_followers (Meta : heure du Pacifique d'après sa doc, à vérifier).</summary>
        public int OnlineFollowersUtcOffsetHours { get; set; } = -8;
        /// <summary>Relevé des abonnés et des stories (minutes).</summary>
        public int SnapshotMinutes { get; set; } = 60;
        public int ContainerPollSeconds { get; set; } = 30;
        public int ContainerPollMaxSeconds { get; set; } = 300;

        public bool IsRealPublishing => string.Equals(PublishMode, "reel", StringComparison.OrdinalIgnoreCase);

        /// <summary>Complète depuis les variables d'environnement nommées par la demande de Min's (si vides).</summary>
        public InstagramOptions WithEnvironment(Func<string, string?> env)
        {
            IgUserId ??= Blank(env("IG_USER_ID"));
            AccessToken ??= Blank(env("META_ACCESS_TOKEN"));
            AppId ??= Blank(env("META_APP_ID"));
            AppSecret ??= Blank(env("META_APP_SECRET"));
            return this;
        }

        /// <summary>Jeton effectif : réglage/variable, sinon première ligne du fichier secret. Jamais journalisé.</summary>
        public string? ResolveToken(Func<string, string?>? readFile = null)
        {
            if (!string.IsNullOrWhiteSpace(AccessToken)) return AccessToken.Trim();
            if (string.IsNullOrWhiteSpace(AccessTokenFile)) return null;
            readFile ??= p => File.Exists(p) ? File.ReadAllText(p) : null;
            var text = readFile(AccessTokenFile);
            var line = text?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            return string.IsNullOrWhiteSpace(line) ? null : line;
        }

        private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
