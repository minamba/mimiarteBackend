using System.Security.Cryptography;
using System.Text;

namespace Mimiarte.Domain.Social
{
    /// <summary>Format d'une publication (liste « Format » de Min's, 22/12/2026 19:32).</summary>
    public enum SocialPostKind { Post, Carousel, Reel, Story, Video, Tweet, Short }

    /// <summary>
    /// États du planning (codes stockés en base). Libellés affichés (Min's, 22/12/2026) :
    /// Brouillon = « Idée », AValider = « Prévu », ValideParMins = « Prêt », Programme = « Programmé »,
    /// PublicationEnCours, Publie = « Publié », Annule = « Annulé », Echec = « Échec ».
    /// </summary>
    public static class SocialPostStatus
    {
        public const string Draft = "Brouillon";
        public const string PendingApproval = "AValider";
        public const string Approved = "ValideParMins";
        public const string Scheduled = "Programme";
        public const string Publishing = "PublicationEnCours";
        public const string Published = "Publie";
        public const string Cancelled = "Annule";
        public const string Failed = "Echec";

        public static readonly string[] All = { Draft, PendingApproval, Approved, Scheduled, Publishing, Published, Cancelled, Failed };

        /// <summary>Libellé affiché (même texte que le front).</summary>
        public static string Label(string code) => code switch
        {
            Draft => "Idée", PendingApproval => "Prévu", Approved => "Prêt", Scheduled => "Programmé",
            Publishing => "Publication en cours", Published => "Publié", Cancelled => "Annulé", Failed => "Échec", _ => code,
        };

        /// <summary>Libellé (« Idée », « Prévu »…) ou code → code ; null si inconnu.</summary>
        public static string? Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            foreach (var c in All)
                if (string.Equals(c, t, StringComparison.OrdinalIgnoreCase) || string.Equals(Label(c), t, StringComparison.OrdinalIgnoreCase))
                    return c;
            return t.ToLowerInvariant() switch { "idee" => Draft, "prevu" => PendingApproval, "pret" => Approved, "annule" => Cancelled, _ => null };
        }
    }

    /// <summary>Une publication du planning (règles pures, sans base).</summary>
    public sealed class SocialPost
    {
        public int Id { get; set; }
        /// <summary>instagram, facebook, x, youtube, tiktok (voir <see cref="SocialNetworks"/>).</summary>
        public string Network { get; set; } = SocialNetworks.Instagram;
        public SocialPostKind Kind { get; set; } = SocialPostKind.Post;
        /// <summary>Titre court affiché dans le calendrier.</summary>
        public string Title { get; set; } = string.Empty;
        /// <summary>Heure prévue, toujours en UTC.</summary>
        public DateTime ScheduledAtUtc { get; set; }
        public int? ArtworkId { get; set; }
        /// <summary>URL HTTPS publiques des médias (1 ; carrousel 2 à 10). Vide permis pour une idée.</summary>
        public List<string> MediaUrls { get; set; } = new();
        public string Caption { get; set; } = string.Empty;
        public string Hashtags { get; set; } = string.Empty;
        /// <summary>Étiquette (Exclu, Nouvelle collection, Coulisses…) : nom d'une étiquette de la liste.</summary>
        public string? Label { get; set; }
        /// <summary>Responsable (ex. Slimane).</summary>
        public string? Owner { get; set; }
        /// <summary>Repère (ex. IG-07).</summary>
        public string? Reference { get; set; }
        /// <summary>Notes libres (Condition, Objectif…).</summary>
        public string? Notes { get; set; }
        public string Status { get; set; } = SocialPostStatus.Draft;
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAtUtc { get; set; }
        /// <summary>Empreinte du contenu au moment de la validation : un contenu modifié perd sa validation.</summary>
        public string? ApprovedHash { get; set; }
        public string? ContainerId { get; set; }
        /// <summary>Id du média publié (Id Instagram).</summary>
        public string? IgMediaId { get; set; }
        /// <summary>Lien du post publié.</summary>
        public string? Permalink { get; set; }
        public string? LastError { get; set; }
        /// <summary>Message d'échec précédent (règle : deux échecs identiques = on arrête).</summary>
        public string? PreviousError { get; set; }
        public int Attempts { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public DateTime? PublishingStartedAtUtc { get; set; }

        /// <summary>Texte envoyé au réseau : légende puis hashtags.</summary>
        public string FullCaption()
        {
            var tags = (Hashtags ?? string.Empty).Trim();
            var cap = (Caption ?? string.Empty).TrimEnd();
            return tags.Length == 0 ? cap : (cap.Length == 0 ? tags : cap + "\n\n" + tags);
        }

        /// <summary>
        /// Empreinte sha256 de ce qui part chez le réseau (réseau, format, médias, texte, œuvre). L'horaire n'en fait
        /// pas partie : le responsable des réseaux choisit l'heure après la validation de Min's (22/12/2026 19:32).
        /// </summary>
        public string ContentHash()
        {
            var s = string.Join("\u001f", Network, Kind.ToString(), ArtworkId?.ToString() ?? "",
                string.Join("\u001e", MediaUrls), Caption ?? "", Hashtags ?? "");
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
        }
    }

    /// <summary>Une étiquette du planning (liste modifiable par l'admin).</summary>
    public sealed record SocialLabel(int Id, string Name, string Color);
}
