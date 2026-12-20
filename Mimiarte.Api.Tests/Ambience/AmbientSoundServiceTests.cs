using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Ambience;
using Mimiarte.Domain.Ambience;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Moq;
using Xunit;

namespace Mimiarte.Api.Tests.Ambience
{
    /// <summary>
    /// Sons d'ambiance (Admin › Son d'ambiance, demande de l'utilisateur 20/12/2026) : import d'un VRAI fichier audio
    /// (reconnu à ses octets), sans doublon ; attribution à une collection ; sans son attribué, ambiance par défaut ;
    /// suppression = fichier effacé et collections revenues à l'ambiance par défaut.
    /// </summary>
    public class AmbientSoundServiceTests
    {
        private sealed class FakeRepo : IAmbientSoundRepository
        {
            public readonly List<AmbientSoundRecord> Rows = new();
            public readonly Dictionary<int, int> Assignments = new();
            private int _next = 1;

            public Task<IReadOnlyList<AmbientSoundRecord>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AmbientSoundRecord>>(Rows.ToList());
            public Task<AmbientSoundRecord?> GetByIdAsync(int id, CancellationToken ct = default) => Task.FromResult(Rows.FirstOrDefault(r => r.Id == id));
            public Task<AmbientSoundRecord?> GetBySha256Async(string sha256, CancellationToken ct = default) => Task.FromResult(Rows.FirstOrDefault(r => r.Sha256 == sha256));
            public Task<AmbientSoundRecord> AddAsync(AmbientSoundRecord record, CancellationToken ct = default)
            {
                record.Id = _next++;
                Rows.Add(record);
                return Task.FromResult(record);
            }
            public Task<AmbientSoundRecord?> RenameAsync(int id, string name, CancellationToken ct = default)
            {
                var r = Rows.FirstOrDefault(x => x.Id == id);
                if (r != null) r.Name = name;
                return Task.FromResult(r);
            }
            public Task<bool> DeleteAsync(int id, CancellationToken ct = default)
            {
                foreach (var k in Assignments.Where(a => a.Value == id).Select(a => a.Key).ToList()) Assignments.Remove(k);   // cascade
                return Task.FromResult(Rows.RemoveAll(r => r.Id == id) > 0);
            }
            public Task<IReadOnlyDictionary<int, int>> GetAssignmentsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<int, int>>(new Dictionary<int, int>(Assignments));
            public Task SetAssignmentAsync(int collectionId, int? soundId, CancellationToken ct = default)
            {
                if (soundId == null) Assignments.Remove(collectionId); else Assignments[collectionId] = soundId.Value;
                return Task.CompletedTask;
            }
            public Task<AmbientSoundRecord?> GetForCollectionAsync(int collectionId, CancellationToken ct = default)
                => Task.FromResult(Assignments.TryGetValue(collectionId, out var id) ? Rows.FirstOrDefault(r => r.Id == id) : null);
        }

        private static readonly byte[] Mp3 = new byte[] { (byte)'I', (byte)'D', (byte)'3', 4, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6 };
        private static readonly byte[] Ogg = new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0, 2, 0, 0, 0, 0, 0, 0, 9, 9 };

