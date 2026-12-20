using AutoMapper;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Builders.impl;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Exhibitions;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Exhibitions;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Moq;

namespace Mimiarte.Api.Tests.Exhibitions
{
    /// <summary>Dépôt en mémoire (pas de base) : même contrat que ExhibitionRepository, sans les index de la base.</summary>
    public sealed class InMemoryExhibitionRepository : IExhibitionRepository
    {
        public readonly List<ExhibitionRecord> Rows = new();
        public readonly Dictionary<int, CollectionExhibitionSettingsRecord> Settings = new();
        private int _next = 1;

        public Task<IReadOnlyList<ExhibitionRecord>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ExhibitionRecord>>(Rows.Select(r => r.Clone()).ToList());
        public Task<ExhibitionRecord?> GetByIdAsync(int id, CancellationToken ct = default)
            => Task.FromResult(Rows.FirstOrDefault(r => r.Id == id)?.Clone());
        public Task<ExhibitionRecord?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(Rows.FirstOrDefault(r => r.Code == code)?.Clone());

        public Task<ExhibitionRecord> AddAsync(ExhibitionRecord record, CancellationToken ct = default)
        {
            var copy = record.Clone();
            copy.Id = _next++;
            Rows.Add(copy);
            return Task.FromResult(copy.Clone());
        }

        public Task<bool> DeleteAsync(int id, CancellationToken ct = default)
        {
            var removed = Rows.RemoveAll(r => r.Id == id) > 0;
            // Comme la clé étrangère SET NULL de la base : les collections qui l'avaient choisie repassent en automatique.
            foreach (var s in Settings.Values.Where(s => s.ExhibitionId == id)) s.ExhibitionId = null;
            return Task.FromResult(removed);
        }

        public Task<ExhibitionRecord?> UpdateAsync(ExhibitionRecord record, CancellationToken ct = default)
        {
            var i = Rows.FindIndex(r => r.Id == record.Id);
            if (i < 0) return Task.FromResult<ExhibitionRecord?>(null);
            Rows[i] = record.Clone();
            return Task.FromResult<ExhibitionRecord?>(record.Clone());
        }

        public Task<CollectionExhibitionSettingsRecord?> GetCollectionSettingsAsync(int collectionId, CancellationToken ct = default)
            => Task.FromResult(Settings.TryGetValue(collectionId, out var s) ? s : null);
        public Task<IReadOnlyList<CollectionExhibitionSettingsRecord>> GetAllCollectionSettingsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CollectionExhibitionSettingsRecord>>(Settings.Values.ToList());
        public Task<CollectionExhibitionSettingsRecord> SaveCollectionSettingsAsync(int collectionId, string settingsJson, CancellationToken ct = default)
        {
            var s = new CollectionExhibitionSettingsRecord { CollectionId = collectionId, SettingsJson = settingsJson, UpdatedAt = DateTime.UtcNow,
                ExhibitionId = Settings.TryGetValue(collectionId, out var old) ? old.ExhibitionId : null };
            Settings[collectionId] = s;
            return Task.FromResult(s);
        }
        public Task<CollectionExhibitionSettingsRecord> SaveCollectionExhibitionAsync(int collectionId, int? exhibitionId, CancellationToken ct = default)
        {
            var s = new CollectionExhibitionSettingsRecord { CollectionId = collectionId, ExhibitionId = exhibitionId, UpdatedAt = DateTime.UtcNow,
                SettingsJson = Settings.TryGetValue(collectionId, out var old) ? old.SettingsJson : "{}" };
            Settings[collectionId] = s;
            return Task.FromResult(s);
        }
    }

    /// <summary>
    /// Banc des expositions : VRAI ExhibitionService + VRAI ArtworkViewModelBuilder (donc vrai FromPrice par OfferContext),
    /// catalogue en mémoire (Moq). Collections : Horizons (3 publiées + 1 brouillon), Alluvions (1 publiée), Vide (0).
    /// </summary>
    public sealed class ExhibitionTestKit
    {
        public const int Horizons = 7, Alluvions = 8, Vide = 9;

        public static readonly string DefaultJson = ExhibitionDefaultSeeder.ReadEmbeddedJson();

        public InMemoryExhibitionRepository Repo { get; } = new();
        public List<Artwork> Artworks { get; } = new()
        {
            Art(101, Horizons, "aube", 4000, 3000, 139m, true, 1),
            Art(102, Horizons, "brouillon-secret", 4000, 3000, 139m, false, 2),
            Art(103, Horizons, "midi", 3000, 2000, 89m, true, 3),
            Art(104, Horizons, "crepuscule", 3000, 2000, 89m, true, 4),
            Art(201, Alluvions, "laisse-de-crue", 3000, 2000, 89m, true, 1),
        };
        public Mock<IArtworkService> ArtworkService { get; } = new();
        /// <summary>Collections renvoyées par le service mocké (mêmes objets : changer IsPublished agit sur le résolveur).</summary>
        public List<Collection> Collections { get; } = new();
        public ExhibitionService Service { get; }

