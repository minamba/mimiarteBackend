using AutoMapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Builders.impl;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Media;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;
using Moq;
using SkiaSharp;

namespace Mimiarte.Api.Tests.Media
{
    /// <summary>
    /// Vignettes des images d'œuvres (signalement d'Adam du 18/12/2026 : 42 images de 1600 à 2000 px, jusqu'à 915 Ko,
    /// une seule taille, aucun Cache-Control). Tout se passe dans un dossier temporaire : ni base, ni serveur, ni réseau.
    /// </summary>
    public sealed class ThumbnailTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "mimiarte-vignettes-" + Guid.NewGuid().ToString("N"));
        private string ArtworksDir => Path.Combine(_root, "artworks");
        private string ThumbDir => Path.Combine(_root, "artworks", "vignettes");

        public ThumbnailTests() => Directory.CreateDirectory(ArtworksDir);
        public void Dispose() { try { Directory.Delete(_root, recursive: true); } catch (IOException) { } }

        private ArtworkThumbnails Service() => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:PublicPath"] = _root,
            ["Storage:PublicRequestPath"] = "/media",
        }).Build(), NullLogger<ArtworkThumbnails>.Instance);

        // Image de synthèse (dégradés + motif) au nom GUID, comme FileStorageService : renvoie son imagePath.
        private string MakeImage(int width, int height, string? name = null)
        {
            name ??= Guid.NewGuid().ToString("N");
            using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
            var rnd = new Random(width * 31 + height);
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    bmp.SetPixel(x, y, new SKColor((byte)(x * 255 / width), (byte)(y * 255 / height), (byte)((x ^ y) & 0xFF ^ rnd.Next(24))));
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Webp, 90);
            File.WriteAllBytes(Path.Combine(ArtworksDir, name + ".webp"), data.ToArray());
            return $"/media/artworks/{name}.webp";
        }

        private static (int W, int H) SizeOf(string file)
        {
            using var codec = SKCodec.Create(file);
            return (codec.Info.Width, codec.Info.Height);
        }

        private string FileOf(string url) => Path.Combine(_root, url["/media/".Length..].Replace('/', Path.DirectorySeparatorChar));

        // ---------- Règles pures ----------

        [Theory]
        [InlineData(2000, new[] { 400, 800, 1200 })]
        [InlineData(1201, new[] { 400, 800, 1200 })]
        [InlineData(1200, new[] { 400, 800 })]      // 1200 px pile : pas de copie à l'identique
        [InlineData(801, new[] { 400, 800 })]
        [InlineData(800, new[] { 400 })]
        [InlineData(400, new int[0])]               // jamais d'agrandissement
        [InlineData(300, new int[0])]
        public void Largeurs_jamais_au_dela_de_l_original(int original, int[] expected)
            => Assert.Equal(expected, ThumbnailRules.WidthsFor(original));

        [Theory]
        [InlineData(2000, 1500, 800, 600)]     // 4:3
        [InlineData(1600, 2000, 800, 1000)]    // 4:5
        [InlineData(1800, 1005, 800, 447)]     // 446,67 → 447 (le plus proche)
        [InlineData(1344, 1800, 400, 536)]     // 535,71 → 536
        [InlineData(2000, 1000, 1200, 600)]    // 2:1 (toile)
        public void Hauteur_homothetique_au_pixel_pres(int w, int h, int target, int expectedHeight)
        {
            var height = ThumbnailRules.HeightFor(w, h, target);
            Assert.Equal(expectedHeight, height);
            Assert.True(Math.Abs(height - (double)target * h / w) <= 0.5);
        }

        [Theory]
        [InlineData("/media/artworks/0123456789abcdef0123456789abcdef.webp", "0123456789abcdef0123456789abcdef")]
        [InlineData("/media/artworks/demo-horizons-dunes-d-or.webp", "demo-horizons-dunes-d-or")]
        [InlineData("/media/artworks/../secret.webp", null)]
        [InlineData("/media/artworks/sub/x.webp", null)]
        [InlineData("/media/home/x.webp", null)]
        [InlineData("/autre/artworks/x.webp", null)]
        [InlineData("/media/artworks/x.gif", null)]
        [InlineData(null, null)]
        public void Seules_les_images_d_oeuvres_ont_des_vignettes(string? path, string? stem)
            => Assert.Equal(stem, ThumbnailRules.StemOf(path, "/media"));

        // ---------- Génération réelle (SkiaSharp) ----------

        [Theory]
        [InlineData(2000, 1500)]
        [InlineData(1600, 2000)]
        [InlineData(1800, 1005)]
        [InlineData(2000, 1000)]
        public async Task Vignettes_aux_bonnes_largeurs_meme_proportion_et_legeres(int w, int h)
        {
            var path = MakeImage(w, h);
            var run = await Service().EnsureAsync(path);

            Assert.Equal(new[] { 400, 800, 1200 }, run.Created);
            var list = Service().List(path);
            Assert.Equal(new[] { 400, 800, 1200 }, list.Select(t => t.Width));
            foreach (var t in list)
            {
                Assert.Matches(@"^/media/artworks/vignettes/[0-9a-f]{32}-\d+w-v1\.webp$", t.Url);
                var (tw, th) = SizeOf(FileOf(t.Url));
                Assert.Equal(t.Width, tw);
                Assert.True(Math.Abs(th - (double)tw * h / w) <= 1.0, $"{tw}×{th} pour {w}×{h}");   // proportion à 1 px près
                if (t.Width <= ThumbnailRules.GridWidth)
                    Assert.True(new FileInfo(FileOf(t.Url)).Length <= ThumbnailRules.MaxGridBytes, $"{t.Url} trop lourde");
            }
            // L'original n'est jamais touché.
            Assert.Equal((w, h), SizeOf(FileOf(path)));
        }

        [Fact]
        public async Task Petite_image_aucun_agrandissement()
        {
            var small = MakeImage(700, 933);
            var run = await Service().EnsureAsync(small);
            Assert.Equal(new[] { 400 }, run.Created);
            Assert.All(Directory.GetFiles(ThumbDir), f => Assert.True(SizeOf(f).W < 700));

            var tiny = MakeImage(380, 507);
            Assert.Empty((await Service().EnsureAsync(tiny)).Created);
            Assert.Empty(Service().List(tiny));   // le site garde imagePath
        }

        [Fact]
        public async Task Generation_idempotente_rien_n_est_reecrit()
        {
            var path = MakeImage(1800, 1350);
            await Service().EnsureAsync(path);
            var stamps = Directory.GetFiles(ThumbDir).ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f));

            var again = await Service().EnsureAsync(path);
            Assert.Empty(again.Created);
            Assert.Equal(new[] { 400, 800, 1200 }, again.Existing);
            Assert.All(stamps, kv => Assert.Equal(kv.Value, File.GetLastWriteTimeUtc(kv.Key)));
            Assert.Empty(Directory.GetFiles(ThumbDir, "*.tmp"));
        }

        [Fact]
        public async Task Image_absente_ou_hors_oeuvres_rien_a_faire_et_suppression_des_vignettes()
        {
            Assert.Empty((await Service().EnsureAsync("/media/artworks/absente.webp")).Created);
            Assert.Empty((await Service().EnsureAsync("/media/home/x.webp")).Created);

            var path = MakeImage(1000, 800);
            await Service().EnsureAsync(path);
            Assert.Equal(2, Service().List(path).Count);
            Service().Delete(path);
            Assert.Empty(Service().List(path));
            Assert.True(File.Exists(FileOf(path)));   // l'original n'est pas supprimé par les vignettes
        }

        [Fact]
        public async Task Vraies_oeuvres_de_demo_vignette_de_grille_sous_150_Ko()
        {
            // Images de la démo « Horizons » (dépôt) : œuvres réelles de 1344 à 1800 px.
            var demo = Path.Combine(AppContext.BaseDirectory, "DemoData", "horizons");
            var files = Directory.GetFiles(demo, "*.webp");
            Assert.NotEmpty(files);
            foreach (var f in files)
            {
                var name = Guid.NewGuid().ToString("N");
                File.Copy(f, Path.Combine(ArtworksDir, name + ".webp"));
                var path = $"/media/artworks/{name}.webp";
                await Service().EnsureAsync(path);
                var grid = Service().List(path).Single(t => t.Width == 800);
                Assert.True(new FileInfo(FileOf(grid.Url)).Length <= ThumbnailRules.MaxGridBytes);
                var (w, h) = SizeOf(f);
                var (tw, th) = SizeOf(FileOf(grid.Url));
                Assert.True(Math.Abs(th - (double)tw * h / w) <= 1.0);
            }
        }

        // ---------- Cache-Control ----------

        [Theory]
        [InlineData("/media/artworks/vignettes/0123456789abcdef0123456789abcdef-800w-v1.webp", MediaCachePolicy.Immutable)]
        [InlineData("/media/artworks/0123456789abcdef0123456789abcdef.webp", MediaCachePolicy.Immutable)]
        [InlineData("/media/home/0123456789abcdef0123456789abcdef.jpg", MediaCachePolicy.Immutable)]
        [InlineData("/media/artworks/demo-horizons-dunes-d-or.webp", MediaCachePolicy.Short)]     // nom réécrit par la démo
        [InlineData("/media/artworks/vignettes/x-800w.webp", MediaCachePolicy.Short)]              // non versionné
        [InlineData("/media/artworks/0123456789ABCDEF0123456789ABCDEF.webp", MediaCachePolicy.Short)]
        [InlineData("/autre/artworks/0123456789abcdef0123456789abcdef.webp", MediaCachePolicy.Short)]
        [InlineData(null, MediaCachePolicy.Short)]
        public void Politique_de_cache(string? path, string expected)
            => Assert.Equal(expected, MediaCachePolicy.For(path, "/media"));

        // Middleware réel des fichiers statiques, avec les options de Program.cs (MediaStaticFiles).
        private async Task<HttpResponse> Serve(string url)
        {
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.WebRootFileProvider).Returns(new Microsoft.Extensions.FileProviders.NullFileProvider());
            var middleware = new StaticFileMiddleware(_ => { ((DefaultHttpContext)_).Response.StatusCode = 404; return Task.CompletedTask; },
                env.Object, Microsoft.Extensions.Options.Options.Create(MediaStaticFiles.Options(_root, "/media")), NullLoggerFactory.Instance);
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = "GET";
            ctx.Request.Path = url;
            ctx.Response.Body = new MemoryStream();
            await middleware.Invoke(ctx);
            return ctx.Response;
        }

        [Fact]
        public async Task En_tetes_reels_cache_long_sur_vignette_et_original_guid_court_sinon()
        {
            var path = MakeImage(1000, 750);
            await Service().EnsureAsync(path);
            MakeImage(500, 500, "demo-horizons-test");

            var thumb = await Serve(Service().List(path)[0].Url);
            Assert.Equal(200, thumb.StatusCode);
            Assert.Equal("public, max-age=31536000, immutable", thumb.Headers.CacheControl.ToString());
            Assert.Equal("*", thumb.Headers.AccessControlAllowOrigin.ToString());   // exposition 3D (CORS) inchangée

            var original = await Serve(path);
            Assert.Equal(200, original.StatusCode);
            Assert.Equal(MediaCachePolicy.Immutable, original.Headers.CacheControl.ToString());

            var demo = await Serve("/media/artworks/demo-horizons-test.webp");
            Assert.Equal(200, demo.StatusCode);
            Assert.Equal("public, max-age=3600", demo.Headers.CacheControl.ToString());
        }

        // ---------- Champs de l'API ----------

        private static Artwork Art(int id, string? image) => new()
        {
            Id = id, CollectionId = 1, Slug = $"oeuvre-{id}", Title = $"Œuvre {id}", Price = 89m, IsPublished = true,
            ImagePath = image, ImageWidth = 2000, ImageHeight = 1500,
        };

        private static Mock<IMapper> Mapper()
        {
            var m = new Mock<IMapper>();
            m.Setup(x => x.Map<ArtworkViewModel>(It.IsAny<object>())).Returns((object s) =>
            {
                var a = (Artwork)s;
                return new ArtworkViewModel { Id = a.Id, Slug = a.Slug, ImagePath = a.ImagePath, ImageWidth = a.ImageWidth, ImageHeight = a.ImageHeight };
            });
            return m;
        }

        private static ArtworkViewModelBuilder Builder(Mock<IArtworkService> artworks, IArtworkThumbnails? thumbs, Mock<IFileStorageService>? storage = null)
        {
            var calc = new Mock<IOfferCalculator>();
            calc.Setup(c => c.LoadAsync()).ReturnsAsync(new OfferContext(new List<Mimiarte.Domain.Pricing.PrintCost>(), new Mimiarte.Domain.Pricing.PricingSettings(), _ => true));
            return new ArtworkViewModelBuilder(Mapper().Object, artworks.Object, new Mock<ICollectionService>().Object,
                (storage ?? new Mock<IFileStorageService>()).Object, new Mock<IPrintFileStorage>().Object, new Mock<IPrintFileLinkService>().Object,
                calc.Object, NullLogger<ArtworkViewModelBuilder>.Instance, thumbs);
        }

        [Fact]
        public async Task Api_liste_porte_les_vignettes_et_garde_image_path_inchange()
        {
            var withThumbs = MakeImage(1600, 1200);
            await Service().EnsureAsync(withThumbs);
            var without = MakeImage(1600, 1200);   // œuvre publiée avant : pas encore de vignettes

            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworksAsync(null, false)).ReturnsAsync(new List<Artwork> { Art(1, withThumbs), Art(2, without), Art(3, null) });
            var list = (await Builder(artworks, Service()).GetArtworksAsync(null, false)).ToList();

            Assert.Equal(withThumbs, list[0].ImagePath);
            Assert.Equal(new[] { 400, 800, 1200 }, list[0].ImageThumbnails.Select(t => t.Width));
            Assert.Equal(without, list[1].ImagePath);
            Assert.Empty(list[1].ImageThumbnails);   // repli : le front garde imagePath
            Assert.Empty(list[2].ImageThumbnails);
        }

        [Fact]
        public async Task Api_sans_service_de_vignettes_liste_vide_comme_avant()
        {
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworkBySlugAsync("oeuvre-1")).ReturnsAsync(Art(1, "/media/artworks/x.webp"));
            var view = await Builder(artworks, null).GetArtworkBySlugAsync("oeuvre-1", false);
            Assert.Equal("/media/artworks/x.webp", view!.ImagePath);
            Assert.Empty(view.ImageThumbnails);
        }

        [Fact]
        public async Task Envoi_d_une_image_cree_ses_vignettes_et_retire_celles_de_l_ancienne()
        {
            var old = MakeImage(1000, 800);
            await Service().EnsureAsync(old);
            var fresh = MakeImage(1400, 1050);

            var storage = new Mock<IFileStorageService>();
            storage.Setup(s => s.SaveImageAsync(It.IsAny<IFormFile>(), "artworks")).ReturnsAsync(fresh);
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworkByIdAsync(1)).ReturnsAsync(Art(1, old));
            artworks.Setup(a => a.SetArtworkImageAsync(1, fresh, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>()))
                .ReturnsAsync(Art(1, fresh));

            var result = await Builder(artworks, Service(), storage).UpdateImageAsync(1, new ArtworkImageUploadRequest { File = new Mock<IFormFile>().Object });

            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.Equal(new[] { 400, 800, 1200 }, result.Value!.ImageThumbnails.Select(t => t.Width));
            Assert.Empty(Service().List(old));
            storage.Verify(s => s.DeleteImage(old), Times.Once);
        }

        [Fact]
        public async Task Echec_des_vignettes_n_empeche_pas_l_envoi()
        {
            var fresh = MakeImage(1400, 1050);
            var storage = new Mock<IFileStorageService>();
            storage.Setup(s => s.SaveImageAsync(It.IsAny<IFormFile>(), "artworks")).ReturnsAsync(fresh);
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworkByIdAsync(1)).ReturnsAsync(Art(1, null));
            artworks.Setup(a => a.SetArtworkImageAsync(1, fresh, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>()))
                .ReturnsAsync(Art(1, fresh));
            var broken = new Mock<IArtworkThumbnails>();
            broken.Setup(t => t.EnsureAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Image illisible."));
            broken.Setup(t => t.List(It.IsAny<string?>())).Returns(Array.Empty<ThumbnailViewModel>());

            var result = await Builder(artworks, broken.Object, storage).UpdateImageAsync(1, new ArtworkImageUploadRequest { File = new Mock<IFormFile>().Object });
            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.Equal(fresh, result.Value!.ImagePath);
            Assert.Empty(result.Value.ImageThumbnails);
        }

        // ---------- Rattrapage des œuvres déjà publiées ----------

        [Fact]
        public async Task Rattrapage_essai_n_ecrit_rien_puis_reel_idempotent()
        {
            var a = MakeImage(2000, 1500);
            var b = MakeImage(900, 1200);
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(s => s.GetArtworksAsync(null, true)).ReturnsAsync(new List<Artwork>
            {
                Art(1, a), new() { Id = 2, ImagePath = b, ImageWidth = 900, ImageHeight = 1200 }, Art(3, null), Art(4, "/media/artworks/absente.webp"),
            });
            var backfill = new ThumbnailBackfill(artworks.Object, Service(), NullLogger<ThumbnailBackfill>.Instance);

            var dry = await backfill.RunAsync(dryRun: true);
            Assert.True(dry.DryRun);
            Assert.False(Directory.Exists(ThumbDir));   // essai : aucun fichier
            Assert.Equal(3, dry.Artworks);

            var real = await backfill.RunAsync(dryRun: false);
            Assert.Equal(3 + 2, real.Created);          // 400/800/1200 pour a ; 400/800 pour b (900 px)
            Assert.Equal(1, real.Skipped);              // fichier absent : ignoré, pas d'erreur
            Assert.Empty(real.Errors);

            var again = await backfill.RunAsync(dryRun: false);
            Assert.Equal(0, again.Created);
            Assert.Equal(5, again.AlreadyThere);
        }
    }
}