        private static (AmbientSoundService Service, FakeRepo Repo, Mock<IFileStorageService> Files) Build()
        {
            var repo = new FakeRepo();
            var collections = new Mock<ICollectionService>();
            var list = new List<Collection>
            {
                new() { Id = 7, Slug = "alluvions", Name = "Alluvions", SortOrder = 1, IsPublished = true },
                new() { Id = 8, Slug = "horizons", Name = "Horizons", SortOrder = 2, IsPublished = true },
                new() { Id = 9, Slug = "brouillon", Name = "Brouillon", SortOrder = 3, IsPublished = false },
            };
            collections.Setup(c => c.GetCollectionsAsync()).ReturnsAsync(list);
            collections.Setup(c => c.GetCollectionByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => list.FirstOrDefault(c => c.Id == id));
            var files = new Mock<IFileStorageService>();
            files.Setup(f => f.SavePublicFileAsync(It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((byte[] _, string folder, string name, CancellationToken _) => $"/media/{folder}/{name}");
            return (new AmbientSoundService(repo, collections.Object, NullLogger<AmbientSoundService>.Instance, files.Object), repo, files);
        }

        [Fact]
        public void Formats_reconnus_a_leurs_octets_pas_a_l_extension()
        {
            Assert.Equal(("mp3", "audio/mpeg"), AudioFormats.Detect(Mp3));
            Assert.Equal(("ogg", "audio/ogg"), AudioFormats.Detect(Ogg));
            Assert.Equal(("wav", "audio/wav"), AudioFormats.Detect("RIFF\0\0\0\0WAVEfmt "u8));
            Assert.Equal(("m4a", "audio/mp4"), AudioFormats.Detect("\0\0\0 ftypM4A \0\0"u8));
            Assert.Null(AudioFormats.Detect("<html><body>x</body>"u8));          // une page HTML renommée en .mp3
            Assert.Null(AudioFormats.Detect(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0, 0, 0, 0, 0, 0, 0, 0 }));
        }

        [Fact]
        public async Task Import_stocke_sous_le_sha256_et_ne_cree_pas_de_doublon()
        {
            var (service, repo, files) = Build();
            var r = await service.UploadAsync(Mp3, "  Pluie   sur le fleuve ", "test");
            Assert.Equal(201, r.Status);
            Assert.Equal("Pluie sur le fleuve", r.Value!.Name);
            Assert.StartsWith("/media/ambiances/", r.Value.Url);
            Assert.EndsWith(".mp3", r.Value.Url);
            Assert.Equal("audio/mpeg", r.Value.ContentType);

            var again = await service.UploadAsync(Mp3, "Autre nom", "test");
            Assert.Equal(200, again.Status);
            Assert.Equal(r.Value.Id, again.Value!.Id);
            Assert.Single(repo.Rows);
            files.Verify(f => f.SavePublicFileAsync(It.IsAny<byte[]>(), "ambiances", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Import_refuse_un_fichier_vide_trop_lourd_ou_qui_n_est_pas_un_son()
        {
            var (service, repo, _) = Build();
            Assert.Equal(400, (await service.UploadAsync(Array.Empty<byte>(), "x", "test")).Status);
            Assert.Equal(400, (await service.UploadAsync("<html><body>x</body>"u8.ToArray(), "x", "test")).Status);
            var big = new byte[AudioFormats.MaxBytes + 1];
            Mp3.CopyTo(big, 0);
            Assert.Equal(400, (await service.UploadAsync(big, "x", "test")).Status);
            Assert.Empty(repo.Rows);
        }

        [Fact]
        public async Task Attribution_par_collection_et_ambiance_par_defaut_sans_son()
        {
            var (service, _, _) = Build();
            var sound = (await service.UploadAsync(Ogg, "Vent dans les roseaux", "test")).Value!;

            Assert.Null(await service.ForCollectionAsync("alluvions"));                 // rien d'attribué : ambiance par défaut
            Assert.True((await service.AssignAsync(7, sound.Id, "test")).Ok);
            var pub = await service.ForCollectionAsync("alluvions");
            Assert.Equal(sound.Url, pub!.Url);
            Assert.Null(await service.ForCollectionAsync("horizons"));

            var admin = await service.GetAdminAsync();
            Assert.Equal(new[] { 7 }, admin.Sounds.Single().CollectionIds);
            Assert.Equal(sound.Id, admin.Collections.Single(c => c.CollectionId == 7).SoundId);

            Assert.True((await service.AssignAsync(7, null, "test")).Ok);                // retour à l'ambiance par défaut
            Assert.Null(await service.ForCollectionAsync("alluvions"));

            Assert.Equal(404, (await service.AssignAsync(999, sound.Id, "test")).Status);
            Assert.Equal(404, (await service.AssignAsync(7, 999, "test")).Status);
        }

        [Fact]
        public async Task Collection_non_publiee_jamais_de_son_public()
        {
            var (service, _, _) = Build();
            var sound = (await service.UploadAsync(Ogg, "x", "test")).Value!;
            await service.AssignAsync(9, sound.Id, "test");
            Assert.Null(await service.ForCollectionAsync("brouillon"));
        }

        [Fact]
        public async Task Suppression_efface_le_fichier_et_rend_l_ambiance_par_defaut()
        {
            var (service, repo, files) = Build();
            var sound = (await service.UploadAsync(Mp3, "x", "test")).Value!;
            await service.AssignAsync(7, sound.Id, "test");

            Assert.True((await service.DeleteAsync(sound.Id, "test")).Ok);
            Assert.Empty(repo.Rows);
            Assert.Null(await service.ForCollectionAsync("alluvions"));
            files.Verify(f => f.DeleteImage(sound.Url), Times.Once);
            Assert.Equal(404, (await service.DeleteAsync(sound.Id, "test")).Status);
        }

        [Fact]
        public async Task Renommer_exige_un_nom()
        {
            var (service, _, _) = Build();
            var sound = (await service.UploadAsync(Mp3, "x", "test")).Value!;
            Assert.Equal(400, (await service.RenameAsync(sound.Id, "   ", default)).Status);
            Assert.Equal("Brume du matin", (await service.RenameAsync(sound.Id, "Brume du matin", default)).Value!.Name);
        }
    }
}