        private static readonly List<PrintCost> Costs = new()
        {
            Cost("papier", "40x30", true, 2500), Cost("toile", "40x30", false, 1800), Cost("toile", "40x30", true, 2600),
            Cost("papier", "30x20", true, 1800), Cost("toile", "30x20", false, 1400), Cost("toile", "30x20", true, 2000),
        };

        public static OfferContext Offers() => new(Costs, new PricingSettings(), _ => true);

        public ExhibitionTestKit()
        {
            var collections = new Mock<ICollectionService>();
            var list = Collections;
            list.AddRange(new List<Collection>
            {
                new() { Id = Horizons, Slug = "horizons", Name = "Horizons", SortOrder = 1 },
                new() { Id = Alluvions, Slug = "alluvions", Name = "Alluvions", SortOrder = 2 },
                new() { Id = Vide, Slug = "vide", Name = "Vide", SortOrder = 3 },
            });
            collections.Setup(c => c.GetCollectionsAsync()).ReturnsAsync(list);
            collections.Setup(c => c.GetCollectionByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => list.FirstOrDefault(c => c.Id == id));

            // Comme ArtworkRepository : filtre collection + publiées si includeDrafts = false, ordre du catalogue.
            ArtworkService.Setup(a => a.GetArtworksAsync(It.IsAny<int?>(), It.IsAny<bool>()))
                .ReturnsAsync((int? cid, bool drafts) => Artworks
                    .Where(a => (cid == null || a.CollectionId == cid) && (drafts || a.IsPublished))
                    .OrderBy(a => a.CollectionId).ThenBy(a => a.SortOrder).ToList());

            var calc = new Mock<IOfferCalculator>();
            calc.Setup(c => c.LoadAsync()).ReturnsAsync(Offers());
            var builder = new ArtworkViewModelBuilder(Mapper().Object, ArtworkService.Object, collections.Object,
                new Mock<IFileStorageService>().Object, new Mock<IPrintFileStorage>().Object,
                new Mock<IPrintFileLinkService>().Object, calc.Object, NullLogger<ArtworkViewModelBuilder>.Instance);

            Service = new ExhibitionService(Repo, collections.Object, ArtworkService.Object, builder, NullLogger<ExhibitionService>.Instance);
        }

        public async Task<int> ImportDefaultAsync()
        {
            var r = await Service.ImportAsync(DefaultJson, "test");
            Assert.True(r.Ok, r.Message);
            return r.Value!.Exhibition.Id;
        }

        public async Task<int> ImportDedicatedAsync(string code, int collectionId)
        {
            var json = $"{{\"exhibitionId\":\"{code}\",\"title\":{{\"fr\":\"{code}\"}},\"version\":\"1\",\"coordinateSystem\":{{\"unit\":\"m\"}},\"collectionId\":{{\"siteCollectionId\":{collectionId}}}}}";
            var r = await Service.ImportAsync(json, "test");
            Assert.True(r.Ok, r.Message);
            return r.Value!.Exhibition.Id;
        }

        private static Artwork Art(int id, int collection, string slug, int w, int h, decimal price, bool published, int order) => new()
        {
            Id = id, CollectionId = collection, Slug = slug, Title = slug, Price = price, IsPublished = published, SortOrder = order,
            ImagePath = $"/m/{slug}.jpg", ImageWidth = w, ImageHeight = h, PrintWidth = w * 2, PrintHeight = h * 2,
        };

        private static PrintCost Cost(string support, string size, bool framed, int cents)
            => new() { Provider = "test", Support = support, Size = size, Framed = framed, CostCents = cents, ShippingCents = 500 };

        private static Mock<IMapper> Mapper()
        {
            var mapper = new Mock<IMapper>();
            mapper.Setup(m => m.Map<ArtworkViewModel>(It.IsAny<object>()))
                .Returns((object o) =>
                {
                    var a = (Artwork)o;
                    return new ArtworkViewModel
                    {
                        Id = a.Id, CollectionId = a.CollectionId, Slug = a.Slug, Price = a.Price, IsPublished = a.IsPublished,
                        ImageWidth = a.ImageWidth, ImageHeight = a.ImageHeight, PrintWidth = a.PrintWidth, PrintHeight = a.PrintHeight,
                    };
                });
            return mapper;
        }
    }
}
