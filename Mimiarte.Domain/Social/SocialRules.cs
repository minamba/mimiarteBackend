namespace Mimiarte.Domain.Social
{
    /// <summary>Résultat d'une règle : ok, ou un code d'erreur et un message pour l'admin.</summary>
    public sealed record RuleResult(bool Ok, string? Code = null, string? Message = null)
    {
        public static readonly RuleResult Success = new(true);
        public static RuleResult Fail(string code, string message) => new(false, code, message);
    }

    /// <summary>Contenu saisi par l'admin (création ou modification). Heure de Paris.</summary>
    public sealed record SocialPostInput(
        SocialPostKind Kind, DateTime ScheduledAtParis, int? ArtworkId, IReadOnlyList<string> MediaUrls,
        string? Caption, string? Hashtags, string Network = SocialNetworks.Instagram, string? Title = null,
        string? Label = null, string? Owner = null, string? Reference = null, string? Notes = null);

    /// <summary>
    /// Règles pures du planning : contenu, heure de Paris → UTC, anti-doublon, transitions.
    /// Idée → Prévu → Prêt (Min's seul) → Programmé → Publié ; Annulé et Échec à part.
    /// </summary>
    public static class SocialRules
    {
        public const int MaxCaptionLength = 2200;   // limite Instagram (légende + hashtags)
        public const int MaxHashtags = 30;          // limite Instagram
        public const int MaxCarouselItems = 10;
        public const int MaxTitleLength = 200;
        public const int MaxNotesLength = 4000;
        public const int MaxShortField = 100;

        private static readonly TimeZoneInfo Paris = FindParis();

        private static TimeZoneInfo FindParis()
        {
            foreach (var id in new[] { "Europe/Paris", "Romance Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { }
            }
            throw new InvalidOperationException("Fuseau Europe/Paris introuvable.");
        }

        /// <summary>Heure de Paris (saisie de l'admin) → UTC (Paris − 1 h l'hiver, − 2 h l'été).</summary>
        public static DateTime ParisToUtc(DateTime paris) =>
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(paris, DateTimeKind.Unspecified), Paris);

        public static DateTime UtcToParis(DateTime utc) =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Paris);

        public static DateOnly ParisDay(DateTime utc) => DateOnly.FromDateTime(UtcToParis(utc));

        public static int CountHashtags(string? text) =>
            string.IsNullOrEmpty(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Count(w => w.StartsWith('#') && w.Length > 1);

        /// <summary>
        /// Contrôle du contenu saisi. Une idée peut n'avoir aucun média (la vidéo arrive plus tard) ;
        /// les médias présents sont contrôlés tout de suite. <paramref name="allowedHosts"/> vide = tout hôte HTTPS.
        /// </summary>
        public static RuleResult Validate(SocialPostInput input, IReadOnlyCollection<string> allowedHosts)
        {
            var net = SocialNetworks.Find(input.Network);
            if (net is null) return RuleResult.Fail("RESEAU_INVALIDE", $"Réseau inconnu : {input.Network}.");
            if (!net.Kinds.Contains(input.Kind))
                return RuleResult.Fail("FORMAT_INCOMPATIBLE",
                    $"{net.Name} n'accepte pas le format {input.Kind} (formats : {string.Join(", ", net.Kinds)}).");
            if ((input.Title ?? "").Trim().Length > MaxTitleLength)
                return RuleResult.Fail("TITRE_TROP_LONG", $"Titre : {MaxTitleLength} caractères au plus.");
            if ((input.Notes ?? "").Length > MaxNotesLength)
                return RuleResult.Fail("NOTES_TROP_LONGUES", $"Notes : {MaxNotesLength} caractères au plus.");
            foreach (var (name, v) in new[] { ("Étiquette", input.Label), ("Responsable", input.Owner), ("Repère", input.Reference) })
                if ((v ?? "").Trim().Length > MaxShortField)
                    return RuleResult.Fail("CHAMP_TROP_LONG", $"{name} : {MaxShortField} caractères au plus.");

            var urls = input.MediaUrls ?? Array.Empty<string>();
            if (urls.Count > 0)
            {
                var m = CheckMedia(input.Kind, input.Network, urls, allowedHosts);
                if (!m.Ok) return m;
            }

            var post = new SocialPost { Caption = input.Caption ?? "", Hashtags = input.Hashtags ?? "" };
            var full = post.FullCaption();
            if (full.Length > MaxCaptionLength)
                return RuleResult.Fail("LEGENDE_TROP_LONGUE", $"Légende et hashtags : {full.Length} caractères (maximum {MaxCaptionLength}).");
            var tags = CountHashtags(full);
            if (tags > MaxHashtags)
                return RuleResult.Fail("TROP_DE_HASHTAGS", $"{tags} hashtags (maximum {MaxHashtags}).");
            return RuleResult.Success;
        }

        /// <summary>Médias complets et conformes (exigé pour passer à « Prêt »).</summary>
        public static RuleResult CheckMedia(SocialPostKind kind, string network, IReadOnlyList<string> urls,
            IReadOnlyCollection<string> allowedHosts)
        {
            if (kind == SocialPostKind.Carousel)
            {
                if (urls.Count < 2 || urls.Count > MaxCarouselItems)
                    return RuleResult.Fail("MEDIAS_INVALIDES", $"Un carrousel compte de 2 à {MaxCarouselItems} médias.");
            }
            else if (kind != SocialPostKind.Tweet && urls.Count != 1)
                return RuleResult.Fail("MEDIAS_INVALIDES", "Ce format demande exactement un média (lien du visuel).");
            else if (kind == SocialPostKind.Tweet && urls.Count > 4)
                return RuleResult.Fail("MEDIAS_INVALIDES", "Un tweet compte 4 médias au plus.");

            var instagram = string.Equals(network, SocialNetworks.Instagram, StringComparison.OrdinalIgnoreCase);
            foreach (var raw in urls)
            {
                if (!Uri.TryCreate(raw, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
                    return RuleResult.Fail("MEDIA_URL_INVALIDE", $"Le média doit être une adresse HTTPS publique : {raw}");
                if (allowedHosts.Count > 0 && !allowedHosts.Any(h => u.Host.Equals(h, StringComparison.OrdinalIgnoreCase)
                        || u.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
                    return RuleResult.Fail("MEDIA_HOTE_REFUSE", $"Hôte non autorisé pour les médias : {u.Host}");
                if (!instagram) continue;
                var path = u.AbsolutePath.ToLowerInvariant();
                bool jpg = path.EndsWith(".jpg") || path.EndsWith(".jpeg"), vid = path.EndsWith(".mp4") || path.EndsWith(".mov");
                if (kind == SocialPostKind.Reel && !vid)
                    return RuleResult.Fail("MEDIA_FORMAT", "Un Reel demande une vidéo .mp4 ou .mov.");
                if (kind == SocialPostKind.Post && !jpg)
                    return RuleResult.Fail("MEDIA_FORMAT", "Instagram n'accepte que le JPEG pour une image.");
                if (kind is SocialPostKind.Carousel or SocialPostKind.Story && !(jpg || vid))
                    return RuleResult.Fail("MEDIA_FORMAT", "Médias acceptés : JPEG, ou vidéo .mp4 / .mov.");
            }
            return RuleResult.Success;
        }

        /// <summary>
        /// Anti-doublon : un autre post actif du même réseau, même format, même premier média, même jour de Paris
        /// (la story d'un Reel du même fichier reste permise : règle R031).
        /// </summary>
        public static RuleResult CheckDuplicate(SocialPost candidate, IEnumerable<SocialPost> others)
        {
            if (candidate.MediaUrls.Count == 0) return RuleResult.Success;
            var first = candidate.MediaUrls[0];
            var day = ParisDay(candidate.ScheduledAtUtc);
            var twin = others.FirstOrDefault(o => o.Id != candidate.Id
                && o.Status is not (SocialPostStatus.Failed or SocialPostStatus.Cancelled)
                && o.Network == candidate.Network && o.Kind == candidate.Kind
                && o.MediaUrls.Count > 0 && string.Equals(o.MediaUrls[0], first, StringComparison.OrdinalIgnoreCase)
                && ParisDay(o.ScheduledAtUtc) == day);
            return twin is null ? RuleResult.Success
                : RuleResult.Fail("DOUBLON", $"Ce média est déjà prévu le même jour dans ce format (publication n° {twin.Id}).");
        }

        // ------------------------------------------------------------------ transitions

        public static bool CanEdit(string status) =>
            status is SocialPostStatus.Draft or SocialPostStatus.PendingApproval or SocialPostStatus.Approved
                or SocialPostStatus.Scheduled or SocialPostStatus.Failed or SocialPostStatus.Cancelled;

        public static bool CanDelete(string status) =>
            status is SocialPostStatus.Draft or SocialPostStatus.PendingApproval or SocialPostStatus.Approved
                or SocialPostStatus.Failed or SocialPostStatus.Cancelled;

        /// <summary>Idée → Prévu (à valider).</summary>
        public static RuleResult Submit(SocialPost p) => Move(p, SocialPostStatus.Draft, SocialPostStatus.PendingApproval);

        /// <summary>Retour à « Idée » (Prévu, Prêt, Annulé, Échec) : la validation de Min's tombe.</summary>
        public static RuleResult BackToIdea(SocialPost p)
        {
            if (p.Status is not (SocialPostStatus.PendingApproval or SocialPostStatus.Approved
                or SocialPostStatus.Cancelled or SocialPostStatus.Failed))
                return RuleResult.Fail("ETAT_INVALIDE", $"Retour à « Idée » impossible depuis « {SocialPostStatus.Label(p.Status)} ».");
            p.Status = SocialPostStatus.Draft;
            ClearApproval(p);
            return RuleResult.Success;
        }

        /// <summary>Prévu → Prêt : validation de Min's (droit reseaux-validation), médias complets, empreinte figée.</summary>
        /// <summary>
        /// La validation porte sur le contenu que Min's a VU : l'empreinte affichée doit être celle du contenu relu
        /// au moment de l'écriture. Absente = refus ; différente = ETAT_CHANGE (contenu modifié entre-temps).
        /// </summary>
        public static RuleResult CheckShownHash(SocialPost p, string? shownHash)
        {
            if (string.IsNullOrWhiteSpace(shownHash))
                return RuleResult.Fail("EMPREINTE_MANQUANTE",
                    "La version affichée manque à la validation : recharge la fiche puis valide de nouveau.");
            if (!string.Equals(shownHash.Trim(), p.ContentHash(), StringComparison.OrdinalIgnoreCase))
                return RuleResult.Fail("ETAT_CHANGE",
                    "Le contenu a changé depuis son affichage : recharge la fiche et relis-le avant de valider.");
            return RuleResult.Success;
        }

        public static RuleResult Approve(SocialPost p, string by, DateTime nowUtc, IReadOnlyCollection<string> allowedHosts)
        {
            if (p.Status != SocialPostStatus.PendingApproval)
                return RuleResult.Fail("ETAT_INVALIDE", "Seule une publication « Prévu » peut passer à « Prêt ».");
            var m = CheckMedia(p.Kind, p.Network, p.MediaUrls, allowedHosts);
            if (!m.Ok) return m;
            p.Status = SocialPostStatus.Approved;
            p.ApprovedBy = by; p.ApprovedAtUtc = nowUtc; p.ApprovedHash = p.ContentHash();
            return RuleResult.Success;
        }

        public static RuleResult Reject(SocialPost p, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return RuleResult.Fail("MOTIF_REQUIS", "Indique le motif du refus.");
            var r = Move(p, SocialPostStatus.PendingApproval, SocialPostStatus.Draft);
            if (r.Ok) p.LastError = "Refusé : " + reason.Trim();
            return r;
        }

        /// <summary>
        /// Prêt → Programmé : contenu validé inchangé, heure future, réseau capable de publier seul.
        /// <paramref name="newParisTime"/> : nouvel horaire choisi par le responsable (ne touche pas la validation).
        /// </summary>
        public static RuleResult Schedule(SocialPost p, DateTime nowUtc, bool networkCanPublish, DateTime? newParisTime = null)
        {
            if (p.Status != SocialPostStatus.Approved)
                return RuleResult.Fail("ETAT_INVALIDE", "Seule une publication « Prêt » (validée par Min's) peut être programmée.");
            if (!networkCanPublish)
                return RuleResult.Fail("RESEAU_NON_CONNECTE", "Ce réseau n'est pas connecté : pas de publication automatique.");
            if (p.ApprovedHash != p.ContentHash())
                return RuleResult.Fail("VALIDATION_PERIMEE", "Le contenu a changé depuis la validation de Min's.");
            var at = newParisTime is null ? p.ScheduledAtUtc : ParisToUtc(newParisTime.Value);
            if (at <= nowUtc)
                return RuleResult.Fail("HEURE_PASSEE", "L'heure prévue est passée : choisis une heure future.");
            p.ScheduledAtUtc = at;
            p.Status = SocialPostStatus.Scheduled;
            return RuleResult.Success;
        }

        public static RuleResult Unschedule(SocialPost p) => Move(p, SocialPostStatus.Scheduled, SocialPostStatus.Approved);

        /// <summary>Annuler (tout sauf publié ou en cours de publication).</summary>
        public static RuleResult Cancel(SocialPost p)
        {
            if (p.Status is SocialPostStatus.Published or SocialPostStatus.Publishing or SocialPostStatus.Cancelled)
                return RuleResult.Fail("ETAT_INVALIDE", $"Annulation impossible depuis « {SocialPostStatus.Label(p.Status)} ».");
            p.Status = SocialPostStatus.Cancelled;
            return RuleResult.Success;
        }

        /// <summary>
        /// Publié à la main (réseau non connecté, ou lien ajouté après coup) : seulement un contenu validé par Min's.
        /// </summary>
        public static RuleResult MarkPublishedManually(SocialPost p, string? permalink, string? mediaId)
        {
            if (p.Status is not (SocialPostStatus.Approved or SocialPostStatus.Scheduled or SocialPostStatus.Failed))
                return RuleResult.Fail("ETAT_INVALIDE", "Seule une publication validée par Min's (« Prêt ») peut passer à « Publié ».");
            // Même garde que Retry : le contenu marqué publié doit être celui que Min's a validé.
            if (p.ApprovedAtUtc is null || p.ApprovedHash is null || p.ApprovedHash != p.ContentHash())
                return RuleResult.Fail("VALIDATION_PERIMEE", "Le contenu n'est plus celui validé par Min's : repasse par la validation.");
            if (!string.IsNullOrWhiteSpace(permalink)
                && (!Uri.TryCreate(permalink.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps))
                return RuleResult.Fail("LIEN_INVALIDE", "Le lien de la publication doit être une adresse HTTPS.");
            p.Status = SocialPostStatus.Published;
            if (!string.IsNullOrWhiteSpace(permalink)) p.Permalink = permalink.Trim();
            if (!string.IsNullOrWhiteSpace(mediaId)) p.IgMediaId = mediaId.Trim();
            return RuleResult.Success;
        }

        /// <summary>Lien et id ajoutés après publication (état Publié seulement).</summary>
        public static RuleResult SetPublishedLink(SocialPost p, string? permalink, string? mediaId)
        {
            if (p.Status != SocialPostStatus.Published)
                return RuleResult.Fail("ETAT_INVALIDE", "Le lien s'ajoute à une publication « Publié ».");
            if (string.IsNullOrWhiteSpace(permalink) || !Uri.TryCreate(permalink.Trim(), UriKind.Absolute, out var u)
                || u.Scheme != Uri.UriSchemeHttps)
                return RuleResult.Fail("LIEN_INVALIDE", "Le lien de la publication doit être une adresse HTTPS.");
            p.Permalink = permalink.Trim();
            if (!string.IsNullOrWhiteSpace(mediaId)) p.IgMediaId = mediaId.Trim();
            return RuleResult.Success;
        }

        /// <summary>Relancer un échec : contenu validé inchangé, jamais après deux échecs identiques d'affilée.</summary>
        public static RuleResult Retry(SocialPost p, DateTime nowUtc)
        {
            if (p.Status != SocialPostStatus.Failed)
                return RuleResult.Fail("ETAT_INVALIDE", "Seul un post en échec peut être relancé.");
            if (p.ApprovedHash is null || p.ApprovedHash != p.ContentHash())
                return RuleResult.Fail("VALIDATION_PERIMEE", "Le contenu n'est plus celui validé par Min's : repasse par la validation.");
            if (p.LastError is not null && p.LastError == p.PreviousError)
                return RuleResult.Fail("DEUX_ECHECS_IDENTIQUES",
                    "Deux échecs identiques d'affilée : on arrête et on cherche la cause (message : " + p.LastError + ").");
            if (p.ScheduledAtUtc <= nowUtc) p.ScheduledAtUtc = nowUtc.AddMinutes(1);
            p.Status = SocialPostStatus.Scheduled;
            return RuleResult.Success;
        }

        /// <summary>
        /// Après modification : si le contenu validé a changé (médias, texte, œuvre, format, réseau), la validation
        /// tombe et la publication repasse en « Idée ». Changer seulement la date ou l'heure garde la validation.
        /// </summary>
        public static void AfterContentEdit(SocialPost p)
        {
            if (p.Status is SocialPostStatus.Approved or SocialPostStatus.Scheduled or SocialPostStatus.Failed
                && p.ApprovedHash != p.ContentHash())
            {
                p.Status = SocialPostStatus.Draft;
                ClearApproval(p);
            }
        }

        /// <summary>Publication réelle autorisée : programmé ET validé par Min's sur ce contenu exact.</summary>
        public static bool MayPublish(SocialPost p, DateTime nowUtc) =>
            p.Status == SocialPostStatus.Scheduled && p.ApprovedAtUtc is not null
            && p.ApprovedHash == p.ContentHash() && p.ScheduledAtUtc <= nowUtc;

        public static void MarkFailed(SocialPost p, string message)
        {
            p.PreviousError = p.LastError;
            p.LastError = message;
            p.Status = SocialPostStatus.Failed;
        }

        private static void ClearApproval(SocialPost p) { p.ApprovedBy = null; p.ApprovedAtUtc = null; p.ApprovedHash = null; }

        private static RuleResult Move(SocialPost p, string from, string to)
        {
            if (p.Status != from)
                return RuleResult.Fail("ETAT_INVALIDE", $"Transition impossible depuis l'état « {SocialPostStatus.Label(p.Status)} ».");
            p.Status = to;
            return RuleResult.Success;
        }
    }
}
