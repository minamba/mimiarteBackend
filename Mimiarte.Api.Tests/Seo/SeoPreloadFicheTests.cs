using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.Seo;
using Mimiarte.Api.Services.Translations;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Reviews;
using Mimiarte.Api.Utils;
using Moq;
using Xunit;

namespace Mimiarte.Api.Tests.Seo
{
    /// <summary>
    /// Fiche d'œuvre sous 2,5 s de LCP (tâche 20261223-1240) : l'image principale est annoncée dans le HTML servi
    /// (&lt;link rel="preload"&gt; avec le MÊME srcset / sizes que l'&lt;img&gt; de la fiche), l'instantané SEO ne télécharge
    /// plus l'original pleine taille en plus, et la route d'une seule œuvre a un cache HTTP et une 404 propres.
    /// </summary>
    public class SeoPreloadFicheTests
    {
        // Valeur littérale (pas SeoPages.PdpSizes) : un changement d'un seul côté doit faire échouer ce test.
        // Même littéral dans art_ia : src/lib/images/media.test.js (PDP_SIZES).
        private const string Sizes = "(max-width: 720px) 68vw, (max-width: 1120px) 34vw, (max-width: 1560px) 37vw, 580px";

        private static ArtworkViewModel Figuier(bool thumbnails = true, int width = 1792) => new()
        {
            Id = 1, CollectionId = 8, CollectionSlug = "alluvions", CollectionName = "Alluvions", Slug = "le-figuier", Title = "Le Figuier",
            IsPublished = true, FromPrice = 89m, ImagePath = "/media/artworks/abc.jpg", ImageWidth = width, ImageHeight = 2400,
            PublishedAt = DateTime.UtcNow.AddDays(-3),
            // Ordre volontairement mélangé : le srcset est trié par largeur, comme au front.
            ImageThumbnails = thumbnails
                ? new List<ThumbnailViewModel>
                {
                    new() { Width = 800, Url = "/media/artworks/vignettes/abc-800w-v1.webp" },
                    new() { Width = 400, Url = "/media/artworks/vignettes/abc-400w-v1.webp" },
                    new() { Width = 1200, Url = "/media/artworks/vignettes/abc-1200w-v1.webp" },
                }
                : new List<ThumbnailViewModel>(),
        };

        private const string SrcSet = "/media/artworks/vignettes/abc-400w-v1.webp 400w, /media/artworks/vignettes/abc-800w-v1.webp 800w, "
            + "/media/artworks/vignettes/abc-1200w-v1.webp 1200w, /media/artworks/abc.jpg 1792w";

        private static SeoPages Pages(ArtworkViewModel art)
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var col = new CollectionViewModel { Id = 8, Slug = "alluvions", Name = "Alluvions", IsPublished = true, CoverImagePath = "/media/c.jpg" };
            foreach (var lang in SeoPages.All)
                cache.Set($"seo:catalog:{lang}", new SeoCatalog.Snapshot(new[] { art }, new[] { col }));
            cache.Set($"seo:reviews:{art.Id}", new PublicReviewPage(Array.Empty<Review>(), 0, ReviewSummary.Empty));
            cache.Set("seo:signals", new SeoCatalog.Signals(true, null));
            var monitor = new Mock<IOptionsMonitor<OrderOptions>>();
            monitor.SetupGet(o => o.CurrentValue).Returns(new OrderOptions { SiteUrl = "https://site.test" });
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PrintFiles:PublicBaseUrl"] = "https://api.test" }).Build();
            return new SeoPages(new SeoCatalog(null!, null!, null!, null!, cache), new SiteUrls(config, env.Object, monitor.Object));
        }

        private static async Task<(string Head, string Body)> RenderAsync(ArtworkViewModel art, string lang, string rest)
        {
            var pages = Pages(art);
            var page = await pages.BuildAsync(lang, rest, CancellationToken.None);
            return (pages.Head(page, lang, rest), SeoPages.BodySnapshot(page));
        }

        [Fact]
        public void Sizes_de_la_fiche_identique_au_front()
            => Assert.Equal(Sizes, SeoPages.PdpSizes);

        [Theory]
        [InlineData("fr")]
        [InlineData("en")]
        [InlineData("de")]
        public async Task Fiche_annonce_son_image_principale_en_premier_dans_le_head(string lang)
        {
            var (head, _) = await RenderAsync(Figuier(), lang, "/artworks/le-figuier");
            var expected = $"<link rel=\"preload\" as=\"image\" href=\"/media/artworks/abc.jpg\" imagesrcset=\"{SrcSet}\" "
                + $"imagesizes=\"{Sizes}\" fetchpriority=\"high\" data-seo>";
            Assert.StartsWith(expected, head);
            Assert.Equal(1, Count(head, "rel=\"preload\""));
        }

