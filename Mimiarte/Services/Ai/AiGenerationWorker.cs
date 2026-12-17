using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Services.Ai
{
    /// <summary>File des générations à traiter (une à la fois : maîtrise des coûts et des quotas kie.ai).</summary>
    public class AiGenerationQueue
    {
        private readonly Channel<int> _channel = Channel.CreateUnbounded<int>();
        public void Enqueue(int jobId) => _channel.Writer.TryWrite(jobId);
        public IAsyncEnumerable<int> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
    }

    /// <summary>
    /// Traite les générations en arrière-plan. Pour chaque œuvre :
    /// 1. Claude a imaginé titre, fiche et prompt (une seule demande pour toute la série) ;
    /// 2. kie.ai peint l'image en 4K ;
    /// 3. création du brouillon + version web (2 400 px, WebP) ;
    /// 4. fichier d'impression HD : agrandissement ×2 chez kie.ai (ou la 4K telle quelle) ;
    /// 5. prix conseillé d'après le coût réel de la version de base.
    /// Une œuvre en échec n'arrête pas les suivantes ; tout est journalisé (étapes, crédits, erreurs).
    /// </summary>
    public class AiGenerationWorker : BackgroundService
    {
        private static readonly TimeSpan ImageTimeout = TimeSpan.FromMinutes(10);
        // Tarifs Claude Opus 5.5 ($ par million de jetons) pour estimer le coût du texte.
        private const decimal ClaudeInputPerMTok = 4m, ClaudeOutputPerMTok = 20m;

        private readonly AiGenerationQueue _queue;
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<AiGenerationWorker> _logger;

        public AiGenerationWorker(AiGenerationQueue queue, IServiceScopeFactory scopes, ILogger<AiGenerationWorker> logger)
        {
            _queue = queue;
            _scopes = scopes;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                using (var scope = _scopes.CreateScope())
                    foreach (var id in await scope.ServiceProvider.GetRequiredService<IAiGenerationRepository>().RecoverAsync())
                        _queue.Enqueue(id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Reprise des générations IA impossible au démarrage.");
            }

            await foreach (var jobId in _queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await RunAsync(jobId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Génération IA {Id} : erreur inattendue.", jobId);
                }
            }
        }

        private async Task RunAsync(int jobId, CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var sp = scope.ServiceProvider;
            var jobs = sp.GetRequiredService<IAiGenerationRepository>();
            var job = await jobs.GetAsync(jobId);
            if (job == null || job.Status != AiJobStatus.Pending) return;

            async Task Save(string? step = null)
            {
                if (step != null) job.Step = step;
                await jobs.SaveAsync(job);
            }

            job.Status = AiJobStatus.Running;
            job.StartedAt = DateTime.UtcNow;
            await Save("Préparation");

            if (job.TargetArtworkId is int target)
            {
                await RegenerateImageAsync(sp, job, target, Save, ct);
                job.FinishedAt = DateTime.UtcNow;
                await Save();
                ScheduleHdRetries(job, ct);
                return;
            }

            try
            {
                var collection = await sp.GetRequiredService<ICollectionService>().GetCollectionByIdAsync(job.CollectionId)
                    ?? throw new InvalidOperationException("Collection introuvable.");
                // Thème facultatif : sans thème, Claude s'appuie sur la description de la collection.
                Theme? theme = job.ThemeId is int themeId
                    ? await sp.GetRequiredService<IThemeService>().GetThemeByIdAsync(themeId) ?? throw new InvalidOperationException("Thème introuvable.")
                    : null;
                var titles = (await sp.GetRequiredService<IArtworkService>().GetArtworksAsync(job.CollectionId, includeDrafts: true))
                    .Select(a => a.Title).OfType<string>().ToList();

                // 1. Claude imagine toute la série d'un coup (œuvres bien distinctes les unes des autres).
                await Save("Claude imagine les œuvres et écrit les prompts…");
                var ideas = await sp.GetRequiredService<ClaudeArtworkWriter>().WriteAsync(
                    new ArtworkBrief(collection, theme, job.Count, job.AspectRatio, job.Instructions, titles), ct);
                job.ClaudeCostUsd = Math.Round((ideas.InputTokens * ClaudeInputPerMTok + ideas.OutputTokens * ClaudeOutputPerMTok) / 1_000_000m, 4);
                job.Items = ideas.Ideas.Select((idea, i) => new AiGenerationItem
                {
                    Index = i + 1,
                    Title = idea.Title,
                    AspectRatio = idea.AspectRatio,
                    Prompt = idea.Prompt,
                    Status = AiJobStatus.Pending,
                    Step = "En attente",
                }).ToList();
                await Save();

                for (var i = 0; i < ideas.Ideas.Count; i++)
                {
                    var item = job.Items[i];
                    item.Status = AiJobStatus.Running;
                    try
                    {
                        await GenerateOneAsync(sp, job, item, ideas.Ideas[i], theme, step => Save($"Œuvre {item.Index}/{job.Items.Count} : {step}"), ct);
                        item.Status = AiJobStatus.Done;
                        item.Step = item.Warning == null ? "Brouillon prêt" : "Brouillon prêt (fichier HD non agrandi)";
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Génération IA {Id}, œuvre {Index} en échec.", job.Id, item.Index);
                        // Si le brouillon existe déjà, l'œuvre n'est pas perdue : on le dit clairement.
                        item.Status = item.ArtworkId != null ? AiJobStatus.Partial : AiJobStatus.Failed;
                        item.Error = ex.Message;
                        item.Step = item.ArtworkId != null ? "Brouillon créé, étape suivante en échec" : "Échec";
                    }
                    await Save();
                }

                var created = job.Items.Count(it => it.ArtworkId != null);
                var complete = job.Items.Count(it => it.Status == AiJobStatus.Done && it.Warning == null);
                job.Status = complete == job.Items.Count ? AiJobStatus.Done : created > 0 ? AiJobStatus.Partial : AiJobStatus.Failed;
                job.Step = complete == job.Items.Count ? "Terminé"
                    : created == job.Items.Count ? "Œuvres créées, avec des réserves (voir ci-dessous)"
                    : $"{created} œuvre(s) sur {job.Items.Count} créée(s)";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Génération IA {Id} en échec.", job.Id);
                job.Status = AiJobStatus.Failed;
                job.Error = ex.Message;
                job.Step = "Échec";
            }
            job.FinishedAt = DateTime.UtcNow;
            await Save();
            ScheduleHdRetries(job, ct);
        }

        /// <summary>Délais des nouvelles tentatives automatiques d'agrandissement, après la fin d'une génération.</summary>
        private static readonly TimeSpan[] HdRetryDelays = { TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30) };

        /// <summary>
        /// Œuvres créées sans fichier HD agrandi (kie.ai indisponible) : nouvel essai automatique 10 puis 30 minutes plus tard,
        /// sans bloquer les autres générations. En cas de succès, la réserve disparaît du suivi.
        /// (Perdu si l'API redémarre entre-temps : le bouton « Créer le fichier HD avec l'IA » reste disponible.)
        /// </summary>
        private void ScheduleHdRetries(AiGenerationJob job, CancellationToken ct)
        {
            var pending = job.Items.Where(i => i.Warning != null && i.ArtworkId != null).Select(i => (i.Index, ArtworkId: i.ArtworkId!.Value)).ToList();
            foreach (var (index, artworkId) in pending)
            {
                _ = Task.Run(async () =>
                {
                    foreach (var delay in HdRetryDelays)
                    {
                        try { await Task.Delay(delay, ct); } catch (OperationCanceledException) { return; }
                        try
                        {
                            using var scope = _scopes.CreateScope();
                            var result = await scope.ServiceProvider.GetRequiredService<AiPrintFileService>().CreateAsync(artworkId, ct);
                            if (result.Status != Utils.OperationStatus.Success)
                            {
                                _logger.LogInformation("Fichier HD de l'œuvre {Id} : nouvel essai sans succès ({Message}).", artworkId, result.Message);
                                continue;
                            }
                            var jobs = scope.ServiceProvider.GetRequiredService<IAiGenerationRepository>();
                            var fresh = await jobs.GetAsync(job.Id);
                            var item = fresh?.Items.FirstOrDefault(i => i.Index == index);
                            if (fresh != null && item != null)
                            {
                                item.Warning = null;
                                item.PrintWidth = result.Value!.PrintWidth;
                                item.PrintHeight = result.Value.PrintHeight;
                                item.Step = item.Step?.Replace(" (fichier HD non agrandi)", string.Empty) + " · fichier HD agrandi au nouvel essai";
                                if (fresh.Items.All(i => i.Warning == null && i.Status == AiJobStatus.Done))
                                {
                                    fresh.Status = AiJobStatus.Done;
                                    fresh.Step = "Terminé";
                                }
                                await jobs.SaveAsync(fresh);
                            }
                            _logger.LogInformation("Fichier HD de l'œuvre {Id} agrandi au nouvel essai.", artworkId);
                            return;
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.LogWarning(ex, "Nouvel essai du fichier HD de l'œuvre {Id} en échec.", artworkId);
                        }
                    }
                }, CancellationToken.None);
            }
        }

        private async Task GenerateOneAsync(IServiceProvider sp, AiGenerationJob job, AiGenerationItem item, ArtworkIdea idea, Theme? theme,
            Func<string, Task> progress, CancellationToken ct)
        {
            var kie = sp.GetRequiredService<KieClient>();
            var artworks = sp.GetRequiredService<IArtworkViewModelBuilder>();
            var ai = sp.GetRequiredService<IOptionsSnapshot<AiOptions>>().Value;

            // 2. Peinture en 4K.
            item.Step = "Peinture en 4K (kie.ai)…";
            await progress(item.Step);
            var task = await kie.CreateImageTaskAsync(job.ImageModel, idea.Prompt, idea.AspectRatio, "4K", ct);
            var painted = await kie.WaitAsync(task, ImageTimeout, ct);
            item.Credits += painted.Credits;
            job.Credits += painted.Credits;
            item.SourceUrl = painted.Url;
            var downloaded = await kie.DownloadAsync(painted.Url, ct);
            var (rawWidth, rawHeight) = ImageProcessor.Size(downloaded);
            var (original, width, height) = FitRatio(idea.AspectRatio, downloaded, rawWidth, rawHeight);
            item.Width = width;
            item.Height = height;

            // 3. Brouillon + image du site.
            item.Step = "Création du brouillon…";
            await progress(item.Step);
            var price = await SuggestedPriceAsync(sp, (double)width / height, (width, height));
            item.Price = price;
            var created = await artworks.AddArtworkAsync(new ArtworkRequest
            {
                CollectionId = job.CollectionId,
                Title = idea.Title,
                Description = idea.Description,
                // Technique du thème si elle est imposée, sinon celle rédigée par Claude pour cette œuvre.
                Technique = !string.IsNullOrWhiteSpace(theme?.Technique) ? theme!.Technique : idea.Technique,
                Price = price,
                IsPublished = false,
            });
            if (created.Status != Utils.OperationStatus.Success) throw new InvalidOperationException(created.Message ?? "Création de l'œuvre impossible.");
            var artworkId = created.Value!.Id;
            item.ArtworkId = artworkId;

            var web = ImageProcessor.WebVersion(original);
            var image = await artworks.UpdateImageAsync(artworkId, new ArtworkImageUploadRequest
            {
                File = FormFileOf(web.Bytes, "image.webp", "image/webp"),
                Alt = idea.Alt,
                Width = web.Width,
                Height = web.Height,
            });
            if (image.Status != Utils.OperationStatus.Success) throw new InvalidOperationException(image.Message ?? "Envoi de l'image impossible.");

            // 4. Fichier d'impression HD.
            await MakePrintFileAsync(sp, job, item, artworkId, original, width, height, progress, ct);
        }


        /// <summary>
        /// Fichier d'impression : l'image 4K agrandie (avec nouvelles tentatives), ou l'image 4K elle-même si kie.ai reste
        /// indisponible (l'œuvre n'est jamais privée de fichier d'impression).
        /// </summary>
        private static async Task MakePrintFileAsync(IServiceProvider sp, AiGenerationJob job, AiGenerationItem item, int artworkId,
            byte[] original, int width, int height, Func<string, Task> progress, CancellationToken ct)
        {
            var artworks = sp.GetRequiredService<IArtworkViewModelBuilder>();
            // Par défaut, l'image 4K d'origine sert de fichier d'impression : elle n'est jamais perdue.
            byte[] print = original;
            if (job.Upscale)
            {
                try
                {
                    var upscaler = sp.GetRequiredService<AiUpscaler>();
                    var result = await upscaler.UpscaleAsync(original, $"mimiarte-{artworkId}", async attempt =>
                    {
                        item.Step = attempt == 1
                            ? "Fichier d'impression HD : agrandissement (kie.ai)…"
                            : $"Fichier d'impression HD : kie.ai indisponible, nouvel essai {attempt}/{AiUpscaler.GenerationAttempts}…";
                        await progress(item.Step);
                    }, ct, AiUpscaler.GenerationAttempts);
                    item.Credits += result.Credits;
                    job.Credits += result.Credits;
                    print = result.Bytes;
                }
                catch (Exception ex) when ((ex is KieException or HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
                {
                    // Agrandissement impossible : l'œuvre reste valable, avec l'image 4K d'origine comme fichier d'impression.
                    var maxCm = Math.Round(Math.Max(width, height) * 2.54 / 100);
                    item.Warning = $"Fichier HD non agrandi ({ex.Message}). Le fichier d'impression est l'image 4K d'origine "
                        + $"({width} × {height} px) : formats jusqu'à environ {maxCm} cm. Bouton « Créer le fichier HD avec l'IA » "
                        + "sur la fiche de l'œuvre pour réessayer.";
                }
            }
            item.Step = "Rangement du fichier d'impression…";
            await progress(item.Step);
            var hd = await artworks.UpdatePrintFileAsync(artworkId, FormFileOf(print, "print.jpg", "image/jpeg"), ct);
            if (hd.Status != Utils.OperationStatus.Success) throw new InvalidOperationException(hd.Message ?? "Rangement du fichier HD impossible.");
            item.PrintWidth = hd.Value!.PrintWidth;
            item.PrintHeight = hd.Value.PrintHeight;
        }


        /// <summary>
        /// Refait l'image d'une œuvre existante d'après sa fiche : Claude réécrit le prompt (même sujet, mêmes proportions),
        /// kie.ai peint en 4K, puis l'image du site et le fichier d'impression sont remplacés. Titre, textes et prix ne bougent pas.
        /// </summary>
        private async Task RegenerateImageAsync(IServiceProvider sp, AiGenerationJob job, int artworkId, Func<string?, Task> save, CancellationToken ct)
        {
            var item = new AiGenerationItem { Index = 1, Status = AiJobStatus.Running, Step = "Préparation", ArtworkId = artworkId, AspectRatio = job.AspectRatio };
            job.Items = [item];
            try
            {
                var artwork = await sp.GetRequiredService<IArtworkService>().GetArtworkByIdAsync(artworkId)
                    ?? throw new InvalidOperationException("Œuvre introuvable.");
                item.Title = artwork.Title;
                var collection = await sp.GetRequiredService<ICollectionService>().GetCollectionByIdAsync(artwork.CollectionId)
                    ?? throw new InvalidOperationException("Collection introuvable.");
                Theme? theme = job.ThemeId is int themeId ? await sp.GetRequiredService<IThemeService>().GetThemeByIdAsync(themeId) : null;
                // Prompt de la version précédente (génération d'origine de l'œuvre), pour garder le style.
                var jobs = sp.GetRequiredService<IAiGenerationRepository>();
                var previous = (await jobs.ListAsync(200)).Where(j => j.Id != job.Id)
                    .SelectMany(j => j.Items.Where(i => i.ArtworkId == artworkId && !string.IsNullOrEmpty(i.Prompt)))
                    .FirstOrDefault()?.Prompt;

                item.Step = "Claude relit la fiche et réécrit le prompt…";
                await save($"Œuvre « {artwork.Title} » : {item.Step}");
                var written = await sp.GetRequiredService<ClaudeArtworkWriter>().WriteImagePromptAsync(new ImageBrief(collection, theme,
                    artwork.Title ?? "Sans titre", artwork.Description, artwork.ImageAlt, job.AspectRatio!, previous, job.Instructions), ct);
                job.ClaudeCostUsd = Math.Round((written.InputTokens * ClaudeInputPerMTok + written.OutputTokens * ClaudeOutputPerMTok) / 1_000_000m, 4);
                item.Prompt = written.Prompt;

                var kie = sp.GetRequiredService<KieClient>();
                item.Step = "Peinture en 4K (kie.ai)…";
                await save($"Œuvre « {artwork.Title} » : {item.Step}");
                var task = await kie.CreateImageTaskAsync(job.ImageModel, written.Prompt, job.AspectRatio!, "4K", ct);
                var painted = await kie.WaitAsync(task, ImageTimeout, ct);
                item.Credits += painted.Credits;
                job.Credits += painted.Credits;
                item.SourceUrl = painted.Url;
                var downloaded = await kie.DownloadAsync(painted.Url, ct);
                var (rawWidth, rawHeight) = ImageProcessor.Size(downloaded);
                var (original, width, height) = FitRatio(job.AspectRatio!, downloaded, rawWidth, rawHeight);
                item.Width = width;
                item.Height = height;

                item.Step = "Remplacement de l'image du site…";
                await save($"Œuvre « {artwork.Title} » : {item.Step}");
                var web = ImageProcessor.WebVersion(original);
                var image = await sp.GetRequiredService<IArtworkViewModelBuilder>().UpdateImageAsync(artworkId, new ArtworkImageUploadRequest
                {
                    File = FormFileOf(web.Bytes, "image.webp", "image/webp"),
                    Alt = artwork.ImageAlt,
                    Width = web.Width,
                    Height = web.Height,
                });
                if (image.Status != Utils.OperationStatus.Success) throw new InvalidOperationException(image.Message ?? "Envoi de l'image impossible.");

                await MakePrintFileAsync(sp, job, item, artworkId, original, width, height, step => save($"Œuvre « {artwork.Title} » : {step}"), ct);
                item.Status = AiJobStatus.Done;
                item.Step = item.Warning == null ? "Nouvelle image en place" : "Nouvelle image en place (fichier HD non agrandi)";
                job.Status = item.Warning == null ? AiJobStatus.Done : AiJobStatus.Partial;
                job.Step = item.Warning == null ? "Terminé" : "Image remplacée, avec une réserve (voir ci-dessous)";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Régénération de l'image de l'œuvre {Id} en échec.", artworkId);
                item.Status = AiJobStatus.Failed;
                item.Error = ex.Message;
                item.Step = "Échec : l'ancienne image est conservée";
                job.Status = AiJobStatus.Failed;
                job.Error = ex.Message;
                job.Step = "Échec";
            }
        }

        /// <summary>
        /// Les formats vendus dépendent des proportions : l'image doit les respecter.
        /// Écart ≤ 2 % : gardée telle quelle. Écart ≤ 6 % (le modèle arrondit parfois sa taille) : recadrée au centre
        /// aux proportions exactes, quelques pixels en haut et en bas ou sur les côtés. Au-delà : refusée.
        /// </summary>
        private static (byte[] Bytes, int Width, int Height) FitRatio(string ratio, byte[] bytes, int width, int height)
        {
            var parts = ratio.Split(':');
            var expected = double.Parse(parts[0]) / double.Parse(parts[1]);
            var gap = Math.Abs((double)width / height / expected - 1);
            if (gap <= 0.02) return (bytes, width, height);
            if (gap > 0.06)
                throw new InvalidOperationException($"Image aux mauvaises proportions ({width} × {height} au lieu de {ratio}).");
            var cropped = ImageProcessor.CropToRatio(bytes, expected);
            return (cropped.Bytes, cropped.Width, cropped.Height);
        }

        /// <summary>Prix « Conseillé » : coût réel de la version de base × multiplicateur, TTC, arrondi en 9.</summary>
        private static async Task<decimal?> SuggestedPriceAsync(IServiceProvider sp, double ratio, (int, int) pixels)
        {
            var (settings, _, _) = await sp.GetRequiredService<PricingSettingsProvider>().GetAsync();
            var providerName = sp.GetRequiredService<IOptionsSnapshot<FulfillmentOptions>>().Value.Provider;
            var provider = sp.GetRequiredService<IFulfillmentProviderResolver>().Get(providerName);
            var costs = await sp.GetRequiredService<IPricingService>().GetCostsAsync(providerName);
            var offer = PricingEngine.BuildOffer(100m, ratio, MimiarteCatalog.Supports, costs, settings,
                spec => provider?.Supports(spec) ?? true, pixels);
            if (offer.Reference == null) return null;
            var level = settings.SuggestedLevels.FirstOrDefault(l => l.Label == "Conseillé")?.Factor ?? 1m;
            return PricingEngine.SuggestBasePrice(offer.Reference, level, settings);
        }

        private static IFormFile FormFileOf(byte[] bytes, string name, string contentType)
            => new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", name)
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType,
            };
    }
}
