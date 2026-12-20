using System.Xml.Linq;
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
using Xunit;

namespace Mimiarte.Api.Tests.Seo
{
    /// <summary>
    /// Référencement (demande de l'utilisateur, 20/12/2026) : seules les pages qui ont du contenu sont indexées et listées
    /// dans le plan du site (collection sans œuvre, exposition indisponible, best-sellers sans vente → « noindex ») ;
    /// plan du site avec images (Google Images) et dates ; nouveautés = 60 derniers jours ; livraison offerte en France.
    /// </summary>
    public class SeoIndexationTests
    {
        private static readonly XNamespace Sm = "http://www.sitemaps.org/schemas/sitemap/0.9";
        private static readonly XNamespace Img = "http://www.google.com/schemas/sitemap-image/1.1";

        private static (SeoPages Pages, SeoCatalog Catalog, SiteUrls Urls) Build(bool? hasSales, string[]? exhibitionSlugs)
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var horizons = new CollectionViewModel { Id = 1, Slug = "horizons", Name = "Horizons", CoverImagePath = "/media/c.jpg" };
            var vide = new CollectionViewModel { Id = 2, Slug = "vide", Name = "Vide" };
            var artworks = new List<ArtworkViewModel>
            {
                new() { Id = 10, CollectionId = 1, CollectionSlug = "horizons", CollectionName = "Horizons", Slug = "recente", Title = "Récente",
                    IsPublished = true, FromPrice = 59m, ImagePath = "/media/a.jpg", PublishedAt = DateTime.UtcNow.AddDays(-3) },
                new() { Id = 11, CollectionId = 1, CollectionSlug = "horizons", CollectionName = "Horizons", Slug = "ancienne", Title = "Ancienne",
                    IsPublished = true, FromPrice = 89m, ImagePath = "/media/b.jpg", PublishedAt = DateTime.UtcNow.AddDays(-120) },
            };
            foreach (var lang in SeoPages.All)
                cache.Set($"seo:catalog:{lang}", new SeoCatalog.Snapshot(artworks, new[] { horizons, vide }));
            foreach (var a in artworks)
                cache.Set($"seo:reviews:{a.Id}", new PublicReviewPage(Array.Empty<Review>(), 0, ReviewSummary.Empty));
            cache.Set("seo:signals", new SeoCatalog.Signals(hasSales,
                exhibitionSlugs == null ? null : new HashSet<string>(exhibitionSlugs, StringComparer.OrdinalIgnoreCase)));
            var catalog = new SeoCatalog(null!, null!, null!, null!, cache);
            var urls = Urls();
            return (new SeoPages(catalog, urls), catalog, urls);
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

        private static async Task<SeoPages.Page> PageAsync(SeoPages pages, string path) => await pages.BuildAsync("fr", path, CancellationToken.None);

        [Fact]
        public async Task Best_sellers_sans_vente_n_est_pas_indexee_avec_ventes_oui()
        {
            Assert.False((await PageAsync(Build(false, null).Pages, "/best-sellers")).Index);
            Assert.True((await PageAsync(Build(true, null).Pages, "/best-sellers")).Index);
            Assert.True((await PageAsync(Build(null, null).Pages, "/best-sellers")).Index);   // inconnu : comme avant
        }

        [Fact]
        public async Task Collection_sans_oeuvre_et_exposition_indisponible_ne_sont_pas_indexees()
        {
            var (pages, _, _) = Build(true, new[] { "horizons" });
            Assert.True((await PageAsync(pages, "/collections/horizons")).Index);
            Assert.False((await PageAsync(pages, "/collections/vide")).Index);
            Assert.True((await PageAsync(pages, "/expositions/horizons")).Index);

            var (sansExpo, _, _) = Build(true, Array.Empty<string>());
            Assert.False((await PageAsync(sansExpo, "/expositions/horizons")).Index);
            Assert.True((await PageAsync(sansExpo, "/collections/horizons")).Index);
        }

        [Fact]
        public async Task Nouveautes_seulement_les_60_derniers_jours()
        {
            var page = await PageAsync(Build(true, null).Pages, "/new");
            Assert.Contains("/artworks/recente", page.Body);      // corps HTML encodé : on vérifie les liens
            Assert.DoesNotContain("/artworks/ancienne", page.Body);
        }

        [Fact]
        public async Task Fiche_oeuvre_livraison_offerte_en_France_dans_les_donnees_structurees()
        {
            var page = await PageAsync(Build(true, null).Pages, "/artworks/recente");
            var product = Assert.IsType<Dictionary<string, object?>>(page.JsonLd[0]);
            var offers = Assert.IsType<Dictionary<string, object?>>(product["offers"]);
            var shipping = Assert.IsType<Dictionary<string, object?>>(offers["shippingDetails"]);
            var rate = Assert.IsType<Dictionary<string, object?>>(shipping["shippingRate"]);
            Assert.Equal("0", rate["value"]);
            Assert.Equal("FR", Assert.IsType<Dictionary<string, object?>>(shipping["shippingDestination"])["addressCountry"]);
        }

        [Fact]
        public async Task Plan_du_site_images_dates_et_seulement_les_pages_indexables()
        {
            var (pages, catalog, urls) = Build(false, Array.Empty<string>());
            var c = await catalog.GetAsync("fr", CancellationToken.None);
            var xml = XDocument.Parse(SeoEndpoints.SitemapXml(c, await catalog.SignalsAsync(CancellationToken.None), pages, urls));
            var prefixed = new System.Text.RegularExpressions.Regex(@"^https://site\.test/(en|de|es|it|ar|zh)(/|$)");
            var urlsFr = xml.Root!.Elements(Sm + "url").Where(u => !prefixed.IsMatch(u.Element(Sm + "loc")!.Value)).ToList();
            var locs = urlsFr.Select(u => u.Element(Sm + "loc")!.Value).ToList();

            Assert.Contains("https://site.test/collections/horizons", locs);
            Assert.DoesNotContain("https://site.test/collections/vide", locs);       // aucune œuvre
            Assert.DoesNotContain("https://site.test/expositions/horizons", locs);   // exposition indisponible
            Assert.DoesNotContain("https://site.test/best-sellers", locs);           // aucune vente
            Assert.Contains("https://site.test/coups-de-coeur", locs);

            // Images : l'œuvre sur sa fiche ; la couverture et les œuvres sur la collection.
            var artwork = urlsFr.Single(u => u.Element(Sm + "loc")!.Value == "https://site.test/artworks/recente");
            Assert.Equal(new[] { "https://api.test/media/a.jpg" }, artwork.Elements(Img + "image").Select(i => i.Element(Img + "loc")!.Value));
            Assert.NotNull(artwork.Element(Sm + "lastmod"));
            var collection = urlsFr.Single(u => u.Element(Sm + "loc")!.Value == "https://site.test/collections/horizons");
            Assert.Equal(3, collection.Elements(Img + "image").Count());
            Assert.NotNull(collection.Element(Sm + "lastmod"));
            // 7 langues pour chaque page.
            Assert.Equal(7, xml.Root!.Elements(Sm + "url").Count(u => u.Element(Sm + "loc")!.Value.EndsWith("/artworks/recente")));
        }
    }
}