        [Fact]
        public async Task Instantane_meme_fichier_que_la_fiche_et_plus_l_original_absolu()
        {
            var (_, body) = await RenderAsync(Figuier(), "fr", "/artworks/le-figuier");
            Assert.Contains($"<img src=\"/media/artworks/abc.jpg\" srcset=\"{SrcSet}\" sizes=\"{Sizes}\" alt=\"Le Figuier\" width=\"1792\" height=\"2400\">", body);
            Assert.DoesNotContain("https://api.test/media/artworks/abc.jpg", body);
        }

        [Fact]
        public async Task Image_de_partage_et_plan_du_site_gardent_l_adresse_absolue()
        {
            var (head, _) = await RenderAsync(Figuier(), "fr", "/artworks/le-figuier");
            Assert.Contains("<meta property=\"og:image\" content=\"https://api.test/media/artworks/abc.jpg\" data-seo>", head);
        }

        [Fact]
        public async Task Sans_vignette_preload_de_l_image_seule_sans_srcset()
        {
            var (head, body) = await RenderAsync(Figuier(thumbnails: false), "fr", "/artworks/le-figuier");
            Assert.StartsWith("<link rel=\"preload\" as=\"image\" href=\"/media/artworks/abc.jpg\" fetchpriority=\"high\" data-seo>", head);
            Assert.DoesNotContain("imagesrcset", head);
            Assert.Contains("<img src=\"/media/artworks/abc.jpg\" alt=", body);
            Assert.DoesNotContain("srcset", body);
        }

        [Fact]
        public void Original_pas_plus_large_que_la_grande_vignette_n_est_pas_ajoute()
        {
            var art = Figuier(width: 1200);
            Assert.Equal("/media/artworks/vignettes/abc-400w-v1.webp 400w, /media/artworks/vignettes/abc-800w-v1.webp 800w, "
                + "/media/artworks/vignettes/abc-1200w-v1.webp 1200w", SeoPages.ThumbnailSrcSet(art.ImageThumbnails, art.ImagePath, art.ImageWidth));
            Assert.Null(SeoPages.ThumbnailSrcSet(null, art.ImagePath, art.ImageWidth));
            Assert.Null(SeoPages.Hero(new ArtworkViewModel { Slug = "x" }));
        }

        [Theory]
        [InlineData("/")]
        [InlineData("/collections/alluvions")]
        [InlineData("/artworks/inconnue")]
        [InlineData("/cart")]
        public async Task Aucune_autre_page_n_a_de_preload(string rest)
        {
            var (head, _) = await RenderAsync(Figuier(), "fr", rest);
            Assert.DoesNotContain("rel=\"preload\"", head);
        }

        private static int Count(string s, string what)
        {
            var n = 0;
            for (var i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        // ------------------------------------------------------------------ route d'une seule œuvre

        private static ArtworkController Controller(ArtworkViewModel? result, bool admin)
        {
            var builder = new Mock<IArtworkViewModelBuilder>();
            builder.Setup(b => b.GetArtworkBySlugAsync(It.IsAny<string>(), It.IsAny<bool>())).ReturnsAsync(result);
            var services = new ServiceCollection()
                .AddSingleton(new TranslationService(null!, null!, null!, null!))   // français : jamais appelé au-delà
                .BuildServiceProvider();
            var identity = admin ? new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, Roles.Admin) }, "test") : new ClaimsIdentity();
            var ctx = new DefaultHttpContext { RequestServices = services, User = new ClaimsPrincipal(identity) };
            ctx.Request.Headers.AcceptLanguage = "fr";
            return new ArtworkController(builder.Object, NullLogger<ArtworkController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = ctx },
            };
        }

        [Fact]
        public async Task Route_slug_visiteur_cache_public_60_s_selon_la_langue()
        {
            var c = Controller(Figuier(), admin: false);
            var ok = Assert.IsType<OkObjectResult>(await c.GetArtworkBySlug("le-figuier"));
            Assert.Equal("le-figuier", Assert.IsType<ArtworkViewModel>(ok.Value).Slug);
            Assert.Equal("public, max-age=60", c.Response.Headers.CacheControl.ToString());
            Assert.Equal("Accept-Language", c.Response.Headers.Vary.ToString());
        }

        [Fact]
        public async Task Route_slug_administrateur_jamais_gardee()
        {
            var c = Controller(Figuier(), admin: true);
            Assert.IsType<OkObjectResult>(await c.GetArtworkBySlug("le-figuier"));
            Assert.Equal("private, no-store", c.Response.Headers.CacheControl.ToString());
        }

        [Fact]
        public async Task Route_slug_inconnue_404_propre_jamais_gardee()
        {
            var c = Controller(null, admin: false);
            var nf = Assert.IsType<NotFoundObjectResult>(await c.GetArtworkBySlug("inconnue"));
            Assert.Equal(404, nf.StatusCode);
            var json = System.Text.Json.JsonSerializer.Serialize(nf.Value);
            Assert.Equal("{\"code\":\"OEUVRE_INTROUVABLE\",\"message\":\"\\u0152uvre introuvable.\"}", json);
            Assert.Equal("no-store", c.Response.Headers.CacheControl.ToString());
        }
    }
}
