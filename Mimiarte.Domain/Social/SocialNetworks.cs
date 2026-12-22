namespace Mimiarte.Domain.Social
{
    /// <summary>Fiche d'un réseau : formats acceptés et ce qu'il faut pour le connecter.</summary>
    public sealed record SocialNetworkInfo(string Key, string Name, string Short, IReadOnlyList<SocialPostKind> Kinds, string ConnectHint);

    /// <summary>
    /// Réseaux du planning (Min's, 22/12/2026 19:33 : « on n'a que Insta, mais on va s'étendre petit à petit »).
    /// Un réseau non connecté reçoit des idées et du « Prévu », jamais de publication automatique.
    /// </summary>
    public static class SocialNetworks
    {
        public const string Facebook = "facebook";
        public const string Instagram = "instagram";
        public const string X = "x";
        public const string YouTube = "youtube";
        public const string TikTok = "tiktok";

        /// <summary>Ordre de la barre d'icônes : Facebook, Instagram, X, YouTube, TikTok.</summary>
        public static readonly IReadOnlyList<SocialNetworkInfo> All = new[]
        {
            new SocialNetworkInfo(Facebook, "Facebook", "FB",
                new[] { SocialPostKind.Post, SocialPostKind.Reel, SocialPostKind.Video, SocialPostKind.Story },
                "Même jeton Meta que pour Instagram, avec le droit pages_read_engagement sur la page Mimiarte : connecteur à écrire."),
            new SocialNetworkInfo(Instagram, "Instagram", "IG",
                new[] { SocialPostKind.Post, SocialPostKind.Reel, SocialPostKind.Carousel, SocialPostKind.Story },
                "Compte professionnel Instagram relié à la page Facebook, jeton d'utilisateur système déposé sur le serveur."),
            new SocialNetworkInfo(X, "X", "X", new[] { SocialPostKind.Tweet, SocialPostKind.Video },
                "Accès à l'API X (formule payante) et une app X Developer."),
            new SocialNetworkInfo(YouTube, "YouTube", "YT", new[] { SocialPostKind.Short, SocialPostKind.Video },
                "Compte Google de la chaîne et une clé API YouTube Data (projet Google Cloud)."),
            new SocialNetworkInfo(TikTok, "TikTok", "TT", new[] { SocialPostKind.Video },
                "Une app TikTok for Developers (Content Posting API) validée par TikTok."),
        };

        public static SocialNetworkInfo? Find(string? key) =>
            All.FirstOrDefault(n => string.Equals(n.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase));

        public static bool Accepts(string? network, SocialPostKind kind) => Find(network)?.Kinds.Contains(kind) == true;
    }
}
