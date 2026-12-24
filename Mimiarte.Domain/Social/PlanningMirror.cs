using System.Globalization;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Social
{
    // Image du VRAI planning automatique (docs/instagram/planning.json de l'équipe, publié par publier.py en cron),
    // envoyée par synchro-planning.py à chaque changement. LECTURE SEULE pour le site : cette image n'est JAMAIS lue
    // par la tâche de publication (SocialPublishingWorker ne lit que social_posts) ; elle ne publie rien.
    // Min's, Telegram 24/12/2026 17:02 : « je veux des mini card pour chaque reseaux comme la on a pour ig, je veux un avec FB ».

    /// <summary>Story liée à une publication, sur un réseau.</summary>
    public sealed record PlanningMirrorStory(string State, string? Detail = null);

    /// <summary>Une mini card : un réseau, son état propre, son id et son lien.</summary>
    public sealed record PlanningMirrorChannel(string Network, string State, string? Detail = null, string? MediaId = null,
        string? Link = null, PlanningMirrorStory? Story = null);

    /// <summary>Une publication du planning (id de planning.json), avec une mini card par réseau.</summary>
    public sealed record PlanningMirrorItem(string Id, string ScheduledAtParis, string Kind, string? Title, string? Reference,
        List<PlanningMirrorChannel> Channels);

    /// <summary>Corps envoyé par l'équipe : empreinte sha256 de l'image (calculée par l'envoyeur) et les publications.</summary>
    public sealed record PlanningMirrorSnapshot(string SourceSha256, DateTime? GeneratedAtUtc, List<PlanningMirrorItem>? Items);

    /// <summary>Image gardée par le site.</summary>
    public sealed record PlanningMirrorRecord(string SourceSha256, DateTime? GeneratedAtUtc, DateTime ReceivedAtUtc,
        IReadOnlyList<PlanningMirrorItem> Items);

    public static class PlanningMirrorRules
    {
        public const int MaxItems = 1000;
        public const int MaxBodyBytes = 1024 * 1024;
        public static readonly string[] Networks = { SocialNetworks.Instagram, SocialNetworks.Facebook };
        /// <summary>Mêmes codes que les états du planning du site, plus « NonPrevu » (pas sur ce réseau).</summary>
        public static readonly string[] States =
            { "AValider", "Programme", "PublicationEnCours", "Publie", "Annule", "Echec", "NonPrevu" };
        public static readonly string[] StoryStates =
            { "Programme", "PublicationEnCours", "Publie", "Annule", "Echec", "SansStory", "NonPrevu" };
        public static readonly string[] Kinds = { "Reel", "Carousel", "Post", "Story" };

        private static readonly Regex Sha = new("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
        private static readonly Regex Id = new("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant);
        private static readonly Regex MediaId = new("^[0-9A-Za-z_]{1,100}$", RegexOptions.CultureInvariant);
        private static readonly string[] LinkHosts = { "www.instagram.com", "instagram.com", "www.facebook.com", "facebook.com" };

        /// <summary>Erreurs lisibles (vide = image acceptée). Aucun lien autre que https Instagram ou Facebook.</summary>
        public static List<string> Validate(PlanningMirrorSnapshot? s)
        {
            var e = new List<string>();
            if (s is null) { e.Add("corps absent"); return e; }
            if (s.SourceSha256 is null || !Sha.IsMatch(s.SourceSha256)) e.Add("sourceSha256 : 64 caractères hexadécimaux minuscules attendus");
            if (s.Items is null) { e.Add("items absent"); return e; }
            if (s.Items.Count > MaxItems) e.Add($"plus de {MaxItems} publications");
            var ids = new HashSet<string>();
            foreach (var (it, n) in s.Items.Select((x, i) => (x, i + 1)))
            {
                var at = $"publication {n}";
                if (it is null) { e.Add($"{at} : vide"); continue; }
                if (it.Id is null || !Id.IsMatch(it.Id)) e.Add($"{at} : id invalide");
                else if (!ids.Add(it.Id)) e.Add($"{at} : id {it.Id} en double");
                if (!DateTime.TryParseExact(it.ScheduledAtParis, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    e.Add($"{at} : date « AAAA-MM-JJTHH:MM » attendue");
                if (!Kinds.Contains(it.Kind)) e.Add($"{at} : format inconnu");
                if ((it.Title?.Length ?? 0) > 200) e.Add($"{at} : titre trop long");
                if ((it.Reference?.Length ?? 0) > 20) e.Add($"{at} : référence trop longue");
                var chans = it.Channels ?? new List<PlanningMirrorChannel>();
                if (chans.Count == 0 || chans.Count > Networks.Length) e.Add($"{at} : 1 à {Networks.Length} réseaux attendus");
                if (chans.Select(c => c?.Network).Distinct().Count() != chans.Count) e.Add($"{at} : réseau en double");
                foreach (var c in chans)
                {
                    if (c is null) { e.Add($"{at} : réseau vide"); continue; }
                    var w = $"{at} {c.Network}";
                    if (!Networks.Contains(c.Network)) e.Add($"{at} : réseau inconnu");
                    if (!States.Contains(c.State)) e.Add($"{w} : état inconnu");
                    if ((c.Detail?.Length ?? 0) > 500) e.Add($"{w} : détail trop long");
                    if (c.MediaId is not null && !MediaId.IsMatch(c.MediaId)) e.Add($"{w} : id de média invalide");
                    if (c.Link is not null && !IsAllowedLink(c.Link)) e.Add($"{w} : lien refusé (https Instagram ou Facebook seulement)");
                    if (c.Story is not null && !StoryStates.Contains(c.Story.State)) e.Add($"{w} : état de story inconnu");
                    if ((c.Story?.Detail?.Length ?? 0) > 300) e.Add($"{w} : détail de story trop long");
                }
            }
            return e;
        }

        public static bool IsAllowedLink(string link) =>
            link.Length <= 500 && Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
            && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo) && LinkHosts.Contains(u.Host);
    }
}
