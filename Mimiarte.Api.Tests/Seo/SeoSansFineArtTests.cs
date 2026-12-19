using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.Seo;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Reviews;
using Moq;

namespace Mimiarte.Api.Tests.Seo
{
    /// <summary>
    /// Rendu serveur SEO sans « fine art » (signalement d'Adam du 18/12/2026, oui de Min's du 18/12 : « papier fine art »
    /// à corriger dans toutes les langues). L'anglais disait « fine art prints and framed wall art » (accueil, /collections)
    /// et "category":"Fine art prints and wall art" (JSON-LD Product). Ce test produit l'instantané SEO complet (head :
    /// titre, description, Open Graph, JSON-LD ; corps lisible sans JavaScript) des pages publiques dans les 7 langues et
    /// échoue si « fine art » revient (casse indifférente, avec ou sans tiret). Aucune base : le catalogue est posé dans
    /// le cache mémoire que SeoCatalog lit en premier.
    /// </summary>
    public class SeoSansFineArtTests
    {
        private static readonly Regex FineArt = new(@"fine[\s\-‐‑]?art", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Accueil, index des collections, fiche œuvre (avec et sans description : la seconde prend le texte par défaut),
        // et les autres pages publiques qui reprennent les mêmes formules.
        public static readonly string[] Pages =
        {
            "/", "/collections", "/artworks/oeuvre-decrite", "/artworks/oeuvre-sans-description",
            "/collections/horizons", "/expositions", "/expositions/horizons", "/new", "/best-sellers", "/coups-de-coeur",
        };

        public static IEnumerable<object[]> Cas()
            => SeoPages.All.SelectMany(lang => Pages.Select(page => new object[] { lang, page }));

        [Theory]
        [MemberData(nameof(Cas))]
        public async Task Le_rendu_SEO_ne_contient_jamais_fine_art(string lang, string page)
        {
            var html = await RenderAsync(lang, page);

            var m = FineArt.Match(html);
            Assert.False(m.Success, $"« {m.Value} » dans le rendu SEO de {SeoPages.Localize(page, lang)} : …{Around(html, m.Index)}…");
        }

        [Theory]
        [MemberData(nameof(Langues))]
        public async Task La_categorie_du_JSON_LD_Product_est_sans_fine_art(string lang)
        {
            var pages = Build();
            var page = await pages.BuildAsync(lang, "/artworks/oeuvre-sans-description", CancellationToken.None);

            var product = Assert.IsType<Dictionary<string, object?>>(page.JsonLd[0]);
            Assert.Equal("Product", product["@type"]);
            var category = Assert.IsType<string>(product["category"]);
            Assert.DoesNotMatch(FineArt, category);
            if (lang == "en") Assert.Equal("Art prints and wall art", category);
            if (lang == "fr") Assert.Equal("Tirages d’art et tableaux", category);   // français inchangé
        }

        [Fact]
        public async Task Accueil_et_collections_en_anglais_disent_art_prints()
        {
            var home = await RenderAsync("en", "/");
            Assert.Contains("<title data-seo>Mimiarte — Online art gallery: art prints and framed wall art</title>", home);
            Assert.Contains("Mimiarte, online art gallery: art prints and framed wall art, printed and framed to order", home);

            var collections = await RenderAsync("en", "/collections");
            Assert.Contains("All the collections of the Mimiarte gallery: art prints and framed wall art,", collections);
        }

        public static IEnumerable<object[]> Langues() => SeoPages.All.Select(l => new object[] { l });

        // ------------------------------------------------------------------ montage

        private static async Task<string> RenderAsync(string lang, string page)
        {
            var pages = Build();
            var built = await pages.BuildAsync(lang, page, CancellationToken.None);
            Assert.Equal(200, built.Status);
            return pages.Head(built, lang, page) + SeoPages.BodySnapshot(built);
        }

        private static SeoPages Build()
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var collection = new CollectionViewModel { Id = 1, Slug = "horizons", Name = "Horizons" };   // sans description : texte par défaut
            var artworks = new List<ArtworkViewModel>
            {
                new() { Id = 10, CollectionId = 1, CollectionSlug = "horizons", CollectionName = "Horizons", Slug = "oeuvre-decrite",
                    Title = "Œuvre décrite", Description = "Une plaine sous la brume.", IsPublished = true, FromPrice = 69m,
                    ImagePath = "/media/a.jpg", ImageWidth = 800, ImageHeight = 600, PublishedAt = new DateTime(2026, 12, 1) },
                new() { Id = 11, CollectionId = 1, CollectionSlug = "horizons", CollectionName = "Horizons", Slug = "oeuvre-sans-description",
                    Title = "Œuvre sans description", IsPublished = true, FromPrice = 89m, IsFeatured = true },
            };
            foreach (var lang in SeoPages.All)
                cache.Set($"seo:catalog:{lang}", new SeoCatalog.Snapshot(artworks, new[] { collection }));
            foreach (var a in artworks)
                cache.Set($"seo:reviews:{a.Id}", new PublicReviewPage(Array.Empty<Review>(), 0, ReviewSummary.Empty));

            // Les dépendances de lecture ne sont jamais appelées : tout est déjà dans le cache.
            var catalog = new SeoCatalog(null!, null!, null!, null!, cache);
            return new SeoPages(catalog, Urls());
        }

        private static SiteUrls Urls()
        {
            var monitor = new Mock<IOptionsMonitor<OrderOptions>>();
            monitor.SetupGet(o => o.CurrentValue).Returns(new OrderOptions { SiteUrl = "https://site.test" });
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PrintFiles:PublicBaseUrl"] = "https://api.test" })
                .Build();
            return new SiteUrls(config, env.Object, monitor.Object);
        }

        private static string Around(string text, int index)
        {
            var start = Math.Max(0, index - 60);
            return text.Substring(start, Math.Min(140, text.Length - start));
        }
    }
}
