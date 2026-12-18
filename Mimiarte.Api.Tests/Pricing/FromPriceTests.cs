using AutoMapper;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Builders.impl;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;
using Moq;

namespace Mimiarte.Api.Tests.Pricing
{
    /// <summary>
    /// « À partir de » = plus petit prix réellement proposé par l'offre (signalement d'Adam du 18/12/2026) :
    /// Confluence affichait 139 € (prix de base, papier encadré) alors que la toile 30 × 40 sans cadre est à 109 € ;
    /// Laisse de crue et la collection Alluvions affichaient 89 € alors que la toile 30 × 20 sans cadre est à 69 €.
    /// Données d'exemple : réglages par défaut (repères 89 € papier / 69 € toile), coûts fictifs modestes.
    /// </summary>
    public class FromPriceTests
    {
        private const int AlluvionsId = 3;

        private static PrintCost Cost(string support, string size, bool framed, int cents)
            => new() { Provider = "test", Support = support, Size = size, Framed = framed, CostCents = cents, ShippingCents = 500 };

        private static readonly List<PrintCost> Costs = new()
        {
            Cost("papier", "40x30", true, 2500), Cost("toile", "40x30", false, 1800), Cost("toile", "40x30", true, 2600),
            Cost("papier", "30x20", true, 1800), Cost("toile", "30x20", false, 1400), Cost("toile", "30x20", true, 2000),
        };

        private static OfferContext Context() => new(Costs, new PricingSettings(), _ => true);

        // Confluence : 4:3, prix de base 139 € ; Laisse de crue : 3:2, prix de base 89 € (collection Alluvions).
        private static Artwork Confluence() => new()
        {
            Id = 1, CollectionId = 1, Slug = "confluence", Title = "Confluence", Price = 139m, IsPublished = true,
            ImagePath = "/m/confluence.jpg", ImageWidth = 4000, ImageHeight = 3000,
        };

        private static Artwork LaisseDeCrue() => new()
        {
            Id = 2, CollectionId = AlluvionsId, Slug = "laisse-de-crue", Title = "Laisse de crue", Price = 89m, IsPublished = true,
            ImagePath = "/m/laisse.jpg", ImageWidth = 3000, ImageHeight = 2000,
        };

        private static Artwork AutreAlluvions() => new()
        {
            Id = 3, CollectionId = AlluvionsId, Slug = "delta", Title = "Delta", Price = 139m, IsPublished = true,
            ImagePath = "/m/delta.jpg", ImageWidth = 4000, ImageHeight = 3000,
        };

        [Fact]
        public void Confluence_a_partir_de_109_et_non_139()
        {
            var offer = Context().Build(Confluence());
            Assert.Equal(139m, offer.Reference!.Price);                       // prix de base inchangé
            Assert.Equal(109m, Context().FromPrice(Confluence()));
            Assert.Contains(offer.Prices, p => p.Support == "toile" && p.Size == "40x30" && p.Frame == "aucun" && p.Price == 109m);
        }

        [Fact]
        public void Laisse_de_crue_a_partir_de_69_et_non_89()
        {
            Assert.Equal(89m, Context().Build(LaisseDeCrue()).Reference!.Price);
            Assert.Equal(69m, Context().FromPrice(LaisseDeCrue()));
        }

        [Fact]
        public void FromPrice_est_le_minimum_exact_de_l_offre()
        {
            var offer = Context().Build(Confluence());
            Assert.Equal(offer.Prices.Min(p => p.Price), offer.FromPrice);
        }

        [Fact]
        public void Collection_Alluvions_a_partir_de_69_minimum_de_ses_oeuvres()
            => Assert.Equal(69m, Context().MinFromPrice(new[] { AutreAlluvions(), LaisseDeCrue() }));

        [Fact]
        public void Oeuvre_non_publiee_ou_sans_prix_ou_sans_format_vendable_pas_de_a_partir_de()
        {
            var draft = LaisseDeCrue(); draft.IsPublished = false;
            var noPrice = LaisseDeCrue(); noPrice.Price = null;
            var square = LaisseDeCrue(); square.ImageWidth = 2000; square.ImageHeight = 2000;   // aucun format carré dans la grille
            Assert.Null(Context().FromPrice(draft));
            Assert.Null(Context().FromPrice(noPrice));
            Assert.Null(Context().FromPrice(square));
            Assert.Null(Context().MinFromPrice(new[] { draft, square }));
            Assert.Null(Context().MinFromPrice(Array.Empty<Artwork>()));
        }

