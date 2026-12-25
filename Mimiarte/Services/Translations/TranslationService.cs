using System.Threading.Channels;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Services;
using Mimiarte.Domain.Translations;

namespace Mimiarte.Api.Services.Translations
{
    /// <summary>
    /// Ce qui doit être (re)traduit : un champ sans traduction, ou dont le texte français a changé (empreinte différente).
    /// Une traduction corrigée à la main est gardée tant que le français ne change pas. Œuvres : seulement celles en ligne
    /// (un brouillon est traduit à sa publication). Collections : toutes.
    /// </summary>
    public class TranslationService
    {
        private readonly IContentTranslationRepository _repo;
        private readonly IArtworkService _artworks;
        private readonly ICollectionService _collections;
        private readonly ContentTranslator _translator;

        public TranslationService(IContentTranslationRepository repo, IArtworkService artworks, ICollectionService collections, ContentTranslator translator)
        {
            _repo = repo;
            _artworks = artworks;
            _collections = collections;
            _translator = translator;
        }

        /// <summary>Champs français à traduire (null : contenu absent, ou œuvre non publiée).</summary>
        public async Task<TranslationSource?> SourceAsync(string kind, int id)
        {
            if (kind == ContentKinds.Artwork)
            {
                var a = await _artworks.GetArtworkByIdAsync(id);
                if (a == null || !a.IsPublished) return null;
                return new TranslationSource(kind, id, Fields(
                    (TranslatedFields.Title, a.Title), (TranslatedFields.Description, a.Description),
                    (TranslatedFields.Alt, a.ImageAlt), (TranslatedFields.Technique, a.Technique)));
            }
            if (kind == ContentKinds.Collection)
            {
                var c = await _collections.GetCollectionByIdAsync(id);
                if (c == null) return null;
                return new TranslationSource(kind, id, Fields(
                    (TranslatedFields.Name, c.Name), (TranslatedFields.Description, c.Description), (TranslatedFields.Alt, c.CoverAlt)));
            }
            return null;
        }

        private static IReadOnlyDictionary<string, string> Fields(params (string Key, string? Value)[] items)
            => items.Where(i => !string.IsNullOrWhiteSpace(i.Value)).ToDictionary(i => i.Key, i => i.Value!.Trim());

        /// <summary>
        /// Traduit ce qui manque ou a changé ; renvoie le nombre de textes traduits. force : retraduit aussi ce qui est à jour ;
        /// includeManual : remplace aussi les corrections faites à la main (bouton « Tout retraduire » de l'admin).
        /// </summary>
        public async Task<int> SyncAsync(string kind, int id, bool force, CancellationToken ct, bool includeManual = false)
        {
            var source = await SourceAsync(kind, id);
            if (source == null) return 0;
            var existing = await _repo.GetAllAsync(kind, id, ct);

            // Champs à traduire par langue.
            var todo = new Dictionary<string, HashSet<string>>();
            foreach (var lang in SiteLanguages.Targets)
                foreach (var (field, text) in source.Fields)
                {
                    var hash = SiteLanguages.Hash(text);
                    var row = existing.FirstOrDefault(t => t.Lang == lang && t.Field == field);
                    var stale = row == null || row.SourceHash != hash || (force && (includeManual || !row.IsManual));
                    if (stale) (todo.TryGetValue(lang, out var set) ? set : todo[lang] = new HashSet<string>()).Add(field);
                }
            if (todo.Count == 0 || !_translator.IsConfigured) return 0;

            // Un seul appel : l'union des champs, pour les langues concernées.
            var fields = todo.Values.SelectMany(s => s).ToHashSet();
            var sub = new TranslationSource(kind, id, source.Fields.Where(f => fields.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value));
            var result = await _translator.TranslateAsync(sub, todo.Keys.ToList(), ct);

            var rows = new List<ContentTranslation>();
            foreach (var (lang, values) in result)
                foreach (var (field, value) in values)
                    if (todo.TryGetValue(lang, out var wanted) && wanted.Contains(field))
                        rows.Add(new ContentTranslation
                        {
                            Kind = kind, EntityId = id, Lang = lang, Field = field, Value = value,
                            IsManual = false, SourceHash = SiteLanguages.Hash(source.Fields[field]),
                        });
            await _repo.SaveAsync(rows, ct);
            return rows.Count;
        }

        /// <summary>Correction à la main (admin) : gardée tant que le texte français ne change pas.</summary>
        public async Task<bool> SetManualAsync(string kind, int id, string lang, string field, string value, CancellationToken ct)
        {
            var source = await SourceAsync(kind, id) ?? await DraftSourceAsync(kind, id);
            if (source == null || !source.Fields.TryGetValue(field, out var french) || !SiteLanguages.Targets.Contains(lang)) return false;
            await _repo.SaveAsync(new[]
            {
                new ContentTranslation
                {
                    Kind = kind, EntityId = id, Lang = lang, Field = field, Value = value.Trim(),
                    IsManual = true, SourceHash = SiteLanguages.Hash(french),
                },
            }, ct);
            return true;
        }

        /// <summary>Champs français d'une œuvre même en brouillon (pour l'affichage dans l'admin).</summary>
        public async Task<TranslationSource?> DraftSourceAsync(string kind, int id)
        {
            if (kind != ContentKinds.Artwork) return await SourceAsync(kind, id);
            var a = await _artworks.GetArtworkByIdAsync(id);
            return a == null ? null : new TranslationSource(kind, id, Fields(
                (TranslatedFields.Title, a.Title), (TranslatedFields.Description, a.Description),
                (TranslatedFields.Alt, a.ImageAlt), (TranslatedFields.Technique, a.Technique)));
        }

        // ------------------------------------------------------------------ lecture (site public)

