using System.Text.Json;
using System.Text.Json.Nodes;
using Mimiarte.Api.Builders;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Exhibitions;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Services.Exhibitions
{
    /// <summary>Résultat d'une opération sur les expositions : valeur, ou refus avec code stable et statut HTTP.</summary>
    public sealed record ExhibitionResult<T>(int HttpStatus, T? Value, string? Code, string? Message)
    {
        public bool Ok => HttpStatus is >= 200 and < 300;
        public static ExhibitionResult<T> Success(T value, int status = 200) => new(status, value, null, null);
        public static ExhibitionResult<T> Fail(int status, string code, string message) => new(status, default, code, message);
    }

    // ---------------------------------------------------------------- vues renvoyées par l'API

    /// <summary>Exposition résolue pour une collection (endpoint public).</summary>
    public sealed record PublicExhibitionView(PublicExhibitionInfo Exhibition, PublicExhibitionCollection Collection,
        IReadOnlyList<ArtworkViewModel> Artworks);

    public sealed record PublicExhibitionCollection(int Id, string? Slug);

    public sealed record PublicExhibitionInfo(string Code, string Slug, JsonNode? Title, bool IsDefault, string SceneKind,
        string? SceneUrl, string? ThumbnailPath, string ConfigVersion, JsonNode? Config, JsonObject Settings);

    public sealed record AdminParameterView(string Key, string? Label, string Kind, IReadOnlyList<JsonNode> Allowed, JsonNode? Default);

    public sealed record AdminExhibitionView(int Id, string Code, string Slug, JsonNode? Title, int? CollectionId, bool IsDefault,
        string Status, string SceneKind, string? SceneUrl, string? ThumbnailPath, string ConfigVersion, JsonObject? Settings,
        DateTime CreatedAt, DateTime UpdatedAt, DateTime? PublishedAt, IReadOnlyList<AdminParameterView> Parameters, JsonNode? Config);

    /// <summary>Pour chaque collection : « dedicated » (code), « default » ou « none » (avec la raison).</summary>
    public sealed record AdminCollectionExhibitionView(int CollectionId, string? Slug, string? Name, int PublishedArtworks,
        string Exhibition, string? Code, string Reason);

    public sealed record AdminExhibitionList(IReadOnlyList<AdminExhibitionView> Exhibitions, IReadOnlyList<AdminCollectionExhibitionView> Collections);

    public sealed record ImportResultView(bool Created, AdminExhibitionView Exhibition);

    public sealed record TransitionResultView(bool Changed, AdminExhibitionView Exhibition);

    public sealed record CollectionSettingsView(int CollectionId, JsonObject Settings, JsonObject Merged, DateTime? UpdatedAt,
        IReadOnlyList<AdminParameterView> Parameters);

    public sealed record UpdateExhibitionRequest(JsonObject? Title, int? CollectionId, JsonObject? Settings);

    /// <summary>
    /// Expositions virtuelles : résolution publique, import du JSON, transitions, réglages.
    /// Toute règle vit dans Mimiarte.Domain.Exhibitions (pure) ; ce service lit, décide par ces règles, enregistre, journalise.
    /// </summary>
    public class ExhibitionService
    {
        public const string DefaultCode = "EXPO-DEFAUT-01";

        private readonly IExhibitionRepository _repo;
        private readonly ICollectionService _collections;
        private readonly IArtworkService _artworks;
        private readonly IArtworkViewModelBuilder _artworkViews;
        private readonly ILogger<ExhibitionService> _logger;

        public ExhibitionService(IExhibitionRepository repo, ICollectionService collections, IArtworkService artworks,
            IArtworkViewModelBuilder artworkViews, ILogger<ExhibitionService> logger)
        {
            _repo = repo;
            _collections = collections;
            _artworks = artworks;
            _artworkViews = artworkViews;
            _logger = logger;
        }

        // ================================================================ public

        /// <summary>Message public du 404, identique quelle que soit la raison (la raison va au journal et à l'admin).</summary>
        public const string PublicAbsentMessage = "Exposition indisponible";

        /// <summary>
        /// Exposition de la collection : dédiée publiée, sinon défaut publiée, sinon 404 EXPOSITION_ABSENTE (message neutre).
        /// Œuvres PUBLIÉES seulement, DTO public existant (même FromPrice que l'offre), ordre du catalogue.
        /// Configuration et réglages passés par <see cref="ExhibitionPublicFilter"/> : aucune note ni donnée interne,
        /// version publique neutre « 1.0.0 » (la version réelle reste côté admin).
        /// </summary>
        public async Task<ExhibitionResult<PublicExhibitionView>> ResolveForCollectionAsync(string collectionSlug, CancellationToken ct = default)
        {
            var collection = (await _collections.GetCollectionsAsync())
                .FirstOrDefault(c => string.Equals(c.Slug, collectionSlug, StringComparison.OrdinalIgnoreCase));
            if (collection == null || !collection.IsPublished) return Absent<PublicExhibitionView>(collectionSlug, "collection introuvable");

            // Même source que GET api/artworks?collection=… : publiées seulement, FromPrice par OfferContext.
            var artworks = (await _artworkViews.GetArtworksAsync(collection.Id.ToString(), includeDrafts: false))
                .Where(a => a.IsPublished).ToList();

            var resolution = ExhibitionResolver.Resolve(collection.Id, artworks.Count, await _repo.GetAllAsync(ct));
            if (resolution.Exhibition is not { } exhibition) return Absent<PublicExhibitionView>(collectionSlug, resolution.Reason);

            var parameters = ExhibitionSettings.ReadParameters(exhibition.ConfigJson);
            var collectionSettings = ExhibitionSettings.ParseStored((await _repo.GetCollectionSettingsAsync(collection.Id, ct))?.SettingsJson);
            var merged = ExhibitionSettings.Merge(parameters, ExhibitionSettings.ParseStored(exhibition.SettingsJson), collectionSettings);
            DropUnpublishedFeatured(merged, artworks.Select(a => a.Id).ToHashSet());

            var info = new PublicExhibitionInfo(exhibition.Code, exhibition.Slug, Parse(exhibition.TitleJson), exhibition.IsDefault,
                exhibition.SceneKind, exhibition.SceneUrl, exhibition.ThumbnailPath, ExhibitionPublicFilter.PublicConfigVersion,
                ExhibitionPublicFilter.PublicConfig(Parse(exhibition.ConfigJson)), ExhibitionPublicFilter.PublicSettings(merged));
            return ExhibitionResult<PublicExhibitionView>.Success(
                new PublicExhibitionView(info, new PublicExhibitionCollection(collection.Id, collection.Slug), artworks));
        }

        // ================================================================ admin

        public async Task<AdminExhibitionList> ListAsync(CancellationToken ct = default)
        {
            var all = await _repo.GetAllAsync(ct);
            var counts = await PublishedCountsAsync();
            var collections = (await _collections.GetCollectionsAsync()).OrderBy(c => c.SortOrder ?? int.MaxValue).ThenBy(c => c.Name).ToList();

            var perCollection = collections.Select(c =>
            {
                var count = counts.TryGetValue(c.Id, out var n) ? n : 0;
                var r = ExhibitionResolver.Resolve(c.Id, count, all);
                var kind = r.Exhibition == null ? "none" : r.IsDedicated ? "dedicated" : "default";
                return new AdminCollectionExhibitionView(c.Id, c.Slug, c.Name, count, kind, r.Exhibition?.Code, r.Reason);
            }).ToList();

            return new AdminExhibitionList(all.Select(e => ToAdminView(e, withConfig: false)).ToList(), perCollection);
        }

        public async Task<ExhibitionResult<AdminExhibitionView>> GetAsync(int id, CancellationToken ct = default)
        {
            var e = await _repo.GetByIdAsync(id, ct);
            return e == null ? NotFound<AdminExhibitionView>() : ExhibitionResult<AdminExhibitionView>.Success(ToAdminView(e, withConfig: true));
        }

        /// <summary>PUT : titre, rattachement (CollectionId réel ; refusé pour l'exposition par défaut), réglages propres.</summary>
        public async Task<ExhibitionResult<AdminExhibitionView>> UpdateAsync(int id, UpdateExhibitionRequest request, string? user, CancellationToken ct = default)
        {
            var current = await _repo.GetByIdAsync(id, ct);
            if (current == null) return NotFound<AdminExhibitionView>();

            var titleError = ValidateTitle(request.Title, out var titleJson);
            if (titleError != null) return Invalid<AdminExhibitionView>(ExhibitionErrors.InvalidImport, titleError);

            if (request.CollectionId is { } cid && await _collections.GetCollectionByIdAsync(cid) == null)
                return Invalid<AdminExhibitionView>(ExhibitionErrors.NoCollection, $"La collection {cid} n'existe pas.");

            var decision = ExhibitionTransitions.Attach(current, request.CollectionId, await _repo.GetAllAsync(ct));
            if (!decision.Allowed) return Refused<AdminExhibitionView>(decision);

            // Œuvre signature : seulement pour une exposition dédiée, parmi les œuvres publiées de SA collection.
            IReadOnlyCollection<int>? ids = request.CollectionId is { } c ? await PublishedIdsAsync(c) : null;
            var settingsError = ExhibitionSettings.Validate(request.Settings?.ToJsonString(),
                ExhibitionSettings.ReadParameters(current.ConfigJson), ids, out var settings);
            if (settingsError != null) return Invalid<AdminExhibitionView>(ExhibitionErrors.InvalidSettings, settingsError);

            var next = current.Clone();
            next.TitleJson = titleJson!;
            next.CollectionId = request.CollectionId;
            next.SettingsJson = settings.Count == 0 ? null : settings.ToJsonString();
            next.UpdatedAt = DateTime.UtcNow;

            return await SaveAsync(current, next, "modifiee", user, ct);
        }

        /// <summary>
        /// Import du JSON d'exposition, idempotent par code : code connu = ConfigJson, ConfigVersion et titre (TitleJson)
        /// mis à jour depuis le JSON (le JSON fait foi : un titre corrigé, ex. « L'Hémicycle » accentué, arrive ainsi
        /// sur une base qui a déjà la ligne) ; état, collection et réglages inchangés ; code nouveau = brouillon.
        /// </summary>
        public async Task<ExhibitionResult<ImportResultView>> ImportAsync(string? json, string? user, CancellationToken ct = default)
        {
            var error = ExhibitionImport.Parse(json, out var data);
            if (error != null) return Invalid<ImportResultView>(ExhibitionErrors.InvalidImport, error);

            if (data!.SiteCollectionId is { } cid && await _collections.GetCollectionByIdAsync(cid) == null)
                return Invalid<ImportResultView>(ExhibitionErrors.InvalidImport,
                    $"« collectionId.siteCollectionId » = {cid} : aucune collection du site ne porte cet identifiant.");

            var existing = await _repo.GetByCodeAsync(data.Code, ct);
            if (existing != null)
            {
                if (existing.IsDefault != data.IsDefault)
                    return ExhibitionResult<ImportResultView>.Fail(409, ExhibitionErrors.InvalidImport,
                        $"« isDefault » ne peut pas changer pour {data.Code} : créez une autre exposition (autre code).");
                var next = existing.Clone();
                next.ConfigJson = data.ConfigJson;
                next.ConfigVersion = data.ConfigVersion;
                next.TitleJson = data.TitleJson;
                next.UpdatedAt = DateTime.UtcNow;
                var saved = await SaveAsync(existing, next, "reimportee", user, ct);
                return saved.Ok
                    ? ExhibitionResult<ImportResultView>.Success(new ImportResultView(false, saved.Value!))
                    : ExhibitionResult<ImportResultView>.Fail(saved.HttpStatus, saved.Code!, saved.Message!);
            }

            var all = await _repo.GetAllAsync(ct);
            if (data.IsDefault && all.FirstOrDefault(e => e.IsDefault) is { } other)
                return ExhibitionResult<ImportResultView>.Fail(409, ExhibitionErrors.DefaultExists,
                    $"Une exposition par défaut existe déjà ({other.Code}).");
            if (all.Any(e => e.Slug == data.Slug))
                return ExhibitionResult<ImportResultView>.Fail(409, ExhibitionErrors.InvalidImport, $"Le slug « {data.Slug} » est déjà pris.");

            var now = DateTime.UtcNow;
            var record = new ExhibitionRecord
            {
                Code = data.Code,
                Slug = data.Slug,
                TitleJson = data.TitleJson,
                CollectionId = data.IsDefault ? null : data.SiteCollectionId,
                IsDefault = data.IsDefault,
                Status = ExhibitionStatuses.Draft,
                SceneKind = SceneKinds.Procedural,
                ConfigJson = data.ConfigJson,
                ConfigVersion = data.ConfigVersion,
                CreatedAt = now,
                UpdatedAt = now,
            };
            try
            {
                var added = await _repo.AddAsync(record, ct);
                Journal(added.Code, "importee", user, "(aucune)", Describe(added));
                return ExhibitionResult<ImportResultView>.Success(new ImportResultView(true, ToAdminView(added, withConfig: false)), 201);
            }
            catch (ExhibitionConflictException ex)
            {
                return ExhibitionResult<ImportResultView>.Fail(409, ex.Code, ex.Message);
            }
        }

        /// <summary>Données de départ : importe le JSON par défaut s'il n'existe pas encore (jamais de réécriture).</summary>
        public async Task<bool> EnsureDefaultAsync(string json, CancellationToken ct = default)
        {
            var error = ExhibitionImport.Parse(json, out var data);
            if (error != null) throw new InvalidOperationException($"JSON de l'exposition par défaut refusé : {error}");
            if (await _repo.GetByCodeAsync(data!.Code, ct) != null) return false;
            var result = await ImportAsync(json, "demarrage", ct);
            if (!result.Ok) throw new InvalidOperationException($"Import de {data.Code} refusé : {result.Code} {result.Message}");
            return true;
        }

        public Task<ExhibitionResult<TransitionResultView>> PublishAsync(int id, string? user, CancellationToken ct = default)
            => TransitionAsync(id, user, publish: true, ct);

        public Task<ExhibitionResult<TransitionResultView>> WithdrawAsync(int id, string? user, CancellationToken ct = default)
            => TransitionAsync(id, user, publish: false, ct);

        private async Task<ExhibitionResult<TransitionResultView>> TransitionAsync(int id, string? user, bool publish, CancellationToken ct)
        {
            var current = await _repo.GetByIdAsync(id, ct);
            if (current == null) return NotFound<TransitionResultView>();

            var decision = publish
                ? ExhibitionTransitions.Publish(current, await _repo.GetAllAsync(ct))
                : ExhibitionTransitions.Withdraw(current);
            if (!decision.Allowed) return Refused<TransitionResultView>(decision);
            if (!decision.Changes)
                return ExhibitionResult<TransitionResultView>.Success(new TransitionResultView(false, ToAdminView(current, withConfig: false)));

            var next = current.Clone();
            next.Status = publish ? ExhibitionStatuses.Published : ExhibitionStatuses.Withdrawn;
            next.UpdatedAt = DateTime.UtcNow;
            if (publish) next.PublishedAt = next.UpdatedAt;

            var saved = await SaveAsync(current, next, publish ? "publiee" : "retiree", user, ct);
            return saved.Ok
                ? ExhibitionResult<TransitionResultView>.Success(new TransitionResultView(true, saved.Value!))
                : ExhibitionResult<TransitionResultView>.Fail(saved.HttpStatus, saved.Code!, saved.Message!);
        }

        // ================================================================ réglages par collection

        public async Task<ExhibitionResult<CollectionSettingsView>> GetCollectionSettingsAsync(int collectionId, CancellationToken ct = default)
        {
            if (await _collections.GetCollectionByIdAsync(collectionId) == null) return NotFound<CollectionSettingsView>("Collection introuvable.");
            var parameters = await DefaultParametersAsync(ct);
            var stored = await _repo.GetCollectionSettingsAsync(collectionId, ct);
            var settings = ExhibitionSettings.ParseStored(stored?.SettingsJson) ?? new JsonObject();
            return ExhibitionResult<CollectionSettingsView>.Success(new CollectionSettingsView(collectionId, settings,
                ExhibitionSettings.Merge(parameters, settings), stored?.UpdatedAt, parameters.Select(ToView).ToList()));
        }

        /// <summary>Réglages d'une collection, validés contre les listes fermées du JSON de l'exposition par défaut (400 sinon).</summary>
        public async Task<ExhibitionResult<CollectionSettingsView>> SaveCollectionSettingsAsync(int collectionId, JsonObject? settings,
            string? user, CancellationToken ct = default)
        {
            if (await _collections.GetCollectionByIdAsync(collectionId) == null) return NotFound<CollectionSettingsView>("Collection introuvable.");
            var all = await _repo.GetAllAsync(ct);
            if (all.FirstOrDefault(e => e.IsDefault) == null)
                return ExhibitionResult<CollectionSettingsView>.Fail(409, ExhibitionErrors.Absent,
                    "Aucune exposition par défaut importée : les listes de réglages sont inconnues.");

            var parameters = await DefaultParametersAsync(ct);
            var error = ExhibitionSettings.Validate(settings?.ToJsonString(), parameters, await PublishedIdsAsync(collectionId), out var normalized);
            if (error != null) return Invalid<CollectionSettingsView>(ExhibitionErrors.InvalidSettings, error);

            var before = (await _repo.GetCollectionSettingsAsync(collectionId, ct))?.SettingsJson ?? "{}";
            var saved = await _repo.SaveCollectionSettingsAsync(collectionId, normalized.ToJsonString(), ct);
            _logger.LogInformation("Exposition : réglages de la collection {CollectionId} modifiés par {User} : {Before} -> {After}",
                collectionId, user ?? "?", before, saved.SettingsJson);
            return ExhibitionResult<CollectionSettingsView>.Success(new CollectionSettingsView(collectionId, normalized,
                ExhibitionSettings.Merge(parameters, normalized), saved.UpdatedAt, parameters.Select(ToView).ToList()));
        }

        // ================================================================ outils

        private async Task<ExhibitionResult<AdminExhibitionView>> SaveAsync(ExhibitionRecord before, ExhibitionRecord next, string action,
            string? user, CancellationToken ct)
        {
            try
            {
                var saved = await _repo.UpdateAsync(next, ct);
                if (saved == null) return NotFound<AdminExhibitionView>();
                Journal(saved.Code, action, user, Describe(before), Describe(saved));
                return ExhibitionResult<AdminExhibitionView>.Success(ToAdminView(saved, withConfig: false));
            }
            catch (ExhibitionConflictException ex)
            {
                return ExhibitionResult<AdminExhibitionView>.Fail(409, ex.Code, ex.Message);
            }
        }

        // Journal (log structuré : pas de journal admin générique dans l'Api) : qui, quoi, avant, après.
        private void Journal(string code, string action, string? user, string before, string after)
            => _logger.LogInformation("Exposition {Code} {Action} par {User} : {Before} -> {After}", code, action, user ?? "?", before, after);

        private static string Describe(ExhibitionRecord e)
            => $"etat={e.Status} titre={e.TitleJson} collection={(e.CollectionId?.ToString() ?? "aucune")} defaut={e.IsDefault} version={e.ConfigVersion} reglages={e.SettingsJson ?? "{}"}";

        private async Task<IReadOnlyList<ExhibitionParameter>> DefaultParametersAsync(CancellationToken ct)
        {
            var def = (await _repo.GetAllAsync(ct)).FirstOrDefault(e => e.IsDefault);
            return ExhibitionSettings.ReadParameters(def?.ConfigJson);
        }

        private async Task<Dictionary<int, int>> PublishedCountsAsync()
            => (await _artworks.GetArtworksAsync(null, includeDrafts: false))
                .Where(a => a.IsPublished).GroupBy(a => a.CollectionId).ToDictionary(g => g.Key, g => g.Count());

        private async Task<HashSet<int>> PublishedIdsAsync(int collectionId)
            => (await _artworks.GetArtworksAsync(collectionId, includeDrafts: false)).Where(a => a.IsPublished).Select(a => a.Id).ToHashSet();

        // Œuvre signature dépubliée depuis le réglage : jamais exposée (retour à « première œuvre du catalogue »).
        private static void DropUnpublishedFeatured(JsonObject merged, HashSet<int> publishedIds)
        {
            if (merged["featuredArtwork"] is JsonValue v && v.TryGetValue<int>(out var id) && !publishedIds.Contains(id))
                merged["featuredArtwork"] = null;
        }

        private static string? ValidateTitle(JsonObject? title, out string? json)
        {
            json = null;
            if (title == null) return "Le titre est obligatoire ({\"fr\": \"…\"}).";
            var clean = new JsonObject();
            foreach (var (lang, value) in title)
            {
                if (lang.Length is < 2 or > 5) return $"Langue « {lang} » inconnue.";
                if (value is not JsonValue v || !v.TryGetValue<string>(out var s)) return "Chaque titre doit être un texte.";
                s = s.Trim();
                if (s.Length > 200) return "Titre trop long (200 caractères au plus).";
                if (s.Length > 0) clean[lang] = s;
            }
            if (clean["fr"] == null) return "Le titre en français est obligatoire.";
            json = clean.ToJsonString(ExhibitionImport.StorageJson);   // accents en clair (UTF-8) en base
            return null;
        }

        private static AdminExhibitionView ToAdminView(ExhibitionRecord e, bool withConfig)
            => new(e.Id, e.Code, e.Slug, Parse(e.TitleJson), e.CollectionId, e.IsDefault, e.Status, e.SceneKind, e.SceneUrl,
                e.ThumbnailPath, e.ConfigVersion, ExhibitionSettings.ParseStored(e.SettingsJson), e.CreatedAt, e.UpdatedAt, e.PublishedAt,
                ExhibitionSettings.ReadParameters(e.ConfigJson).Select(ToView).ToList(), withConfig ? Parse(e.ConfigJson) : null);

        private static AdminParameterView ToView(ExhibitionParameter p)
            => new(p.Key, p.Label, p.Kind switch
            {
                ExhibitionParameterKind.ClosedList => "list",
                ExhibitionParameterKind.Artwork => "artwork",
                _ => "unavailable",
            }, p.Allowed, p.Default);

        private static JsonNode? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonNode.Parse(json); }
            catch (JsonException) { return null; }
        }

        // 404 public : même corps pour toutes les raisons (moins de 2 œuvres, brouillon, retirée, collection inconnue) ;
        // la raison détaillée reste dans le journal (et dans la liste admin, par ExhibitionResolver).
        private ExhibitionResult<T> Absent<T>(string collectionSlug, string reason)
        {
            _logger.LogInformation("Exposition absente pour la collection {Slug} : {Reason}", collectionSlug, reason);
            return ExhibitionResult<T>.Fail(404, ExhibitionErrors.Absent, PublicAbsentMessage);
        }

        private static ExhibitionResult<T> NotFound<T>(string message = "Exposition introuvable.")
            => ExhibitionResult<T>.Fail(404, ExhibitionErrors.NotFound, message);

        private static ExhibitionResult<T> Invalid<T>(string code, string message) => ExhibitionResult<T>.Fail(400, code, message);

        private static ExhibitionResult<T> Refused<T>(ExhibitionDecision d) => ExhibitionResult<T>.Fail(d.HttpStatus, d.Code!, d.Message!);
    }
}
