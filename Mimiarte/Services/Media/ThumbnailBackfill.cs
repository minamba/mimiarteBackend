using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Services.Media
{
    /// <summary>Bilan du rattrapage des vignettes (œuvres déjà publiées avant cette version).</summary>
    public sealed record ThumbnailBackfillReport(bool DryRun, int Artworks, int Created, int AlreadyThere, int Skipped, IReadOnlyList<string> Errors);

    /// <summary>
    /// Rattrapage des vignettes pour toutes les œuvres (brouillons compris), une image à la fois, idempotent :
    /// relancé, il ne refait rien. Lecture seule de la base ; n'écrit que des fichiers .webp dans /media/artworks/vignettes.
    /// À lancer UNE fois après la mise en ligne (POST /api/admin/media/vignettes), d'abord en essai (?essai=true).
    /// </summary>
    public class ThumbnailBackfill
    {
        private readonly IArtworkService _artworks;
        private readonly IArtworkThumbnails _thumbnails;
        private readonly ILogger<ThumbnailBackfill> _logger;

        public ThumbnailBackfill(IArtworkService artworks, IArtworkThumbnails thumbnails, ILogger<ThumbnailBackfill> logger)
        {
            _artworks = artworks ?? throw new ArgumentNullException(nameof(artworks));
            _thumbnails = thumbnails ?? throw new ArgumentNullException(nameof(thumbnails));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<ThumbnailBackfillReport> RunAsync(bool dryRun, CancellationToken ct = default)
        {
            var list = (await _artworks.GetArtworksAsync(null, includeDrafts: true)).Where(a => !string.IsNullOrWhiteSpace(a.ImagePath)).ToList();
            int created = 0, already = 0, skipped = 0;
            var errors = new List<string>();
            foreach (var a in list)
            {
                ct.ThrowIfCancellationRequested();
                if (dryRun)
                {
                    // Essai : rien n'est écrit ; « à créer » estimé d'après la largeur enregistrée de l'image.
                    var present = _thumbnails.List(a.ImagePath).Count;
                    var expected = a.ImageWidth is int w ? ThumbnailRules.WidthsFor(w).Count : ThumbnailRules.Widths.Count;
                    already += present;
                    created += Math.Max(0, expected - present);
                    continue;
                }
                try
                {
                    var run = await _thumbnails.EnsureAsync(a.ImagePath, ct);
                    if (run.Created.Count == 0 && run.Existing.Count == 0) skipped++;
                    created += run.Created.Count;
                    already += run.Existing.Count;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Une image illisible n'arrête pas le rattrapage ; le site garde imagePath pour elle.
                    errors.Add($"Œuvre {a.Id} : {ex.Message}");
                    _logger.LogWarning(ex, "Vignettes de l'œuvre {Id} non créées.", a.Id);
                }
            }
            _logger.LogInformation("Rattrapage des vignettes ({Mode}) : {Count} œuvres, {Created} à créer/créées, {Already} déjà là, {Skipped} ignorées, {Errors} erreur(s).",
                dryRun ? "essai" : "réel", list.Count, created, already, skipped, errors.Count);
            return new ThumbnailBackfillReport(dryRun, list.Count, created, already, skipped, errors);
        }
    }
}