        /// <summary>Titres traduits des œuvres d'une commande (page de paiement, e-mails) ; vide en français.</summary>
        public async Task<IReadOnlyDictionary<int, string>> ArtworkTitlesAsync(IEnumerable<int> ids, string? lang, CancellationToken ct = default)
        {
            var l = SiteLanguages.Normalize(lang);
            if (l == SiteLanguages.Source) return new Dictionary<int, string>();
            var t = await _repo.GetAsync(ContentKinds.Artwork, ids.Distinct(), l, ct);
            return t.Where(kv => kv.Key.Field == TranslatedFields.Title && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key.EntityId, kv => kv.Value);
        }

        /// <summary>Noms traduits de collections (bandeau des promotions) ; vide en français.</summary>
        public async Task<IReadOnlyDictionary<int, string>> CollectionNamesAsync(IEnumerable<int> ids, string? lang, CancellationToken ct = default)
        {
            var l = SiteLanguages.Normalize(lang);
            if (l == SiteLanguages.Source) return new Dictionary<int, string>();
            var t = await _repo.GetAsync(ContentKinds.Collection, ids.Distinct(), l, ct);
            return t.Where(kv => kv.Key.Field == TranslatedFields.Name && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key.EntityId, kv => kv.Value);
        }

        public async Task LocalizeAsync(IReadOnlyList<ArtworkViewModel> items, string lang, CancellationToken ct = default)
        {
            if (lang == SiteLanguages.Source || items.Count == 0) return;
            var t = await _repo.GetAsync(ContentKinds.Artwork, items.Select(a => a.Id), lang, ct);
            var collections = await _repo.GetAsync(ContentKinds.Collection, items.Select(a => a.CollectionId), lang, ct);
            foreach (var a in items)
            {
                a.Title = t.GetValueOrDefault((a.Id, TranslatedFields.Title)) ?? a.Title;
                a.Description = t.GetValueOrDefault((a.Id, TranslatedFields.Description)) ?? a.Description;
                a.ImageAlt = t.GetValueOrDefault((a.Id, TranslatedFields.Alt)) ?? a.ImageAlt;
                a.Technique = t.GetValueOrDefault((a.Id, TranslatedFields.Technique)) ?? a.Technique;
                a.CollectionName = collections.GetValueOrDefault((a.CollectionId, TranslatedFields.Name)) ?? a.CollectionName;
            }
        }

        public async Task LocalizeAsync(IReadOnlyList<CollectionViewModel> items, string lang, CancellationToken ct = default)
        {
            if (lang == SiteLanguages.Source || items.Count == 0) return;
            var t = await _repo.GetAsync(ContentKinds.Collection, items.Select(c => c.Id), lang, ct);
            foreach (var c in items)
            {
                c.Name = t.GetValueOrDefault((c.Id, TranslatedFields.Name)) ?? c.Name;
                c.Description = t.GetValueOrDefault((c.Id, TranslatedFields.Description)) ?? c.Description;
                c.CoverAlt = t.GetValueOrDefault((c.Id, TranslatedFields.Alt)) ?? c.CoverAlt;
            }
        }
    }

    /// <summary>File des contenus à traduire (un même contenu n'y figure qu'une fois à la fois).</summary>
    public class TranslationQueue
    {
        private readonly Channel<(string Kind, int Id)> _channel = Channel.CreateUnbounded<(string, int)>();
        private readonly HashSet<(string, int)> _pending = new();

        public void Enqueue(string kind, int id)
        {
            lock (_pending) { if (!_pending.Add((kind, id))) return; }
            _channel.Writer.TryWrite((kind, id));
        }

        internal async ValueTask<(string Kind, int Id)> ReadAsync(CancellationToken ct)
        {
            var item = await _channel.Reader.ReadAsync(ct);
            lock (_pending) _pending.Remove(item);
            return item;
        }
    }

    /// <summary>
    /// Traduit en arrière-plan (l'enregistrement d'une œuvre n'attend jamais la traduction). Au démarrage puis toutes les
    /// 6 heures : vérifie tous les contenus (rapide si rien n'a changé : seules les empreintes sont comparées).
    /// </summary>
    public class TranslationWorker : BackgroundService
    {
        private readonly TranslationQueue _queue;
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<TranslationWorker> _logger;

        public TranslationWorker(TranslationQueue queue, IServiceScopeFactory scopes, ILogger<TranslationWorker> logger)
        {
            _queue = queue;
            _scopes = scopes;
            _logger = logger;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
            => Task.WhenAll(SweepLoopAsync(stoppingToken), ConsumeAsync(stoppingToken));

        private async Task SweepLoopAsync(CancellationToken ct)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) { return; }
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var collections = scope.ServiceProvider.GetRequiredService<ICollectionService>();
                    var artworks = scope.ServiceProvider.GetRequiredService<IArtworkService>();
                    foreach (var c in await collections.GetCollectionsAsync()) _queue.Enqueue(ContentKinds.Collection, c.Id);
                    foreach (var a in await artworks.GetArtworksAsync(null, false)) _queue.Enqueue(ContentKinds.Artwork, a.Id);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Traductions : vérification générale impossible."); }
                try { await Task.Delay(TimeSpan.FromHours(6), ct); } catch (OperationCanceledException) { return; }
            }
        }

        private async Task ConsumeAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                (string Kind, int Id) item;
                try { item = await _queue.ReadAsync(ct); } catch (OperationCanceledException) { return; }
                try
                {
                    using var scope = _scopes.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<TranslationService>();
                    await service.SyncAsync(item.Kind, item.Id, force: false, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Traduction de {Kind} {Id} en échec : elle sera retentée à la prochaine vérification.", item.Kind, item.Id);
                }
            }
        }
    }
}