        // ------------------------------------------------------------------ DTO publics (listes, fiche, collections)

        private static Mock<IMapper> Mapper()
        {
            var mapper = new Mock<IMapper>();
            mapper.Setup(m => m.Map<ArtworkViewModel>(It.IsAny<object>()))
                .Returns((object a) => new ArtworkViewModel { Id = ((Artwork)a).Id, Slug = ((Artwork)a).Slug, Price = ((Artwork)a).Price });
            mapper.Setup(m => m.Map<CollectionViewModel>(It.IsAny<object>()))
                .Returns((object c) => new CollectionViewModel { Id = ((Collection)c).Id, Slug = ((Collection)c).Slug });
            mapper.Setup(m => m.Map<IEnumerable<CollectionViewModel>>(It.IsAny<object>()))
                .Returns((object list) => ((IEnumerable<Collection>)list).Select(c => new CollectionViewModel { Id = c.Id, Slug = c.Slug }).ToList());
            return mapper;
        }

        private static Mock<IOfferCalculator> Calculator()
        {
            var calc = new Mock<IOfferCalculator>();
            calc.Setup(c => c.LoadAsync()).ReturnsAsync(Context());
            return calc;
        }

        private static Mock<IArtworkService> Artworks()
        {
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworksAsync(It.IsAny<int?>(), It.IsAny<bool>()))
                .ReturnsAsync(new List<Artwork> { Confluence(), LaisseDeCrue(), AutreAlluvions() });
            artworks.Setup(a => a.GetArtworkBySlugAsync("confluence")).ReturnsAsync(Confluence());
            return artworks;
        }

        private static ArtworkViewModelBuilder ArtworkBuilder(Mock<IOfferCalculator> calc) => new(Mapper().Object, Artworks().Object,
            new Mock<ICollectionService>().Object, new Mock<IFileStorageService>().Object, new Mock<IPrintFileStorage>().Object,
            new Mock<IPrintFileLinkService>().Object, calc.Object, NullLogger<ArtworkViewModelBuilder>.Instance);

        [Fact]
        public async Task Liste_des_oeuvres_porte_from_price_calcule_une_seule_fois_pour_toute_la_liste()
        {
            var calc = Calculator();
            var list = (await ArtworkBuilder(calc).GetArtworksAsync(null, false)).ToList();

            Assert.Equal(109m, list.Single(a => a.Slug == "confluence").FromPrice);
            Assert.Equal(69m, list.Single(a => a.Slug == "laisse-de-crue").FromPrice);
            Assert.Equal(139m, list.Single(a => a.Slug == "confluence").Price);   // prix de base gardé pour l'admin
            calc.Verify(c => c.LoadAsync(), Times.Once);                          // pas de N+1
        }

        [Fact]
        public async Task Fiche_oeuvre_porte_from_price()
            => Assert.Equal(109m, (await ArtworkBuilder(Calculator()).GetArtworkBySlugAsync("confluence", false))!.FromPrice);

        [Fact]
        public async Task Collections_portent_le_minimum_de_leurs_oeuvres_publiees()
        {
            var collections = new Mock<ICollectionService>();
            collections.Setup(c => c.GetCollectionsAsync()).ReturnsAsync(new List<Collection>
            {
                new() { Id = 1, Slug = "confluences" }, new() { Id = AlluvionsId, Slug = "alluvions" }, new() { Id = 9, Slug = "vide" },
            });
            var calc = Calculator();
            var builder = new CollectionViewModelBuilder(Mapper().Object, collections.Object, Artworks().Object,
                new Mock<IFileStorageService>().Object, calc.Object, NullLogger<CollectionViewModelBuilder>.Instance);

            var list = (await builder.GetCollectionsAsync()).ToList();

            Assert.Equal(109m, list.Single(c => c.Slug == "confluences").FromPrice);
            Assert.Equal(69m, list.Single(c => c.Slug == "alluvions").FromPrice);
            Assert.Null(list.Single(c => c.Slug == "vide").FromPrice);
            calc.Verify(c => c.LoadAsync(), Times.Once);
        }
    }
}
