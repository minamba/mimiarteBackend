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
        string? SceneUrl, string? ThumbnailPath, string ConfigVersion, JsonNode? Config, JsonObject Settings,
        PublicSceneView? Scene = null);

    /// <summary>Scène GLB d'une exposition publiée (E4) : le moteur vérifie le sha256 avant toute analyse.</summary>
    public sealed record PublicSceneView(string Kind, string Url, string Sha256, long Bytes);

    /// <summary>Réponse de l'envoi d'une scène (admin).</summary>
    public sealed record SceneUploadView(string Url, string Sha256, long Bytes, IReadOnlyList<string> Warnings, AdminExhibitionView Exhibition);

    public sealed record AdminParameterView(string Key, string? Label, string Kind, IReadOnlyList<JsonNode> Allowed, JsonNode? Default);

    public sealed record AdminExhibitionView(int Id, string Code, string Slug, JsonNode? Title, int? CollectionId, bool IsDefault,
        string Status, string SceneKind, string? SceneUrl, string? ThumbnailPath, string ConfigVersion, JsonObject? Settings,
        DateTime CreatedAt, DateTime UpdatedAt, DateTime? PublishedAt, IReadOnlyList<AdminParameterView> Parameters, JsonNode? Config);

    /// <summary>
    /// Pour chaque collection : « chosen » (choisie dans l'admin), « dedicated », « default » ou « none » (avec la raison).
    /// <paramref name="ChosenExhibitionId"/> : exposition choisie (null : règle automatique), même si elle n'est pas publiée.
    /// </summary>
    public sealed record AdminCollectionExhibitionView(int CollectionId, string? Slug, string? Name, int PublishedArtworks,
        string Exhibition, string? Code, string Reason, int? ChosenExhibitionId = null, int? ExhibitionId = null);

    /// <summary>PUT : exposition choisie pour une collection (null : règle automatique).</summary>
    public sealed record CollectionExhibitionChoiceRequest(int? ExhibitionId);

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
        private readonly IFileStorageService? _files;
        private readonly GlbValidationOptions _glbOptions;

        // Empreintes des scènes publiées (url → taille, sha256) : le fichier ne change jamais sous un même nom (scene-<sha12>).
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Bytes, string Sha256)> SceneDigests = new();

        public ExhibitionService(IExhibitionRepository repo, ICollectionService collections, IArtworkService artworks,
            IArtworkViewModelBuilder artworkViews, ILogger<ExhibitionService> logger, IFileStorageService? files = null,
            GlbValidationOptions? glbOptions = null)
        {
            _repo = repo;
            _collections = collections;
            _artworks = artworks;
            _artworkViews = artworkViews;
            _logger = logger;
            _files = files;
            _glbOptions = glbOptions ?? new GlbValidationOptions();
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

            var stored = await _repo.GetCollectionSettingsAsync(collection.Id, ct);
            var resolution = ExhibitionResolver.Resolve(collection.Id, artworks.Count, await _repo.GetAllAsync(ct), stored?.ExhibitionId);
            if (resolution.Exhibition is not { } exhibition) return Absent<PublicExhibitionView>(collectionSlug, resolution.Reason);

            var parameters = ExhibitionSettings.ReadParameters(exhibition.ConfigJson);
            var collectionSettings = ExhibitionSettings.ParseStored(stored?.SettingsJson);
            var merged = ExhibitionSettings.Merge(parameters, ExhibitionSettings.ParseStored(exhibition.SettingsJson), collectionSettings);
            DropUnpublishedFeatured(merged, artworks.Select(a => a.Id).ToHashSet());

            var info = new PublicExhibitionInfo(exhibition.Code, exhibition.Slug, Parse(exhibition.TitleJson), exhibition.IsDefault,
                exhibition.SceneKind, exhibition.SceneUrl, exhibition.ThumbnailPath, ExhibitionPublicFilter.PublicConfigVersion,
                ExhibitionPublicFilter.PublicConfig(Parse(exhibition.ConfigJson)), ExhibitionPublicFilter.PublicSettings(merged),
                await PublicSceneAsync(exhibition, ct));
            return ExhibitionResult<PublicExhibitionView>.Success(
                new PublicExhibitionView(info, new PublicExhibitionCollection(collection.Id, collection.Slug), artworks));
        }

        /// <summary>
        /// Route publique du fichier de scène (2e contrôle d'Omar, 18/12) : sha256 complet du fichier
        /// /media/expositions/{code}/{file} SEULEMENT si l'exposition {code} existe, est PUBLIÉE (même règle d'état que
        /// <see cref="ExhibitionResolver"/> : <c>Status == Published</c> ; brouillon et retirée exclues), a SceneKind = Glb
        /// et si ce fichier est EXACTEMENT sa SceneUrl courante (une ancienne scène, gardée sur le disque, n'est plus servie).
        /// Sinon null (404). Aucune lecture du fichier demandé avant ce contrôle.
        /// </summary>
        public async Task<string?> PublicSceneFileSha256Async(string code, string file, CancellationToken ct = default)
        {
            var e = await _repo.GetByCodeAsync(code, ct);
            if (e == null || e.Status != ExhibitionStatuses.Published || e.SceneKind != SceneKinds.Glb) return null;
            if (!string.Equals(e.SceneUrl, $"/media/expositions/{code}/{file}", StringComparison.Ordinal)) return null;
            return (await PublicSceneAsync(e, ct))?.Sha256;
        }

        // Scène publique : seulement une exposition GLB dont le fichier existe ; sinon null (le moteur reste procédural).
        private async Task<PublicSceneView?> PublicSceneAsync(ExhibitionRecord e, CancellationToken ct)
            => e.SceneKind == SceneKinds.Glb && await DigestAsync(e, ct) is { } d ? new PublicSceneView("glb", e.SceneUrl!, d.Sha256, d.Bytes) : null;

        // Taille et sha256 du fichier de scène courant (null : pas de scène, ou fichier absent).
        private async Task<(long Bytes, string Sha256)?> DigestAsync(ExhibitionRecord e, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(e.SceneUrl) || _files == null) return null;
            if (!SceneDigests.TryGetValue(e.SceneUrl, out var d))
            {
                var bytes = await _files.ReadImageAsync(e.SceneUrl, ct);
                if (bytes == null)
                {
                    _logger.LogWarning("Scène GLB introuvable pour l'exposition {Code} : {Url}", e.Code, e.SceneUrl);
                    return null;
                }
                d = (bytes.LongLength, GlbSceneValidator.Sha256Hex(bytes));
                SceneDigests[e.SceneUrl] = d;
            }
            return d;
        }

        // ================================================================ scène GLB (admin)

        /// <summary>
        /// POST scène : validation pure (GlbSceneValidator), sha256, fichier scene-&lt;sha12&gt;.glb sous
        /// /media/expositions/&lt;code&gt;/ (même contenu = même fichier), puis SceneKind = Glb et SceneUrl. Rien n'est publié :
        /// l'état de l'exposition ne change pas.
        /// </summary>
        public async Task<ExhibitionResult<SceneUploadView>> UploadSceneAsync(int id, byte[]? bytes, string? contentType, string? user,
            CancellationToken ct = default)
        {
            var current = await _repo.GetByIdAsync(id, ct);
            if (current == null) return NotFound<SceneUploadView>();
            if (_files == null) return ExhibitionResult<SceneUploadView>.Fail(500, ExhibitionErrors.SceneInvalid, "Stockage des médias indisponible.");

            // Configuration dont la racine n'est pas un objet : 400 au message exact, rien d'écrit (2e contrôle d'Omar).
            if (GlbSceneValidator.ConfigError(current.ConfigJson) is { } configError)
                return Invalid<SceneUploadView>(ExhibitionErrors.SceneInvalid, configError);
            var check = GlbSceneValidator.Validate(bytes, contentType, GlbSceneValidator.ExpectedSlots(current.ConfigJson), _glbOptions);
            if (!check.Ok)
            {
                _logger.LogInformation("Scène refusée pour {Code} : {Errors}", current.Code, string.Join(" | ", check.Errors));
                return Invalid<SceneUploadView>(ExhibitionErrors.SceneInvalid, string.Join(" ", check.Errors));
            }

            var folder = $"expositions/{current.Code}";
            var url = await _files.SavePublicFileAsync(bytes!, folder, GlbSceneValidator.FileName(check.Sha256!), ct);
            // Empreinte de la route publique remplacée pour cette URL : un fichier abîmé remplacé ne garde pas un sha faux.
            SceneDigests[url] = (check.Bytes, check.Sha256!);
            if (current.SceneKind != SceneKinds.Glb || current.SceneUrl != url)
            {
                var previous = current.SceneUrl;
                current.SceneKind = SceneKinds.Glb;
                current.SceneUrl = url;
                current.UpdatedAt = DateTime.UtcNow;
                current = await _repo.UpdateAsync(current, ct) ?? current;
                // Scène remplacée : l'ancien fichier est supprimé du serveur (demande de l'utilisateur, 20/12/2026).
                if (!string.IsNullOrEmpty(previous) && previous != url)
                {
                    _files.DeleteImage(previous);
                    SceneDigests.TryRemove(previous, out _);
                }
            }
            _logger.LogInformation("Scène GLB de {Code} : {Url} ({Bytes} octets) par {User}", current.Code, url, check.Bytes, user ?? "?");
            return ExhibitionResult<SceneUploadView>.Success(new SceneUploadView(url, check.Sha256!, check.Bytes, check.Warnings,
                ToAdminView(current, withConfig: false)));
        }

        /// <summary>DELETE scène : retour au décor procédural ; le fichier est gardé (retour arrière possible).</summary>
        public async Task<ExhibitionResult<AdminExhibitionView>> ClearSceneAsync(int id, string? user, CancellationToken ct = default)
        {
            var current = await _repo.GetByIdAsync(id, ct);
            if (current == null) return NotFound<AdminExhibitionView>();
            if (current.SceneKind != SceneKinds.Procedural || current.SceneUrl != null)
            {
                current.SceneKind = SceneKinds.Procedural;
                current.SceneUrl = null;
                current.UpdatedAt = DateTime.UtcNow;
                current = await _repo.UpdateAsync(current, ct) ?? current;
                _logger.LogInformation("Scène de {Code} : retour au procédural par {User} (fichier gardé)", current.Code, user ?? "?");
            }
            return ExhibitionResult<AdminExhibitionView>.Success(ToAdminView(current, withConfig: false));
        }

        // ================================================================ admin

        public async Task<AdminExhibitionList> ListAsync(CancellationToken ct = default)
        {
            var all = await _repo.GetAllAsync(ct);
            var counts = await PublishedCountsAsync();
            var collections = (await _collections.GetCollectionsAsync()).OrderBy(c => c.SortOrder ?? int.MaxValue).ThenBy(c => c.Name).ToList();
            var choices = (await _repo.GetAllCollectionSettingsAsync(ct)).ToDictionary(s => s.CollectionId, s => s.ExhibitionId);

            var perCollection = collections.Select(c =>
            {
                var count = counts.TryGetValue(c.Id, out var n) ? n : 0;
                var chosen = choices.TryGetValue(c.Id, out var x) ? x : null;
                var r = ExhibitionResolver.Resolve(c.Id, count, all, chosen);
                var kind = r.Exhibition == null ? "none" : r.IsChosen ? "chosen" : r.IsDedicated ? "dedicated" : "default";
                // Collection dépubliée : jamais d'exposition publique, quelle que soit la règle.
                if (!c.IsPublished) { kind = "none"; r = r with { Exhibition = null, Reason = "collection dépubliée" }; }
                return new AdminCollectionExhibitionView(c.Id, c.Slug, c.Name, count, kind, r.Exhibition?.Code, r.Reason, chosen, r.Exhibition?.Id);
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

            var existing = await _repo.GetByCodeAsync(data!.Code, ct);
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

            // Le catalogue source peut être différent de celui de ce site.
            var collectionId = data.SiteCollectionId;
            if (collectionId is { } cid && await _collections.GetCollectionByIdAsync(cid) == null)
                collectionId = null;

            var now = DateTime.UtcNow;
            var record = new ExhibitionRecord
            {
                Code = data.Code,
                Slug = data.Slug,
                TitleJson = data.TitleJson,
                CollectionId = collectionId,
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

        /// <summary>
        /// Supprime une exposition en brouillon ou retirée (jamais une exposition publiée : la retirer d'abord ; jamais
        /// l'exposition par défaut, filet de toutes les collections et réimportée au démarrage). Les collections qui l'avaient
        /// choisie repassent en « Automatique » ; le fichier de scène et la vignette sont effacés du dossier public.
        /// </summary>
        public async Task<ExhibitionResult<bool>> DeleteAsync(int id, string? user, CancellationToken ct = default)
        {
            var current = await _repo.GetByIdAsync(id, ct);
            if (current == null) return NotFound<bool>();
            if (current.IsDefault)
                return ExhibitionResult<bool>.Fail(409, ExhibitionErrors.ForbiddenTransition,
                    "L'exposition par défaut ne se supprime pas : c'est elle qui s'affiche quand une collection n'a pas d'exposition.");
            if (current.Status == ExhibitionStatuses.Published)
                return ExhibitionResult<bool>.Fail(409, ExhibitionErrors.ForbiddenTransition,
                    "Exposition publiée : retirez-la d'abord, puis supprimez-la.");

            if (!await _repo.DeleteAsync(id, ct)) return NotFound<bool>();
            if (_files != null)
            {
                _files.DeleteImage(current.SceneUrl);
                _files.DeleteImage(current.ThumbnailPath);
            }
            Journal(current.Code, "supprimee", user, Describe(current), "(supprimée)");
            return ExhibitionResult<bool>.Success(true);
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

        /// <summary>
        /// Exposition choisie pour une collection (null : règle automatique). N'importe quelle exposition existante, partageable
        /// entre collections ; un brouillon peut être choisi mais n'est montré au public qu'une fois publié.
        /// </summary>
        public async Task<ExhibitionResult<AdminCollectionExhibitionView>> SetCollectionExhibitionAsync(int collectionId, int? exhibitionId,
            string? user, CancellationToken ct = default)
        {
            if (await _collections.GetCollectionByIdAsync(collectionId) == null)
                return NotFound<AdminCollectionExhibitionView>("Collection introuvable.");
            if (exhibitionId is { } eid && await _repo.GetByIdAsync(eid, ct) == null)
                return NotFound<AdminCollectionExhibitionView>("Exposition introuvable.");

            var before = (await _repo.GetCollectionSettingsAsync(collectionId, ct))?.ExhibitionId;
            await _repo.SaveCollectionExhibitionAsync(collectionId, exhibitionId, ct);
            _logger.LogInformation("Exposition : choix de la collection {CollectionId} modifié par {User} : {Before} -> {After}",
                collectionId, user ?? "?", before?.ToString() ?? "automatique", exhibitionId?.ToString() ?? "automatique");

            var row = (await ListAsync(ct)).Collections.First(c => c.CollectionId == collectionId);
            return ExhibitionResult<AdminCollectionExhibitionView>.Success(row);
        }

        // ================================================================ aperçu (admin)

        /// <summary>Nombre d'œuvres de démonstration d'un aperçu.</summary>
        public const int PreviewArtworkCount = 8;

        /// <summary>Durée de validité du lien de la scène d'aperçu.</summary>
        public static readonly TimeSpan PreviewSceneLifetime = TimeSpan.FromHours(2);

        /// <summary>
        /// Aperçu d'une exposition, QUEL QUE SOIT son état (brouillon compris), même réponse que l'endpoint public.
        /// Œuvres de démonstration : œuvres publiées du catalogue, prises tour à tour dans chaque collection
        /// (<see cref="PreviewArtworkCount"/> au plus). Scène GLB servie par un lien d'aperçu signé et limité dans le temps.
        /// </summary>
        public async Task<ExhibitionResult<PublicExhibitionView>> PreviewAsync(int id, int? collectionId = null, CancellationToken ct = default)
        {
            var exhibition = await _repo.GetByIdAsync(id, ct);
            if (exhibition == null) return NotFound<PublicExhibitionView>();

            // Collection donnée (bouton « Explorer ») : ses œuvres publiées et ses réglages s'il y en a assez ;
            // sinon œuvres de démonstration du catalogue.
            List<ArtworkViewModel> artworks = new();
            JsonObject? collectionSettings = null;
            if (collectionId is { } cid && await _collections.GetCollectionByIdAsync(cid) != null)
            {
                artworks = (await _artworkViews.GetArtworksAsync(cid.ToString(), includeDrafts: false)).Where(a => a.IsPublished).ToList();
                collectionSettings = ExhibitionSettings.ParseStored((await _repo.GetCollectionSettingsAsync(cid, ct))?.SettingsJson);
            }
            if (artworks.Count < ExhibitionResolver.MinimumPublishedArtworks)
            {
                collectionSettings = null;
                var published = (await _artworkViews.GetArtworksAsync(null, includeDrafts: false)).Where(a => a.IsPublished).ToList();
                artworks = published.GroupBy(a => a.CollectionId)
                    .SelectMany(g => g.Select((a, i) => (a, i)))
                    .OrderBy(x => x.i).ThenBy(x => x.a.CollectionId)
                    .Select(x => x.a).Take(PreviewArtworkCount).ToList();
            }

            var parameters = ExhibitionSettings.ReadParameters(exhibition.ConfigJson);
            var merged = ExhibitionSettings.Merge(parameters, ExhibitionSettings.ParseStored(exhibition.SettingsJson), collectionSettings);
            DropUnpublishedFeatured(merged, artworks.Select(a => a.Id).ToHashSet());

            PublicSceneView? scene = null;
            if (exhibition.SceneKind == SceneKinds.Glb && await DigestAsync(exhibition, ct) is { } d)
            {
                var file = exhibition.SceneUrl!.Split('/').Last();
                var token = ScenePreviewToken.Create(exhibition.Code, file, DateTime.UtcNow + PreviewSceneLifetime);
                scene = new PublicSceneView("glb", $"/media/expositions-apercu/{token}/{exhibition.Code}/{file}", d.Sha256, d.Bytes);
            }

            var info = new PublicExhibitionInfo(exhibition.Code, exhibition.Slug, Parse(exhibition.TitleJson), exhibition.IsDefault,
                exhibition.SceneKind, exhibition.SceneUrl, exhibition.ThumbnailPath, ExhibitionPublicFilter.PublicConfigVersion,
                ExhibitionPublicFilter.PublicConfig(Parse(exhibition.ConfigJson)), ExhibitionPublicFilter.PublicSettings(merged), scene);
            return ExhibitionResult<PublicExhibitionView>.Success(
                new PublicExhibitionView(info, new PublicExhibitionCollection(0, null), artworks));
        }

        /// <summary>
        /// Fichier de scène d'un aperçu : jeton valide (signé, non expiré, pour CE code et CE fichier) et fichier = scène
        /// COURANTE de l'exposition, quel que soit son état. Sinon null (404). Aucune lecture du fichier avant ce contrôle.
        /// </summary>
        public async Task<string?> PreviewSceneFileSha256Async(string token, string code, string file, CancellationToken ct = default)
        {
            if (!ScenePreviewToken.IsValid(token, code, file, DateTime.UtcNow)) return null;
            var e = await _repo.GetByCodeAsync(code, ct);
            if (e == null || e.SceneKind != SceneKinds.Glb) return null;
            if (!string.Equals(e.SceneUrl, $"/media/expositions/{code}/{file}", StringComparison.Ordinal)) return null;
            return (await DigestAsync(e, ct))?.Sha256;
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
