using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Api.Services.Translations;
using Mimiarte.Domain.Translations;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Promotions;
using Mimiarte.Domain.Services;
using Mimiarte.Security;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Offre saisie dans l'admin (dates en UTC, le front convertit l'heure de Paris). BannerTexts = texte du bandeau sous la
    /// navbar par langue (fr obligatoire si ShowInBanner) ; ShowInBanner absent = affichée s'il y a un texte français.
    /// </summary>
    public sealed record PromoOfferBody(string? Name, string? Mention, string? Kind, decimal Value, string? Target,
        List<string>? TargetKeys, DateTime? StartsAtUtc, DateTime? EndsAtUtc, bool Enabled, bool ShowCountdown,
        Dictionary<string, string?>? Mentions = null,
        Dictionary<string, string?>? BannerTexts = null, bool? ShowInBanner = null);

    public sealed record PromoVisibilityBody(bool Visible);

    /// <summary>Champs texte d'un visuel (multipart) ; les fichiers sont à part.</summary>
    public sealed class PromoVisualForm
    {
        public string? Title { get; set; }
        public string? MediaKind { get; set; }
        public IFormFile? Desktop { get; set; }
        public IFormFile? Mobile { get; set; }
        public IFormFile? Poster { get; set; }
        public IFormFile? MobilePoster { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public int? MobileWidth { get; set; }
        public int? MobileHeight { get; set; }
        /// <summary>JSON { "fr": { "alt": "…", "link": "/collections/…" }, "en": {…}, "de": {…} }.</summary>
        public string? TextsJson { get; set; }
        public DateTime? StartsAtUtc { get; set; }
        public DateTime? EndsAtUtc { get; set; }
        public bool RemoveMobile { get; set; }
    }

    /// <summary>
    /// Promotions : visuel à la place du héros de l'accueil et offres (remises). Lecture publique de ce qui est en vigueur ;
    /// admin réservé au droit « promotions » (super-admin d'office). Prix TOUJOURS calculés ici (OrderPricer pour le panier).
    /// </summary>
    [ApiController]
    public class PromotionsController : Controller
    {
        private static readonly string[] Languages = { "fr", "en", "de", "es", "it", "ar", "zh" };

        private readonly IPromotionStore _store;
        private readonly IPromotionPricingLoader _pricing;
        private readonly IArtworkService _artworks;
        private readonly IOfferCalculator _offers;
        private readonly IFileStorageService _files;
        private readonly ILogger<PromotionsController> _logger;
        private readonly IMemoryCache _cache;
        private readonly IPriceHistoryRecorder _recorder;
        private readonly ICollectionService? _collections;

        /// <summary>Prix des cartes gardés 60 s (listes très consultées ; une offre allumée s'y voit en une minute au plus).</summary>
        public static readonly TimeSpan CardsCache = TimeSpan.FromSeconds(60);

        public PromotionsController(IPromotionStore store, IPromotionPricingLoader pricing, IArtworkService artworks,
            IOfferCalculator offers, IFileStorageService files, ILogger<PromotionsController> logger, IMemoryCache cache,
            IPriceHistoryRecorder recorder, ICollectionService? collections = null)
        { _store = store; _pricing = pricing; _artworks = artworks; _offers = offers; _files = files; _logger = logger; _cache = cache; _recorder = recorder; _collections = collections; }

        private static string Lang(string? lang) => Languages.Contains(lang ?? "") ? lang! : "fr";

        private string Who => User.Identity?.Name ?? User.FindFirst("email")?.Value ?? "admin";
        private CancellationToken Ct => HttpContext.RequestAborted;

        // ================================================================== public

        /// <summary>Accueil : visuel affiché (ou null = héros normal) et offre à compte à rebours éventuelle.</summary>
        [HttpGet("api/promotions/home")]
        public async Task<IActionResult> Home([FromQuery] string? lang)
        {
            var now = DateTime.UtcNow;
            var visuals = await _store.ListVisualsAsync(Ct);
            var shownId = PromotionRules.ShownVisual(visuals.Select(v => v.ToRule()), now);
            var visual = visuals.FirstOrDefault(v => v.Id == shownId);
            var offers = (await _store.ListOffersAsync(Ct)).Where(o => PromotionRules.IsActive(o, now)).ToList();
            var countdown = offers.Where(o => o.ShowCountdown && o.EndsAtUtc != null).OrderBy(o => o.EndsAtUtc).FirstOrDefault();
            Response.Headers.CacheControl = "no-cache";
            return Ok(new
            {
                visual = visual == null ? null : PublicVisual(visual, lang),
                countdown = countdown == null ? null : new { mention = PromotionRules.MentionFor(countdown.Mention, countdown.Mentions, Lang(lang)), endsAt = countdown.EndsAtUtc },
                offers = offers.Select(o => new { o.Id, mention = PromotionRules.MentionFor(o.Mention, o.Mentions, Lang(lang)), o.Target, o.TargetKeys }),
            });
        }

        /// <summary>
        /// Bandeau sous la navbar : offres actives (dates + interrupteur) marquées « bandeau » avec un texte, dans la langue
        /// demandée (sinon le français). Lien : une seule collection → sa page, un seul tableau → sa fiche, sinon null ; les
        /// slugs sont rendus à part pour que le site construise l'adresse dans la bonne langue. Gardé 60 s, comme les cartes.
        /// </summary>
        [HttpGet("api/promotions/banner")]
        public async Task<IActionResult> Banner([FromQuery] string? lang)
        {
            var l = Lang(lang);
            var result = await _cache.GetOrCreateAsync($"promotions:banner:{l}", async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CardsCache;
                var offers = PromotionRules.BannerOffers(await _store.ListOffersAsync(Ct), DateTime.UtcNow);
                var translations = HttpContext?.RequestServices?.GetService<Mimiarte.Api.Services.Translations.TranslationService>();
                var items = new List<object>();
                foreach (var o in offers)
                {
                    var (collectionNames, works, collectionSlug, artworkSlug) = await BannerTargetsAsync(o, l, translations);
                    items.Add(new
                    {
                        id = o.Id,
                        code = (string?)null,
                        text = AutoBannerText.Build(o, l, collectionNames, works),
                        link = BannerLink(collectionSlug, artworkSlug),
                        collectionSlug,
                        artworkSlug,
                        endsAt = o.ShowCountdown ? o.EndsAtUtc : null,
                    });
                }
                // Codes promo ouverts à tous, cochés « Afficher dans le bandeau » et utilisables maintenant.
                if (HttpContext?.RequestServices?.GetService<IPromoCodeStore>() is { } codes)
                {
                    try
                    {
                        var now = DateTime.UtcNow;
                        var shown = (await codes.ListAsync(Ct)).Where(c => c.ShowInBanner && c.Scope != PromoCodeScopes.Customers && c.ShownInBannerFor(l)).ToList();
                        var usage = shown.Count > 0 ? await codes.UsageAsync(shown.Select(c => c.Id).ToList(), now, Ct) : new Dictionary<int, PromoCodeUsage>();
                        foreach (var c in shown.Where(c => PromoCodeRules.Status(c, usage.GetValueOrDefault(c.Id) ?? PromoCodeUsage.None, now) == PromoCodeStatuses.Active).OrderBy(c => c.Id))
                        {
                            var target = c.Scope switch { PromoCodeScopes.Collections => OfferTargets.Collections, PromoCodeScopes.Artworks => OfferTargets.Artworks, _ => OfferTargets.Site };
                            var asOffer = new PromoOffer(0, c.Code, "", c.Kind, c.Value, target, c.TargetKeys, c.StartsAtUtc, c.EndsAtUtc, true, false, null);
                            var (collectionNames, works, collectionSlug, artworkSlug) = await BannerTargetsAsync(asOffer, l, translations);
                            items.Add(new
                            {
                                id = -c.Id,   // négatif : jamais confondu avec une promotion
                                code = c.Code,
                                text = AutoBannerText.BuildCode(c, AutoBannerText.Build(asOffer, l, collectionNames, works), l),
                                link = BannerLink(collectionSlug, artworkSlug),
                                collectionSlug,
                                artworkSlug,
                                endsAt = (DateTime?)null,
                            });
                        }
                    }
                    catch (Exception ex) { _logger.LogWarning(ex, "Bandeau : codes promo illisibles."); }
                }
                return new { items };
            });
            Response.Headers.CacheControl = "no-cache";
            return Ok(result);
        }

        /// <summary>Noms (traduits) et slugs de la cible d'une offre ou d'un code, pour le texte et le lien du bandeau.</summary>
        private async Task<(List<string> CollectionNames, List<(string Title, string? Collection)> Works, string? CollectionSlug, string? ArtworkSlug)>
            BannerTargetsAsync(PromoOffer o, string l, Mimiarte.Api.Services.Translations.TranslationService? translations)
        {
            string? collectionSlug = null, artworkSlug = null;
            var collectionNames = new List<string>();
            var works = new List<(string Title, string? Collection)>();
            try
            {
                var ids = o.TargetKeys.Select(k => int.TryParse(k, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();
                if (o.Target == OfferTargets.Collections && _collections != null)
                {
                    var cols = new List<Mimiarte.Domain.Models.Collection>();
                    foreach (var id in ids) if (await _collections.GetCollectionByIdAsync(id) is { } c) cols.Add(c);
                    var names = translations != null ? await translations.CollectionNamesAsync(cols.Select(c => c.Id), l, Ct) : new Dictionary<int, string>();
                    collectionNames.AddRange(cols.Select(c => names.GetValueOrDefault(c.Id) ?? c.Name ?? string.Empty).Where(n => n.Length > 0));
                    if (ids.Count == 1) collectionSlug = cols.FirstOrDefault()?.Slug;
                }
                else if (o.Target == OfferTargets.Artworks)
                {
                    var arts = new List<Mimiarte.Domain.Models.Artwork>();
                    foreach (var id in ids) if (await _artworks.GetArtworkByIdAsync(id) is { IsOnSite: true } a) arts.Add(a);
                    var titles = translations != null ? await translations.ArtworkTitlesAsync(arts.Select(a => a.Id), l, Ct) : new Dictionary<int, string>();
                    var colNames = translations != null ? await translations.CollectionNamesAsync(arts.Select(a => a.CollectionId), l, Ct) : new Dictionary<int, string>();
                    foreach (var a in arts)
                    {
                        var colName = colNames.GetValueOrDefault(a.CollectionId) ?? a.CollectionName;
                        if (string.IsNullOrWhiteSpace(colName) && _collections != null)
                            colName = (await _collections.GetCollectionByIdAsync(a.CollectionId))?.Name;
                        works.Add((titles.GetValueOrDefault(a.Id) ?? a.Title ?? string.Empty, colName));
                    }
                    if (ids.Count == 1) artworkSlug = arts.FirstOrDefault()?.Slug;
                }
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Bandeau : cible de l'offre {Id} introuvable.", o.Id); }
            return (collectionNames, works, collectionSlug, artworkSlug);
        }

        /// <summary>Lien du bandeau (chemin français ; le site le refait dans sa langue à partir des slugs).</summary>
        public static string? BannerLink(string? collectionSlug, string? artworkSlug)
            => !string.IsNullOrWhiteSpace(collectionSlug) ? $"/collections/{collectionSlug}"
                : !string.IsNullOrWhiteSpace(artworkSlug) ? $"/artworks/{artworkSlug}" : null;

        /// <summary>Fiche œuvre : prix remisé de chaque combinaison (prix barré seulement s'il est légal).</summary>
        [HttpGet("api/promotions/artworks/{slug}")]
        public async Task<IActionResult> ArtworkPrices(string slug, [FromQuery] string? lang)
        {
            var l = Lang(lang);
            var artwork = int.TryParse(slug, out var id) ? await _artworks.GetArtworkByIdAsync(id) : await _artworks.GetArtworkBySlugAsync(slug);
            if (artwork == null || !artwork.IsOnSite) return NotFound(new { message = "Œuvre introuvable." });
            var offer = (await _offers.LoadAsync()).Build(artwork);
            var promos = await _pricing.LoadAsync(new[] { artwork.Id }, Ct);
            var prices = offer.Prices.Select(p => (p, d: promos.Apply(artwork, p))).Where(x => x.d != null).ToList();
            var first = prices.FirstOrDefault().d;
            return Ok(new
            {
                mention = first?.MentionIn(l),
                endsAt = prices.Where(x => x.d!.ShowCountdown).Select(x => x.d!.EndsAtUtc).Min(),
                prices = prices.Select(x => new
                {
                    x.p.Support, x.p.Size, x.p.Frame, x.p.Mat,
                    original = x.p.Price, price = x.d!.Price, reference = x.d.ReferencePrice, mention = x.d.MentionIn(l),
                }),
            });
        }

        /// <summary>
        /// Cartes des listes (collections, œuvres) : « à partir de » remisé de chaque œuvre et de chaque collection touchée par une
        /// offre en vigueur. reference = prix barré LÉGAL de la variante la moins chère (null = mention seule, pas de prix barré).
        /// Les œuvres et collections absentes gardent leur prix normal.
        /// </summary>
        [HttpGet("api/promotions/cards")]
        public async Task<IActionResult> Cards([FromQuery] string? lang)
        {
            var l = Lang(lang);
            var result = await _cache.GetOrCreateAsync($"promotions:cards:{l}", async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CardsCache;
                var artworks = (await _artworks.GetArtworksAsync(null, false)).Where(a => a.IsOnSite).ToList();
                var promos = await _pricing.LoadAsync(artworks.Select(a => a.Id).ToList(), Ct);
                if (promos.ActiveOffers.Count == 0) return new { artworks = new List<object>(), collections = new List<object>() };
                var context = await _offers.LoadAsync();
                var variants = artworks.Select(a => (a, prices: context.Build(a).Prices.Select(p => (p.Price, promos.Apply(a, p))).ToList())).ToList();
                object View(int id, CardPromo c) => new { id, price = c.Price, reference = c.ReferencePrice, mention = c.Discount.MentionIn(l) };
                return new
                {
                    artworks = variants.Select(x => (x.a.Id, card: PromotionRules.CardPrice(x.prices)))
                        .Where(x => x.card != null).Select(x => View(x.Id, x.card!)).ToList(),
                    collections = variants.GroupBy(x => x.a.CollectionId)
                        .Select(g => (id: g.Key, card: PromotionRules.CardPrice(g.SelectMany(x => x.prices))))
                        .Where(x => x.card != null).Select(x => View(x.id, x.card!)).ToList(),
                };
            });
            Response.Headers.CacheControl = "no-cache";
            return Ok(result);
        }

        // ================================================================== admin

        /// <summary>Historique (promotions et codes promo), 100 lignes par page, le plus récent d'abord.</summary>
        [HttpGet("api/admin/promotions/events")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> Events([FromQuery] int page = 1)
        {
            const int size = 100;
            var (items, total) = await _store.PageEventsAsync(Math.Max(1, page), size, Ct);
            return Ok(new { items, total, page = Math.Max(1, page), pageSize = size, pages = Math.Max(1, (total + size - 1) / size) });
        }

        /// <summary>Vide l'historique. Une ligne « historique vidé » reste, pour savoir qui l'a fait et quand.</summary>
        [HttpDelete("api/admin/promotions/events")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> ClearEvents()
        {
            var removed = await _store.ClearEventsAsync(Ct);
            await _store.AddEventAsync(new PromoEvent(DateTime.UtcNow, Who, "historique", 0, "suppression", $"{removed} ligne(s) supprimée(s)"), Ct);
            return Ok(new { removed });
        }

        [HttpGet("api/admin/promotions")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> AdminList()
        {
            var now = DateTime.UtcNow;
            var visuals = await _store.ListVisualsAsync(Ct);
            var shownId = PromotionRules.ShownVisual(visuals.Select(v => v.ToRule()), now);
            return Ok(new
            {
                visuals = visuals.Select(v => new { visual = v, displayedNow = v.Id == shownId }),
                offers = (await _store.ListOffersAsync(Ct)).Select(o => new { offer = o, activeNow = PromotionRules.IsActive(o, now) }),
                events = await _store.ListEventsAsync(100, Ct),
                limits = new { imageKb = PromotionRules.MaxImageBytes / 1024, videoMb = PromotionRules.MaxVideoBytes / 1024 / 1024, minWidth = PromotionRules.MinWidth },
            });
        }

        // ------------------------------------------------------------------ visuels

        [HttpPost("api/admin/promotions/visuals")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        [Consumes("multipart/form-data"), RequestSizeLimit(12 * 1024 * 1024)]
        public Task<IActionResult> CreateVisual([FromForm] PromoVisualForm form) => SaveVisual(null, form);

        [HttpPut("api/admin/promotions/visuals/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        [Consumes("multipart/form-data"), RequestSizeLimit(12 * 1024 * 1024)]
        public Task<IActionResult> UpdateVisual(int id, [FromForm] PromoVisualForm form) => SaveVisual(id, form);

        private async Task<IActionResult> SaveVisual(int? id, PromoVisualForm form)
        {
            var visual = id is int i ? await _store.GetVisualAsync(i, Ct) : new PromoVisualData { CreatedAtUtc = DateTime.UtcNow };
            if (visual == null) return NotFound(new { message = "Visuel introuvable." });

            var title = form.Title?.Trim();
            if (string.IsNullOrEmpty(title) || title.Length > 120) return BadRequest(new { message = "Titre interne obligatoire (120 caractères au plus)." });
            var kind = form.MediaKind == "video" ? "video" : "image";
            if (form.StartsAtUtc is { } s && form.EndsAtUtc is { } e && e <= s) return BadRequest(new { message = "La date de fin doit être après la date de début." });

            Dictionary<string, PromoVisualText> texts;
            try { texts = JsonSerializer.Deserialize<Dictionary<string, PromoVisualText>>(form.TextsJson ?? "{}", new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
            catch (JsonException) { return BadRequest(new { message = "Textes par langue illisibles." }); }
            texts = texts.Where(t => Languages.Contains(t.Key)).ToDictionary(t => t.Key, t => new PromoVisualText(Clean(t.Value.Alt, 200), CleanLink(t.Value.Link)));
            if (!texts.TryGetValue("fr", out var fr) || string.IsNullOrWhiteSpace(fr.Alt))
                return BadRequest(new { message = "Le texte alternatif en français est obligatoire (accessibilité)." });

            // Fichiers : type, marque MP4 et dimensions lus dans le CONTENU ; métadonnées des images (EXIF, GPS…) retirées sans
            // recompression (R051) ; nom GUID (cache long sûr).
            var saved = new List<string>();
            async Task<(string? Url, string? Error, (int Width, int Height)? Size)> Store(IFormFile? file, bool video, int? browserWidth)
            {
                if (file == null) return (null, null, null);
                var bytes = new byte[file.Length];
                await using (var input = file.OpenReadStream()) await input.ReadExactlyAsync(bytes, Ct);
                var check = CheckUpload(bytes, video, browserWidth);
                if (check.Error != null) return (null, $"{file.FileName} : {check.Error}", null);
                var url = await _files.SavePublicFileAsync(check.Bytes!, "promotions", $"{Guid.NewGuid():N}{check.Extension}", Ct);
                saved.Add(url);
                return (url, null, check.Size);
            }

            var desktop = await Store(form.Desktop, kind == "video", form.Width);
            var mobile = await Store(form.Mobile, kind == "video", form.MobileWidth);
            var poster = await Store(form.Poster, false, null);
            var mobilePoster = await Store(form.MobilePoster, false, null);
            var firstError = new[] { desktop, mobile, poster, mobilePoster }.Select(x => x.Error).FirstOrDefault(x => x != null);
            if (firstError != null) { saved.ForEach(_files.DeleteImage); return BadRequest(new { message = firstError }); }

            // Dimensions enregistrées : celles du fichier ; celles du navigateur seulement si le fichier ne les donne pas (vidéo).
            var oldFiles = new List<string?>();
            if (desktop.Url != null || kind != visual.MediaKind) { oldFiles.Add(visual.DesktopUrl); visual.DesktopUrl = desktop.Url; visual.Width = desktop.Size?.Width ?? form.Width; visual.Height = desktop.Size?.Height ?? form.Height; }
            if (mobile.Url != null || form.RemoveMobile || kind != visual.MediaKind) { oldFiles.Add(visual.MobileUrl); visual.MobileUrl = mobile.Url; visual.MobileWidth = mobile.Size?.Width ?? form.MobileWidth; visual.MobileHeight = mobile.Size?.Height ?? form.MobileHeight; }
            if (poster.Url != null || kind == "image") { oldFiles.Add(visual.PosterUrl); visual.PosterUrl = poster.Url; }
            if (mobilePoster.Url != null || kind == "image" || form.RemoveMobile) { oldFiles.Add(visual.MobilePosterUrl); visual.MobilePosterUrl = mobilePoster.Url; }
            visual.MediaKind = kind;

            if (visual.DesktopUrl == null) { saved.ForEach(_files.DeleteImage); return BadRequest(new { message = kind == "video" ? "Envoyez la vidéo (version ordinateur)." : "Envoyez l’image (version ordinateur)." }); }
            if (kind == "video" && visual.PosterUrl == null) { saved.ForEach(_files.DeleteImage); return BadRequest(new { message = "Une vidéo demande son image d’affiche (affichée pendant le chargement et si la vidéo ne se lit pas)." }); }
            if (visual.Width is not > 0 || visual.Height is not > 0) { saved.ForEach(_files.DeleteImage); return BadRequest(new { message = "Dimensions du visuel inconnues : renvoyez le fichier." }); }
            if (visual.Width < PromotionRules.MinWidth) { saved.ForEach(_files.DeleteImage); return BadRequest(new { message = $"Visuel trop petit ({visual.Width} px de large) : {PromotionRules.MinWidth} px au moins, 1920 conseillés." }); }

            visual.Title = title;
            visual.Texts = texts;
            visual.StartsAtUtc = form.StartsAtUtc;
            visual.EndsAtUtc = form.EndsAtUtc;
            visual.UpdatedAtUtc = DateTime.UtcNow;
            var result = await _store.SaveVisualAsync(visual, Ct);
            foreach (var old in oldFiles.Where(o => o != null && !saved.Contains(o))) _files.DeleteImage(old);
            await Log("visual", result.Id, id == null ? "creation" : "modification", $"{result.Title} ({result.MediaKind})");
            return Ok(result);
        }

        [HttpPost("api/admin/promotions/visuals/{id:int}/show")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> ShowVisual(int id)
        {
            var visual = await _store.GetVisualAsync(id, Ct);
            if (visual == null) return NotFound(new { message = "Visuel introuvable." });
            await _store.ShowVisualAsync(id, Ct);
            await Log("visual", id, "afficher-a-la-place", visual.Title);
            return Ok(new { id });
        }

        [HttpPost("api/admin/promotions/visuals/hide")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> HideVisual()
        {
            await _store.ShowVisualAsync(null, Ct);
            await Log("visual", 0, "retirer", "héros normal remis");
            return Ok(new { });
        }

        [HttpPost("api/admin/promotions/visuals/{id:int}/visibility")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> VisualVisibility(int id, [FromBody] PromoVisibilityBody body)
        {
            var visual = await _store.GetVisualAsync(id, Ct);
            if (visual == null) return NotFound(new { message = "Visuel introuvable." });
            visual.IsVisible = body.Visible;
            visual.UpdatedAtUtc = DateTime.UtcNow;
            await _store.SaveVisualAsync(visual, Ct);
            await Log("visual", id, body.Visible ? "rendre-visible" : "rendre-invisible", visual.Title);
            return Ok(visual);
        }

        [HttpDelete("api/admin/promotions/visuals/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> DeleteVisual(int id)
        {
            var visual = await _store.GetVisualAsync(id, Ct);
            if (visual == null) return NotFound(new { message = "Visuel introuvable." });
            await _store.DeleteVisualAsync(id, Ct);
            foreach (var f in new[] { visual.DesktopUrl, visual.MobileUrl, visual.PosterUrl, visual.MobilePosterUrl }) _files.DeleteImage(f);
            await Log("visual", id, "suppression", visual.Title);
            return Ok(new { id });
        }

        // ------------------------------------------------------------------ offres

        [HttpPost("api/admin/promotions/offers")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public Task<IActionResult> CreateOffer([FromBody] PromoOfferBody body) => SaveOffer(null, body);

        [HttpPut("api/admin/promotions/offers/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public Task<IActionResult> UpdateOffer(int id, [FromBody] PromoOfferBody body) => SaveOffer(id, body);

        private async Task<IActionResult> SaveOffer(int? id, PromoOfferBody body)
        {
            PromoOffer? previous = null;
            if (id is int i && (previous = await _store.GetOfferAsync(i, Ct)) == null) return NotFound(new { message = "Offre introuvable." });
            var offer = ToOffer(id ?? 0, body, previous);
            if (PromotionRules.Validate(offer) is { } error) return BadRequest(new { message = error });
            offer = await TranslateMentions(offer, previous);
            await RecordPrices();   // bornes passées relevées avec l'offre telle qu'elle était
            var saved = await _store.SaveOfferAsync(offer, Ct);
            await RecordPrices();   // nouveau prix pratiqué relevé tout de suite (interrupteur, valeur, cible, dates)
            await Log("offer", saved.Id, id == null ? "creation" : "modification", Describe(saved));
            ForgetBanner();
            return Ok(saved);
        }

        /// <summary>
        /// Mention traduite par Claude dans les langues laissées vides, et dans celles restées identiques à l'ancienne
        /// traduction quand le français a changé (traduction devenue fausse). Une traduction tapée à la main est gardée.
        /// En cas d'échec (clé absente, réseau) : enregistrée quand même, repli sur le français.
        /// </summary>
        private async Task<PromoOffer> TranslateMentions(PromoOffer offer, PromoOffer? previous)
        {
            var translator = HttpContext?.RequestServices?.GetService<ContentTranslator>();
            if (translator is not { IsConfigured: true }) return offer;
            var mentions = new Dictionary<string, string>(offer.Mentions ?? new Dictionary<string, string>());
            var frenchChanged = previous != null && previous.Mention.Trim() != offer.Mention.Trim();
            var todo = PromotionRules.MentionLanguages.Where(l =>
                !mentions.TryGetValue(l, out var cur) || string.IsNullOrWhiteSpace(cur)
                || (frenchChanged && previous!.Mentions != null && previous.Mentions.TryGetValue(l, out var old) && old == cur)).ToList();
            if (todo.Count == 0) return offer;
            try
            {
                var source = new TranslationSource("promotion", offer.Id, new Dictionary<string, string> { ["mention"] = offer.Mention });
                var result = await translator.TranslateAsync(source, todo, Ct);
                foreach (var (lang, values) in result)
                    if (values.TryGetValue("mention", out var text) && !string.IsNullOrWhiteSpace(text))
                        mentions[lang] = text.Length > 60 ? text[..60].TrimEnd() : text;
                return offer with { Mentions = mentions };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Traduction de la mention de l'offre {Id} impossible : repli sur le français.", offer.Id);
                return offer;
            }
        }

        /// <summary>Prévisualisation avant activation : œuvres touchées et prix (sans rien enregistrer).</summary>
        [HttpPost("api/admin/promotions/offers/preview")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> PreviewOffer([FromBody] PromoOfferBody body)
        {
            var offer = ToOffer(-1, body with { Enabled = true }, null) with { StartsAtUtc = null, ActivatedAtUtc = body.StartsAtUtc ?? DateTime.UtcNow };
            if (PromotionRules.Validate(offer with { ShowCountdown = false }) is { } error) return BadRequest(new { message = error });
            var artworks = (await _artworks.GetArtworksAsync(null, false)).Where(a => a.IsOnSite).ToList();
            var context = await _offers.LoadAsync();
            var history = await _store.PriceHistoryAsync(artworks.Select(a => a.Id).ToList(), Ct);
            var pricing = new PromotionPricing(new[] { offer }, history, DateTime.UtcNow);
            var rows = new List<object>();
            var touched = 0;
            foreach (var a in artworks)
            {
                var prices = context.Build(a).Prices.Select(p => (p, d: pricing.Apply(a, p))).Where(x => x.d != null).ToList();
                if (prices.Count == 0) continue;
                touched++;
                if (rows.Count >= 30) continue;
                var cheapest = prices.MinBy(x => x.d!.Price);
                rows.Add(new { a.Id, a.Title, a.CollectionName, variants = prices.Count, from = cheapest.p.Price, fromDiscounted = cheapest.d!.Price, reference = cheapest.d.ReferencePrice });
            }
            return Ok(new { touched, sample = rows });
        }

        [HttpDelete("api/admin/promotions/offers/{id:int}")]
        [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
        public async Task<IActionResult> DeleteOffer(int id)
        {
            var offer = await _store.GetOfferAsync(id, Ct);
            if (offer == null) return NotFound(new { message = "Offre introuvable." });
            await RecordPrices();
            await _store.DeleteOfferAsync(id, Ct);
            await RecordPrices();   // fin de la remise relevée à l'heure de la suppression
            await Log("offer", id, "suppression", Describe(offer));
            ForgetBanner();
            return Ok(new { id });
        }

        // ================================================================== outils

        /// <summary>
        /// Offre depuis la saisie ; l'activation est horodatée quand l'interrupteur passe à « allumé » (début des 30 jours).
        /// Offre déjà EXPIRÉE (fin ≤ maintenant) puis prolongée = nouvelle remise : nouvelle activation, sinon le prix barré
        /// serait calculé avant l'ancienne remise et resterait trop haut (art. L112-1-1).
        /// </summary>
        public static PromoOffer ToOffer(int id, PromoOfferBody b, PromoOffer? previous, DateTime? nowUtc = null)
        {
            var now = nowUtc ?? DateTime.UtcNow;
            var target = b.Target ?? OfferTargets.Site;
            var keys = target == OfferTargets.Site ? new List<string>()
                : (b.TargetKeys ?? new()).Select(k => k?.Trim() ?? "").Where(k => k.Length is > 0 and <= 60).Distinct().Take(500).ToList();
            var stillRunning = previous is { Enabled: true } && !(previous.EndsAtUtc is { } end && end <= now);
            var activated = b.Enabled ? (stillRunning ? previous!.ActivatedAtUtc : now) : null;
            // Mentions traduites : en, de, es, it, ar, zh (une autre clé est refusée par Validate) ; vide = français.
            var mentions = (b.Mentions ?? new()).Where(m => !string.IsNullOrWhiteSpace(m.Value))
                .ToDictionary(m => m.Key.Trim().ToLowerInvariant(), m => m.Value!.Trim());
            // Bandeau : textes non vides par langue (une langue inconnue est refusée par Validate).
            var banner = (b.BannerTexts ?? new()).Where(m => !string.IsNullOrWhiteSpace(m.Value))
                .GroupBy(m => m.Key.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Value!.Trim());
            var showInBanner = b.ShowInBanner ?? banner.ContainsKey("fr");
            return new PromoOffer(id, b.Name?.Trim() ?? "", b.Mention?.Trim() ?? "", b.Kind ?? "", b.Value, target, keys,
                Utc(b.StartsAtUtc), Utc(b.EndsAtUtc), b.Enabled, b.ShowCountdown, activated, mentions, banner, showInBanner);
        }

        private static DateTime? Utc(DateTime? d) => d is null ? null : d.Value.Kind == DateTimeKind.Utc ? d : d.Value.ToUniversalTime();

        /// <summary>Bandeau mis à jour tout de suite après une modification de l'admin (sinon dans la minute).</summary>
        private void ForgetBanner() => ForgetBannerCache(_cache);

        /// <summary>Oublie le bandeau gardé en cache, dans toutes les langues (aussi appelé par Admin · Codes promo).</summary>
        public static void ForgetBannerCache(IMemoryCache cache)
        {
            foreach (var l in Languages) cache.Remove($"promotions:banner:{l}");
        }

        private static string Describe(PromoOffer o)
            => $"{o.Name} · {(o.Kind == DiscountKinds.Percent ? $"-{o.Value} %" : $"-{o.Value} €")} · {o.Target}" +
               (o.TargetKeys.Count > 0 ? $" ({string.Join(", ", o.TargetKeys.Take(10))})" : "") +
               $" · {(o.Enabled ? "allumée" : "éteinte")} · du {o.StartsAtUtc:yyyy-MM-dd HH:mm} au {o.EndsAtUtc:yyyy-MM-dd HH:mm} UTC";

        /// <summary>
        /// Contrôle d'un fichier de visuel par son contenu : type réel (HEIC, AVIF, MOV refusés avec leur nom), poids, largeur
        /// d'au moins 600 px lue dans le fichier (images toujours ; vidéos MP4/WebM quand l'en-tête la donne) ET largeur envoyée
        /// par le navigateur ; images rendues sans métadonnées (EXIF, GPS, XMP…), pixels compressés intacts.
        /// </summary>
        public static (byte[]? Bytes, string? Extension, (int Width, int Height)? Size, string? Error) CheckUpload(byte[] bytes, bool expectVideo, int? browserWidth)
        {
            var head = bytes.AsSpan(0, Math.Min(64, bytes.Length));
            if (PromoMedia.FtypRefusal(head) is { } refused) return (null, null, null, refused);
            var ext = PromotionRules.DetectMedia(head);
            if (PromotionRules.CheckMedia(ext, bytes.LongLength, expectVideo) is { } error) return (null, null, null, error);
            var output = bytes;
            if (!PromotionRules.IsVideo(ext!))
            {
                var (clean, stripError) = PromoMedia.StripMetadata(bytes, ext!);
                if (stripError != null) return (null, null, null, stripError);
                output = clean!;
            }
            var size = PromoMedia.Dimensions(output, ext!);
            if (size == null && !PromotionRules.IsVideo(ext!)) return (null, null, null, "Dimensions de l’image illisibles : exportez-la de nouveau (JPEG, PNG ou WebP).");
            var width = size?.Width ?? browserWidth;
            if (width is not > 0) return (null, null, null, "Dimensions du visuel inconnues : renvoyez le fichier.");
            foreach (var w in new[] { size?.Width, browserWidth }.OfType<int>())
                if (w < PromotionRules.MinWidth) return (null, null, null, $"Visuel trop petit ({w} px de large) : {PromotionRules.MinWidth} px au moins, 1920 conseillés.");
            return (output, ext, size, null);
        }

        /// <summary>Relevé du prix pratiqué (prix barré légal) ; une erreur est journalisée, jamais bloquante pour l'admin.</summary>
        private async Task RecordPrices()
        {
            try { await _recorder.RecordNowAsync(CancellationToken.None); }
            catch (Exception ex) { _logger.LogError(ex, "Historique des prix : relevé après enregistrement d'une offre impossible."); }
        }

        private Task Log(string entity, int id, string action, string? details)
            => _store.AddEventAsync(new PromoEvent(DateTime.UtcNow, Who, entity, id, action, details), Ct);

        private static string? Clean(string? s, int max) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s; }

        /// <summary>Lien de destination : chemin du site seulement (« /… »), jamais une adresse externe ni « javascript: ».</summary>
        public static string? CleanLink(string? link)
        {
            link = link?.Trim();
            if (string.IsNullOrEmpty(link)) return null;
            if (!link.StartsWith('/') || link.StartsWith("//") || link.Contains('\\') || link.Length > 300) return null;
            return link;
        }

        private static object PublicVisual(PromoVisualData v, string? lang)
        {
            var l = Lang(lang);
            v.Texts.TryGetValue("fr", out var fr);
            v.Texts.TryGetValue(l, out var t);
            return new
            {
                v.Id, v.MediaKind, v.DesktopUrl, v.MobileUrl, v.PosterUrl, v.MobilePosterUrl, v.Width, v.Height, v.MobileWidth, v.MobileHeight,
                alt = string.IsNullOrWhiteSpace(t?.Alt) ? fr?.Alt : t!.Alt,
                link = string.IsNullOrWhiteSpace(t?.Link) ? fr?.Link : t!.Link,
                endsAt = v.EndsAtUtc,
            };
        }
    }
}
