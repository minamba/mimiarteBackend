using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Services.Social
{
    /// <summary>Résultat d'un service : valeur, ou code et message d'erreur (renvoyés tels quels au front).</summary>
    public sealed record ServiceResult<T>(bool Ok, T? Value, string? Code, string? Message)
    {
        public static ServiceResult<T> Success(T v) => new(true, v, null, null);
        public static ServiceResult<T> Fail(string code, string message) => new(false, default, code, message);
        public static ServiceResult<T> From(RuleResult r) => new(false, default, r.Code, r.Message);
    }

    /// <summary>Une œuvre choisie pour la génération en masse (titre lu par le front dans la collection).</summary>
    public sealed record BulkIdeaItem(int ArtworkId, string? Title);

    /// <summary>Génération en masse : une idée par œuvre, à partir d'un jour, N par jour à une heure donnée.</summary>
    public sealed record BulkIdeasRequest(IReadOnlyList<BulkIdeaItem> Items, string Network, string Kind,
        DateTime StartParis, int PerDay, string? Label, string? Owner);

    /// <summary>Compte rendu d'un import ou d'une génération : créées et refusées (ligne + message exact).</summary>
    public sealed record BulkResult(int Created, IReadOnlyList<int> Ids, IReadOnlyList<string> Errors);

    /// <summary>Planning des publications : création, modification, transitions, import, journal. Toutes les règles côté serveur.</summary>
    public sealed class SocialPlanningService
    {
        public const int MaxBulk = 200;
        private static readonly Regex Color = new("^#[0-9a-fA-F]{6}$");

        private readonly ISocialPostStore _store;
        private readonly InstagramOptions _o;
        private readonly Func<DateTime> _now;

        public SocialPlanningService(ISocialPostStore store, IOptions<InstagramOptions> o, Func<DateTime>? now = null)
        { _store = store; _o = o.Value; _now = now ?? (() => DateTime.UtcNow); }

        /// <summary>Seul Instagram publie seul aujourd'hui (connecteurs des autres réseaux vides).</summary>
        public static bool CanAutoPublish(string network) => network == SocialNetworks.Instagram;

        public Task<IReadOnlyList<SocialPost>> ListAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct) =>
            _store.ListAsync(fromUtc, toUtc, ct);

        public Task<SocialPost?> GetAsync(int id, CancellationToken ct) => _store.GetAsync(id, ct);

        public Task<IReadOnlyList<SocialPostEvent>> EventsAsync(int id, CancellationToken ct) => _store.ListEventsAsync(id, ct);

        /// <summary>Création : état Idée (par défaut) ou Prévu, jamais plus loin (Prêt = validation de Min's).</summary>
        public async Task<ServiceResult<SocialPost>> CreateAsync(SocialPostInput input, string by, CancellationToken ct,
            string? initialStatus = null)
        {
            var status = initialStatus ?? SocialPostStatus.Draft;
            if (status is not (SocialPostStatus.Draft or SocialPostStatus.PendingApproval))
                return ServiceResult<SocialPost>.Fail("ETAT_INVALIDE", "Une publication se crée en « Idée » ou « Prévu » seulement.");
            var v = SocialRules.Validate(input, _o.AllowedMediaHosts);
            if (!v.Ok) return ServiceResult<SocialPost>.From(v);
            var lab = await CheckLabelAsync(input.Label, ct);
            if (!lab.Ok) return ServiceResult<SocialPost>.From(lab);
            var now = _now();
            var post = new SocialPost { CreatedAtUtc = now, UpdatedAtUtc = now, Status = status };
            Apply(post, input);
            var dup = SocialRules.CheckDuplicate(post, await _store.ListAsync(null, null, ct));
            if (!dup.Ok) return ServiceResult<SocialPost>.From(dup);
            await _store.AddAsync(post, ct);
            await Log(post.Id, by, null, post.Status, "Création", ct);
            return ServiceResult<SocialPost>.Success(post);
        }

        public async Task<ServiceResult<SocialPost>> UpdateAsync(int id, SocialPostInput input, string by, CancellationToken ct)
        {
            var post = await _store.GetAsync(id, ct);
            if (post is null) return NotFound();
            if (!SocialRules.CanEdit(post.Status))
                return ServiceResult<SocialPost>.Fail("ETAT_INVALIDE", $"Une publication « {SocialPostStatus.Label(post.Status)} » ne se modifie plus.");
            var v = SocialRules.Validate(input, _o.AllowedMediaHosts);
            if (!v.Ok) return ServiceResult<SocialPost>.From(v);
            var lab = await CheckLabelAsync(input.Label, ct);
            if (!lab.Ok) return ServiceResult<SocialPost>.From(lab);
            var before = post.Status;
            Apply(post, input);
            if (post.Status == SocialPostStatus.Scheduled && post.ScheduledAtUtc <= _now())
                return ServiceResult<SocialPost>.Fail("HEURE_PASSEE", "Une publication programmée doit garder une heure future.");
            var dup = SocialRules.CheckDuplicate(post, await _store.ListAsync(null, null, ct));
            if (!dup.Ok) return ServiceResult<SocialPost>.From(dup);
            SocialRules.AfterContentEdit(post);
            post.UpdatedAtUtc = _now();
            // Écriture conditionnelle à l'état lu : si la tâche de fond a pris le post (« En cours »), rien n'est écrit.
            if (!await _store.UpdateAsync(post, before, ct)) return Changed();
            await Log(id, by, before, post.Status,
                before != post.Status ? "Modification : la validation de Min's tombe (contenu changé)" : "Modification", ct);
            return ServiceResult<SocialPost>.Success(post);
        }

        /// <summary>Glisser-déposer : nouvelle date (heure de Paris), la validation reste (l'horaire n'en fait pas partie).</summary>
        public Task<ServiceResult<SocialPost>> MoveAsync(int id, DateTime newParis, string by, CancellationToken ct) =>
            TransitionAsync(id, by, "Déplacée au " + newParis.ToString("dd/MM/yyyy HH:mm"), (p, now) =>
            {
                if (!SocialRules.CanEdit(p.Status)) return RuleResult.Fail("ETAT_INVALIDE", "Cette publication ne se déplace plus.");
                var at = SocialRules.ParisToUtc(newParis);
                if (p.Status == SocialPostStatus.Scheduled && at <= now)
                    return RuleResult.Fail("HEURE_PASSEE", "Une publication programmée doit garder une heure future.");
                p.ScheduledAtUtc = at;
                return RuleResult.Success;
            }, ct);

        public async Task<ServiceResult<bool>> DeleteAsync(int id, string by, CancellationToken ct)
        {
            var post = await _store.GetAsync(id, ct);
            if (post is null) return ServiceResult<bool>.Fail("PUBLICATION_ABSENTE", "Publication introuvable.");
            if (!SocialRules.CanDelete(post.Status))
                return ServiceResult<bool>.Fail("ETAT_INVALIDE", "Déprogramme d'abord la publication (ou elle est déjà publiée).");
            if (!await _store.DeleteAsync(id, post.Status, ct))
                return ServiceResult<bool>.Fail("ETAT_CHANGE", ChangedMessage);
            await Log(id, by, post.Status, null, "Suppression", ct);
            return ServiceResult<bool>.Success(true);
        }

        public Task<ServiceResult<SocialPost>> SubmitAsync(int id, string by, CancellationToken ct) =>
            TransitionAsync(id, by, "Passée à « Prévu » (à valider par Min's)", (p, _) => SocialRules.Submit(p), ct);

        public Task<ServiceResult<SocialPost>> BackToIdeaAsync(int id, string by, CancellationToken ct) =>
            TransitionAsync(id, by, "Retour à « Idée »", (p, _) => SocialRules.BackToIdea(p), ct);

        /// <summary>
        /// Prêt = validation de Min's (droit reseaux-validation, vérifié par le contrôleur). <paramref name="shownHash"/> =
        /// empreinte du contenu AFFICHÉ quand Min's a cliqué (champ contentHash de la fiche) : absente = refus, différente
        /// de l'empreinte relue = ETAT_CHANGE (le contenu a changé entre l'affichage et le clic : rien n'est validé).
        /// </summary>
        public Task<ServiceResult<SocialPost>> ApproveAsync(int id, string by, string? shownHash, CancellationToken ct) =>
            TransitionAsync(id, by, "Prête : validée par " + by, (p, now) =>
            {
                var shown = SocialRules.CheckShownHash(p, shownHash);
                return shown.Ok ? SocialRules.Approve(p, by, now, _o.AllowedMediaHosts) : shown;
            }, ct);

        public Task<ServiceResult<SocialPost>> RejectAsync(int id, string by, string reason, CancellationToken ct) =>
            TransitionAsync(id, by, "Refusée : " + reason, (p, _) => SocialRules.Reject(p, reason), ct);

        public Task<ServiceResult<SocialPost>> ScheduleAsync(int id, string by, CancellationToken ct, DateTime? newParis = null) =>
            TransitionAsync(id, by, "Programmée" + (_o.IsRealPublishing ? "" : " (mode essai : rien ne sera envoyé à Meta)"),
                (p, now) => SocialRules.Schedule(p, now, CanAutoPublish(p.Network), newParis), ct);

        public Task<ServiceResult<SocialPost>> UnscheduleAsync(int id, string by, CancellationToken ct) =>
            TransitionAsync(id, by, "Déprogrammée", (p, _) => SocialRules.Unschedule(p), ct);

        public Task<ServiceResult<SocialPost>> CancelAsync(int id, string by, CancellationToken ct) =>
            TransitionAsync(id, by, "Annulée", (p, _) => SocialRules.Cancel(p), ct);

        public Task<ServiceResult<SocialPost>> RetryAsync(int id, string by, CancellationToken ct) =>
            TransitionAsync(id, by, "Relance après échec", (p, now) => SocialRules.Retry(p, now), ct);

        public Task<ServiceResult<SocialPost>> MarkPublishedAsync(int id, string by, string? permalink, string? mediaId, CancellationToken ct) =>
            TransitionAsync(id, by, "Publiée (saisie manuelle)" + (string.IsNullOrWhiteSpace(permalink) ? "" : " : " + permalink),
                (p, _) => SocialRules.MarkPublishedManually(p, permalink, mediaId), ct);

        public Task<ServiceResult<SocialPost>> SetLinkAsync(int id, string by, string? permalink, string? mediaId, CancellationToken ct) =>
            TransitionAsync(id, by, "Lien ajouté : " + permalink, (p, _) => SocialRules.SetPublishedLink(p, permalink, mediaId), ct);

        /// <summary>
        /// Boutons d'état de la fiche (Idée / Prévu / Prêt / Publié / Annulé) : chaque bouton passe par SA règle.
        /// </summary>
        public Task<ServiceResult<SocialPost>> SetStatusAsync(int id, string target, string by, bool canValidate,
            string? permalink, string? mediaId, string? shownHash, CancellationToken ct) => target switch
        {
            SocialPostStatus.Draft => BackToIdeaAsync(id, by, ct),
            SocialPostStatus.PendingApproval => SubmitAsync(id, by, ct),
            SocialPostStatus.Approved when !canValidate => Task.FromResult(ServiceResult<SocialPost>.Fail("DROIT_MANQUANT",
                "Seul Min's (droit « Valider les publications ») peut passer une publication à « Prêt »." )),
            SocialPostStatus.Approved => ApproveAsync(id, by, shownHash, ct),
            SocialPostStatus.Published => MarkPublishedAsync(id, by, permalink, mediaId, ct),
            SocialPostStatus.Cancelled => CancelAsync(id, by, ct),
            _ => Task.FromResult(ServiceResult<SocialPost>.Fail("ETAT_INVALIDE",
                $"État demandé « {target} » : Idée, Prévu, Prêt, Publié ou Annulé.")),
        };

        // ------------------------------------------------------------------ en masse

        /// <summary>Import CSV : chaque ligne valide devient une publication Idée ou Prévu ; les autres sont listées.</summary>
        public async Task<BulkResult> ImportCsvAsync(string csv, string by, CancellationToken ct)
        {
            if (System.Text.Encoding.UTF8.GetByteCount(csv ?? "") > SocialCsv.MaxBytes)
                return new BulkResult(0, Array.Empty<int>(), new[] { "Fichier trop lourd : 1 Mo au plus." });
            var ids = new List<int>(); var errors = new List<string>();
            foreach (var row in SocialCsv.Parse(csv ?? ""))
            {
                if (row.Input is null) { errors.Add(Line(row.Line, row.Error!)); continue; }
                var r = await CreateAsync(row.Input, by, ct, row.Status);
                if (r.Ok) ids.Add(r.Value!.Id); else errors.Add(Line(row.Line, r.Message!));
            }
            return new BulkResult(ids.Count, ids, errors);
        }

        /// <summary>« Générer les Reels d'une collection » : une Idée par œuvre, œuvre liée ; aucune génération payante ici.</summary>
        public async Task<BulkResult> CreateIdeasAsync(BulkIdeasRequest req, string by, CancellationToken ct)
        {
            if (req.Items is null || req.Items.Count == 0)
                return new BulkResult(0, Array.Empty<int>(), new[] { "Choisis au moins une œuvre." });
            if (req.Items.Count > MaxBulk)
                return new BulkResult(0, Array.Empty<int>(), new[] { $"{MaxBulk} œuvres au plus par génération." });
            if (!Enum.TryParse<SocialPostKind>(req.Kind, true, out var kind))
                return new BulkResult(0, Array.Empty<int>(), new[] { "Format inconnu : " + req.Kind });
            var perDay = Math.Clamp(req.PerDay, 1, 10);
            var ids = new List<int>(); var errors = new List<string>();
            for (int i = 0; i < req.Items.Count; i++)
            {
                var it = req.Items[i];
                var when = req.StartParis.Date.AddDays(i / perDay).Add(req.StartParis.TimeOfDay).AddHours(i % perDay * 2);
                var title = string.IsNullOrWhiteSpace(it.Title) ? $"{kind} œuvre {it.ArtworkId}" : $"{kind} · {it.Title!.Trim()}";
                var input = new SocialPostInput(kind, when, it.ArtworkId, Array.Empty<string>(), null, null,
                    req.Network, title.Length > SocialRules.MaxTitleLength ? title[..SocialRules.MaxTitleLength] : title,
                    req.Label, req.Owner);
                var r = await CreateAsync(input, by, ct);
                if (r.Ok) ids.Add(r.Value!.Id); else errors.Add($"Œuvre {it.ArtworkId} : {r.Message}");
            }
            return new BulkResult(ids.Count, ids, errors);
        }

        // ------------------------------------------------------------------ étiquettes

        public Task<IReadOnlyList<SocialLabel>> LabelsAsync(CancellationToken ct) => _store.ListLabelsAsync(ct);

        public async Task<ServiceResult<SocialLabel>> SaveLabelAsync(SocialLabel label, CancellationToken ct)
        {
            var name = (label.Name ?? "").Trim();
            if (name.Length == 0 || name.Length > SocialRules.MaxShortField)
                return ServiceResult<SocialLabel>.Fail("ETIQUETTE_INVALIDE", $"Nom de l'étiquette : 1 à {SocialRules.MaxShortField} caractères.");
            if (!Color.IsMatch(label.Color ?? ""))
                return ServiceResult<SocialLabel>.Fail("COULEUR_INVALIDE", "Couleur attendue au format #RRVVBB.");
            var all = await _store.ListLabelsAsync(ct);
            if (all.Any(l => l.Id != label.Id && string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)))
                return ServiceResult<SocialLabel>.Fail("ETIQUETTE_EXISTE", $"L'étiquette « {name} » existe déjà.");
            if (label.Id != 0 && all.All(l => l.Id != label.Id))
                return ServiceResult<SocialLabel>.Fail("ETIQUETTE_ABSENTE", "Étiquette introuvable.");
            return ServiceResult<SocialLabel>.Success(await _store.SaveLabelAsync(label with { Name = name }, ct));
        }

        public Task<bool> DeleteLabelAsync(int id, CancellationToken ct) => _store.DeleteLabelAsync(id, ct);

        // ------------------------------------------------------------------ outils

        private async Task<RuleResult> CheckLabelAsync(string? label, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(label)) return RuleResult.Success;
            var all = await _store.ListLabelsAsync(ct);
            return all.Any(l => string.Equals(l.Name, label.Trim(), StringComparison.OrdinalIgnoreCase)) ? RuleResult.Success
                : RuleResult.Fail("ETIQUETTE_ABSENTE", $"Étiquette inconnue « {label.Trim()} » : ajoute-la d'abord à la liste.");
        }

        private async Task<ServiceResult<SocialPost>> TransitionAsync(int id, string by, string detail,
            Func<SocialPost, DateTime, RuleResult> rule, CancellationToken ct)
        {
            var post = await _store.GetAsync(id, ct);
            if (post is null) return NotFound();
            var before = post.Status;
            var now = _now();
            var r = rule(post, now);
            if (!r.Ok) return ServiceResult<SocialPost>.From(r);
            post.UpdatedAtUtc = now;
            // Contrôle ET écriture en une seule instruction (WHERE status = état lu) : pas de fenêtre entre les deux.
            if (!await _store.UpdateAsync(post, before, ct)) return Changed();
            await Log(id, by, before, post.Status, detail, ct);
            return ServiceResult<SocialPost>.Success(post);
        }

        private const string ChangedMessage = "La publication a changé entre-temps : recharge la page.";
        private static ServiceResult<SocialPost> Changed() => ServiceResult<SocialPost>.Fail("ETAT_CHANGE", ChangedMessage);

        private static void Apply(SocialPost p, SocialPostInput i)
        {
            p.Network = SocialNetworks.Find(i.Network)!.Key;
            p.Kind = i.Kind;
            p.Title = (i.Title ?? "").Trim();
            p.ScheduledAtUtc = SocialRules.ParisToUtc(i.ScheduledAtParis);
            p.ArtworkId = i.ArtworkId;
            p.MediaUrls = (i.MediaUrls ?? Array.Empty<string>()).Select(u => u.Trim()).Where(u => u.Length > 0).ToList();
            p.Caption = (i.Caption ?? "").Trim();
            p.Hashtags = (i.Hashtags ?? "").Trim();
            p.Label = Blank(i.Label); p.Owner = Blank(i.Owner); p.Reference = Blank(i.Reference);
            p.Notes = string.IsNullOrWhiteSpace(i.Notes) ? null : i.Notes.Trim();
        }

        private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        private static string Line(int n, string m) => n > 0 ? $"Ligne {n} : {m}" : m;

        private Task Log(int id, string by, string? from, string? to, string detail, CancellationToken ct) =>
            _store.AddEventAsync(new SocialPostEvent(id, _now(), by, from, to, detail), ct);

        private static ServiceResult<SocialPost> NotFound() => ServiceResult<SocialPost>.Fail("PUBLICATION_ABSENTE", "Publication introuvable.");
    }
}
