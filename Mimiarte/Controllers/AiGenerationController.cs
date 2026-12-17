using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Ai;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>Création d'œuvres par IA (admin) : Claude imagine et rédige, kie.ai peint, le serveur crée les brouillons.</summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Oeuvres)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Rôle Admin requis")]
    [Route("api/admin/ai")]
    public class AiGenerationController : Controller
    {
        private readonly IAiGenerationRepository _jobs;
        private readonly AiGenerationQueue _queue;
        private readonly ICollectionService _collections;
        private readonly IThemeService _themes;
        private readonly KieClient _kie;
        private readonly AiOptions _options;

        public AiGenerationController(IAiGenerationRepository jobs, AiGenerationQueue queue, ICollectionService collections,
            IThemeService themes, KieClient kie, IOptionsSnapshot<AiOptions> options)
        {
            _jobs = jobs;
            _queue = queue;
            _collections = collections;
            _themes = themes;
            _kie = kie;
            _options = options.Value;
        }

        [HttpGet("status")]
        [SwaggerResponse(200, "Clés configurées, solde kie.ai, modèles et coûts")]
        public async Task<IActionResult> GetStatus(CancellationToken ct) => Ok(new
        {
            claudeConfigured = !string.IsNullOrWhiteSpace(_options.AnthropicApiKey),
            kieConfigured = !string.IsNullOrWhiteSpace(_options.KieApiKey),
            credits = _kie.IsConfigured ? await _kie.GetCreditsAsync(ct) : null,
            claudeModel = _options.ClaudeModel,
            models = _options.ImageModels.Select(m => new { id = m.Id, label = m.Label, credits = m.Credits4K }),
            upscaleCredits = _options.UpscaleCredits,
            maxPerJob = _options.MaxPerJob,
            ratios = ClaudeArtworkWriter.AllowedRatios,
        });

        [HttpPost("generations")]
        [SwaggerResponse(200, "Génération lancée (suivre son avancement avec GET generations/{id})")]
        [SwaggerResponse(400, "Demande invalide ou clés manquantes")]
        public async Task<IActionResult> Create([FromBody] AiGenerationRequest request)
        {
            var (job, error) = await StartAsync(request);
            return job == null ? BadRequest(new { message = error }) : Ok(job);
        }

        /// <summary>
        /// Relance une génération avec exactement la même demande (collection, thème, nombre, proportions, modèle,
        /// fichier HD et consigne). Option : supprimer d'abord ses brouillons (jamais une œuvre déjà publiée).
        /// </summary>
        [HttpPost("generations/{id:int}/regenerate")]
        [SwaggerResponse(200, "Nouvelle génération lancée")]
        [SwaggerResponse(400, "Génération encore en cours, ou demande devenue invalide")]
        [SwaggerResponse(404, "Génération introuvable")]
        public async Task<IActionResult> Regenerate(int id, [FromBody] RegenerateRequest? body,
            [FromServices] IArtworkService artworks, [FromServices] Builders.IArtworkViewModelBuilder builder)
        {
            var old = await _jobs.GetAsync(id);
            if (old == null) return NotFound(new { message = "Génération introuvable." });
            if (old.Status is AiJobStatus.Pending or AiJobStatus.Running)
                return BadRequest(new { message = "Cette génération est encore en cours : attendez qu'elle se termine." });
            if (old.TargetArtworkId != null)
                return BadRequest(new { message = "Pour refaire cette image, utilisez « Régénérer l'image » sur la fiche de l'œuvre." });

            var request = new AiGenerationRequest
            {
                CollectionId = old.CollectionId,
                ThemeId = old.ThemeId,
                Count = old.Count,
                AspectRatio = old.AspectRatio,
                ImageModel = old.ImageModel,
                Upscale = old.Upscale,
                Instructions = old.Instructions,
            };
            var (job, error) = await StartAsync(request, validateOnly: true);
            if (error != null) return BadRequest(new { message = error });

            int deleted = 0, kept = 0;
            if (body?.DeleteDrafts == true)
            {
                foreach (var artworkId in old.Items.Select(i => i.ArtworkId).OfType<int>())
                {
                    var artwork = await artworks.GetArtworkByIdAsync(artworkId);
                    if (artwork == null) continue;
                    if (artwork.IsPublished) { kept++; continue; }   // une œuvre en ligne n'est jamais supprimée ici
                    if ((await builder.DeleteArtworkAsync(artworkId)).Status == OperationStatus.Success) deleted++;
                }
            }
            (job, error) = await StartAsync(request);
            return job == null ? BadRequest(new { message = error }) : Ok(new { job, deleted, kept });
        }

        /// <summary>
        /// « Régénérer l'image » d'une œuvre : nouvelle peinture d'après sa fiche (titre, descriptions), mêmes proportions
        /// (donc mêmes formats et même prix), nouvelle image du site et nouveau fichier HD. Textes et prix inchangés.
        /// </summary>
        [HttpPost("artworks/{id:int}/regenerate-image")]
        [SwaggerResponse(200, "Régénération lancée (suivre avec GET generations/{id})")]
        [SwaggerResponse(400, "Clés manquantes, œuvre sans image ou régénération déjà en cours")]
        [SwaggerResponse(404, "Œuvre introuvable")]
        public async Task<IActionResult> RegenerateImage(int id, [FromServices] IArtworkService artworks)
        {
            if (!_options.IsConfigured)
                return BadRequest(new { message = "Ajoutez les clés Anthropic et kie.ai (section « Ai » de la configuration)." });
            var artwork = await artworks.GetArtworkByIdAsync(id);
            if (artwork == null) return NotFound(new { message = "Œuvre introuvable." });
            if (artwork.ImageWidth is not > 0 || artwork.ImageHeight is not > 0)
                return BadRequest(new { message = "Ajoutez d'abord une image : ses proportions servent de modèle." });

            var recent = await _jobs.ListAsync(200);
            if (recent.Any(j => j.TargetArtworkId == id && j.Status is AiJobStatus.Pending or AiJobStatus.Running))
                return BadRequest(new { message = "Une régénération de cette image est déjà en cours." });

            // Mêmes proportions que l'image actuelle (la plus proche des proportions vendables).
            var ratio = (double)artwork.ImageWidth!.Value / artwork.ImageHeight!.Value;
            var aspect = ClaudeArtworkWriter.AllowedRatios
                .OrderBy(r => { var p = r.Split(':'); return Math.Abs(Math.Log(ratio / (double.Parse(p[0]) / double.Parse(p[1])))); })
                .First();
            // Génération d'origine (si l'œuvre vient de l'IA) : même thème, même modèle, même consigne.
            var origin = recent.FirstOrDefault(j => j.TargetArtworkId == null && j.Items.Any(i => i.ArtworkId == id));

            var job = await _jobs.AddAsync(new AiGenerationJob
            {
                CollectionId = artwork.CollectionId,
                ThemeId = origin?.ThemeId,
                TargetArtworkId = id,
                Count = 1,
                AspectRatio = aspect,
                ImageModel = origin?.ImageModel ?? _options.ImageModels[0].Id,
                Upscale = true,
                Instructions = origin?.Instructions,
                Status = AiJobStatus.Pending,
                Step = "En file d'attente",
                CreatedBy = User.FindFirstValue("email"),
                CreatedAt = DateTime.UtcNow,
            });
            _queue.Enqueue(job.Id);
            return Ok(job);
        }

        /// <summary>Génération dont vient une œuvre (pour la retrouver depuis sa fiche).</summary>
        [HttpGet("artworks/{id:int}/generation")]
        [SwaggerResponse(200, "Génération d'origine de l'œuvre")]
        [SwaggerResponse(404, "Œuvre non créée par l'IA (ou génération trop ancienne)")]
        public async Task<IActionResult> GenerationOf(int id)
        {
            foreach (var job in (await _jobs.ListAsync(200)).Where(j => j.TargetArtworkId == null))
            {
                var item = job.Items.FirstOrDefault(i => i.ArtworkId == id);
                if (item != null) return Ok(new { jobId = job.Id, index = item.Index, instructions = job.Instructions, createdAt = job.CreatedAt });
            }
            return NotFound(new { message = "Cette œuvre n'a pas été créée par l'IA." });
        }

        private async Task<(AiGenerationJob? Job, string? Error)> StartAsync(AiGenerationRequest request, bool validateOnly = false)
        {
            if (!_options.IsConfigured)
                return (null, "Ajoutez les clés Anthropic et kie.ai (section « Ai » de la configuration) pour générer des œuvres.");
            if (request.Count > _options.MaxPerJob)
                return (null, $"{_options.MaxPerJob} œuvres au plus par génération.");
            if (!string.IsNullOrWhiteSpace(request.AspectRatio) && !ClaudeArtworkWriter.AllowedRatios.Contains(request.AspectRatio))
                return (null, "Proportions non vendables : choisissez 4:3, 3:2, 1:1 ou 5:4 (paysage ou portrait).");
            var model = string.IsNullOrWhiteSpace(request.ImageModel) ? _options.ImageModels[0].Id : request.ImageModel;
            if (_options.ImageModels.All(m => m.Id != model))
                return (null, "Modèle d'image inconnu.");

            var collection = await _collections.GetCollectionByIdAsync(request.CollectionId);
            if (collection == null) return (null, "Collection introuvable.");
            if (request.ThemeId is int themeId)
            {
                var theme = await _themes.GetThemeByIdAsync(themeId);
                if (theme == null || theme.CollectionId != request.CollectionId)
                    return (null, "Ce thème n'appartient pas à la collection choisie.");
            }

            if (validateOnly) return (null, null);

            var job = await _jobs.AddAsync(new AiGenerationJob
            {
                CollectionId = request.CollectionId,
                ThemeId = request.ThemeId,
                Count = request.Count,
                AspectRatio = string.IsNullOrWhiteSpace(request.AspectRatio) ? null : request.AspectRatio,
                ImageModel = model,
                Upscale = request.Upscale,
                Instructions = string.IsNullOrWhiteSpace(request.Instructions) ? null : request.Instructions.Trim(),
                Status = AiJobStatus.Pending,
                Step = "En file d'attente",
                CreatedBy = User.FindFirstValue("email"),
                CreatedAt = DateTime.UtcNow,
            });
            _queue.Enqueue(job.Id);
            return (job, null);
        }

        [HttpGet("generations/{id:int}")]
        [SwaggerResponse(200, "Avancement d'une génération")]
        [SwaggerResponse(404, "Génération introuvable")]
        public async Task<IActionResult> Get(int id)
            => await _jobs.GetAsync(id) is { } job ? Ok(job) : NotFound(new { message = "Génération introuvable." });

        [HttpGet("generations")]
        [SwaggerResponse(200, "Dernières générations")]
        public async Task<IActionResult> List([FromQuery] int limit = 10)
            => Ok(await _jobs.ListAsync(Math.Clamp(limit, 1, 50)));

        /// <summary>« Créer le fichier HD avec l'IA » : agrandit l'image de l'œuvre et l'enregistre comme fichier d'impression (≈ 12 crédits).</summary>
        [HttpPost("artworks/{id:int}/print-file")]
        [SwaggerResponse(200, "Fichier d'impression HD créé")]
        [SwaggerResponse(400, "kie.ai indisponible, clé absente ou fichier déjà en HD")]
        public async Task<IActionResult> CreatePrintFile(int id, [FromServices] AiPrintFileService service, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_options.KieApiKey))
                return BadRequest(new { message = "Ajoutez la clé kie.ai (Ai:KieApiKey) pour créer le fichier HD." });
            var result = await service.CreateAsync(id, ct);
            return result.Status switch
            {
                Utils.OperationStatus.Success => Ok(result.Value),
                Utils.OperationStatus.NotFound => NotFound(new { message = result.Message }),
                _ => BadRequest(new { message = result.Message }),
            };
        }
    }
}
