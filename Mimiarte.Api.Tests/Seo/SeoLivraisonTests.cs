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
using Mimiarte.I18n;
using Moq;
using Xunit;

namespace Mimiarte.Api.Tests.Seo
{
    /// <summary>
    /// B011 (24/12/2026) : la page publique /livraison (frais et délais par pays) était servie aux robots en 404
    /// « Page introuvable », noindex, dans toutes les langues. Elle doit être servie en 200, indexée, avec son titre et sa
    /// description traduits (Shared/Locales), son lien canonique et ses 7 alternates, et figurer au plan du site.
    /// Une adresse inconnue reste en 404. Aucune base : le catalogue est posé dans le cache que SeoCatalog lit en premier.
    /// </summary>
    public class SeoLivraisonTests
    {
        public static IEnumerable<object[]> Langues() => SeoPages.All.Select(l => new object[] { l });

        [Theory]
        [MemberData(nameof(Langues))]
        public async Task Livraison_est_servie_en_200_et_indexee_dans_chaque_langue(string lang)
        {
            var pages = Build();
            var page = await pages.BuildAsync(lang, "/livraison", CancellationToken.None);

            Assert.Equal(200, page.Status);
            Assert.True(page.Index);
            Assert.Equal($"{Texts.T(lang, "Livraison internationale")} · Mimiarte", page.Title);
            Assert.Equal(SeoPages.DeliveryDescription(lang), page.Description);
            Assert.DoesNotContain("introuvable", page.Title, StringComparison.OrdinalIgnoreCase);
            if (lang != "fr")
            {
                // Clés présentes dans chaque dictionnaire : jamais le français en repli.
                Assert.NotEqual("Livraison internationale · Mimiarte", page.Title);
                Assert.NotEqual(SeoPages.DeliveryDescription("fr"), page.Description);
            }

            var head = pages.Head(page, lang, "/livraison");
            Assert.DoesNotContain("noindex", head);
            Assert.Contains($"<link rel=\"canonical\" href=\"https://site.test{SeoPages.Localize("/livraison", lang)}\" data-seo>", head);
            foreach (var l in SeoPages.All)
                Assert.Contains($"href=\"https://site.test{SeoPages.Localize("/livraison", l)}\" data-seo>", head);
            Assert.Contains("<h1>", SeoPages.BodySnapshot(page));
        }

        [Fact]
        public async Task En_anglais_titre_et_description_traduits()
        {
            var pages = Build();
            var page = await pages.BuildAsync("en", "/livraison", CancellationToken.None);
            Assert.Equal("International delivery · Mimiarte", page.Title);
            Assert.Equal("Mimiarte delivery costs and times by country: free within the European Union; outside the EU, any customs duties are payable by the recipient.",
                page.Description);
            var head = pages.Head(page, "en", "/livraison");
            Assert.Contains("<title data-seo>International delivery &#183; Mimiarte</title>", head);
            Assert.Contains("<link rel=\"canonical\" href=\"https://site.test/en/livraison\" data-seo>", head);
        }

        [Fact]
        public async Task En_francais_titre_et_description_de_la_cle()
        {
            var page = await Build().BuildAsync("fr", "/livraison", CancellationToken.None);
            Assert.Equal("Livraison internationale · Mimiarte", page.Title);
            Assert.Equal("Frais et délais de livraison de Mimiarte par pays : offerte dans l’Union européenne ; hors UE, droits de douane éventuels à la charge du destinataire.",
                page.Description);
        }

        [Theory]
        [InlineData("fr", "/zzz-inexistant")]
        [InlineData("en", "/zzz-inexistant")]
        [InlineData("fr", "/livraison/zzz")]
        public async Task Adresse_inconnue_reste_en_404_noindex(string lang, string path)
        {
            var pages = Build();
            var page = await pages.BuildAsync(lang, path, CancellationToken.None);
            Assert.Equal(404, page.Status);
            Assert.False(page.Index);
            Assert.Equal($"{Texts.T(lang, "Page introuvable")} · Mimiarte", page.Title);
            Assert.Contains("noindex", pages.Head(page, lang, path));
        }

        [Fact]
        public async Task Livraison_figure_au_plan_du_site_dans_les_7_langues()
        {
            var (pages, catalog, urls) = BuildAll();
            var c = await catalog.GetAsync("fr", CancellationToken.None);
            var xml = XDocument.Parse(SeoEndpoints.SitemapXml(c, await catalog.SignalsAsync(CancellationToken.None), pages, urls));
            XNamespace sm = "http://www.sitemaps.org/schemas/sitemap/0.9";
            var locs = xml.Root!.Elements(sm + "url").Select(u => u.Element(sm + "loc")!.Value).ToList();
            foreach (var l in SeoPages.All)
                Assert.Contains($"https://site.test{SeoPages.Localize("/livraison", l)}", locs);
        }

        // ------------------------------------------------------------------ montage (même méthode que SeoSansFineArtTests)

        private static SeoPages Build() => BuildAll().Pages;

        private static (SeoPages Pages, SeoCatalog Catalog, SiteUrls Urls) BuildAll()
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var collection = new CollectionViewModel { Id = 1, Slug = "horizons", Name = "Horizons" };
            var artworks = new List<ArtworkViewModel>
            {
                new() { Id = 10, CollectionId = 1, CollectionSlug = "horizons", CollectionName = "Horizons", Slug = "oeuvre",
                    Title = "Œuvre", IsPublished = true, FromPrice = 69m, ImagePath = "/media/a.jpg", ImageWidth = 800,
                    ImageHeight = 600, PublishedAt = new DateTime(2026, 12, 1) },
            };
            foreach (var lang in SeoPages.All)
                cache.Set($"seo:catalog:{lang}", new SeoCatalog.Snapshot(artworks, new[] { collection }));
            foreach (var a in artworks)
                cache.Set($"seo:reviews:{a.Id}", new PublicReviewPage(Array.Empty<Review>(), 0, ReviewSummary.Empty));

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
    }
}
