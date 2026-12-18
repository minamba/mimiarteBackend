using System.Text.RegularExpressions;

namespace Mimiarte.Api.Services.Media
{
    /// <summary>
    /// En-tête Cache-Control des fichiers publics servis sous /media.
    /// - Vignettes versionnées (…-800w-v1.webp) : cache d'un an « immutable » (un changement de réglage change le nom).
    /// - Images envoyées par l'admin (nom = GUID de 32 caractères, FileStorageService) : jamais réécrites ;
    ///   une image remplacée reçoit un NOUVEAU nom (l'ancien est supprimé) → elles sont versionnées par construction.
    /// - Tout autre nom (ex. démo « demo-horizons-*.webp », copiée avec overwrite) : cache court (1 h), sinon
    ///   une image remplacée sous le même nom resterait invisible pendant un an.
    /// </summary>
    public static class MediaCachePolicy
    {
        public const string Immutable = "public, max-age=31536000, immutable";
        public const string Short = "public, max-age=3600";

        private static readonly Regex Thumbnail = new(@"^/[A-Za-z0-9-]+/vignettes/[A-Za-z0-9_-]+-\d+w-v\d+\.webp$", RegexOptions.CultureInvariant);
        private static readonly Regex GuidName = new(@"^/[A-Za-z0-9-]+/[0-9a-f]{32}\.(webp|jpg|png)$", RegexOptions.CultureInvariant);

        /// <param name="requestPath">Adresse demandée, ex. « /media/artworks/0a1b….webp ».</param>
        /// <param name="mediaPrefix">Préfixe public des médias (Storage:PublicRequestPath, « /media » par défaut).</param>
        public static string For(string? requestPath, string mediaPrefix = "/media")
        {
            var prefix = mediaPrefix.TrimEnd('/') + "/";
            if (requestPath == null || !requestPath.StartsWith(prefix, StringComparison.Ordinal)) return Short;
            var relative = requestPath[(prefix.Length - 1)..];
            return Thumbnail.IsMatch(relative) || GuidName.IsMatch(relative) ? Immutable : Short;
        }
    }
}
