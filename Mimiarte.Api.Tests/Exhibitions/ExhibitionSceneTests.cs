using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Exhibitions;
using Mimiarte.Domain.Exhibitions;

namespace Mimiarte.Api.Tests.Exhibitions
{
    /// <summary>
    /// Envoi de la scène GLB (E4) : vrai ExhibitionService + vrai FileStorageService sur un dossier temporaire (aucune base,
    /// aucun service de Min's). Idempotence, retour au procédural, scène dans la réponse publique (publiée seulement).
    /// </summary>
    public sealed class ExhibitionSceneTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "mimiarte-e4-" + Guid.NewGuid().ToString("N")[..8]);
        private readonly ExhibitionTestKit _kit = new();
        private readonly ExhibitionService _service;
        private readonly FileStorageService _files;

        private static byte[] Fixture(string name, [CallerFilePath] string here = "")
            => File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "Mimiarte.Domain.Tests", "Exhibitions", "Fixtures", name));

        public ExhibitionSceneTests()
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:PublicPath"] = _dir,
                ["Storage:PublicRequestPath"] = "/media",
            }).Build();
            var files = new FileStorageService(config, NullLogger<FileStorageService>.Instance);
            _files = files;
            _service = new ExhibitionService(_kit.Repo, CollectionsOf(_kit), _kit.ArtworkService.Object, BuilderOf(_kit),
                NullLogger<ExhibitionService>.Instance, files);
        }

        // Le banc E1 garde ses dépendances privées : on les relit par réflexion (pas de changement du banc).
        private static T Field<T>(ExhibitionService s, string name)
            => (T)typeof(ExhibitionService).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
        private static Mimiarte.Domain.Services.ICollectionService CollectionsOf(ExhibitionTestKit k) => Field<Mimiarte.Domain.Services.ICollectionService>(k.Service, "_collections");
        private static Mimiarte.Api.Builders.IArtworkViewModelBuilder BuilderOf(ExhibitionTestKit k) => Field<Mimiarte.Api.Builders.IArtworkViewModelBuilder>(k.Service, "_artworkViews");

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private async Task<int> DedicatedAsync() => await _kit.ImportDedicatedAsync("EXPO-TEST-E4", ExhibitionTestKit.Horizons);

        [Fact]
        public async Task Envoi_valide_stocke_scene_sha12_met_Glb_et_renvoie_url_sha_bytes()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("scene-minimale.glb");
            var r = await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test");
            Assert.True(r.Ok, r.Message);
            Assert.Equal("/media/expositions/EXPO-TEST-E4/scene-8fdea15d3e60.glb", r.Value!.Url);
            Assert.Equal("8fdea15d3e60bbb2ef5050e6cac10f2e34554ec5082642d68780e20c2c36a49a", r.Value.Sha256);
            Assert.Equal(bytes.Length, r.Value.Bytes);
            Assert.Equal(SceneKinds.Glb, r.Value.Exhibition.SceneKind);
            Assert.Equal(ExhibitionStatuses.Draft, r.Value.Exhibition.Status);   // rien n'est publié
            var path = Path.Combine(_dir, "expositions", "EXPO-TEST-E4", "scene-8fdea15d3e60.glb");
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        }

        [Fact]
        public async Task Double_envoi_meme_url_un_seul_fichier_aucune_reecriture()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("blockout-v2.glb");
            var a = await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test");
            var file = Path.Combine(_dir, "expositions", "EXPO-TEST-E4", "scene-df785bac5da3.glb");
            var first = File.GetLastWriteTimeUtc(file);
            var updated = _kit.Repo.Rows.Single(x => x.Id == id).UpdatedAt;
            await Task.Delay(30);
            var b = await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test");
            Assert.True(a.Ok && b.Ok);
            Assert.Equal(a.Value!.Url, b.Value!.Url);
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));
            Assert.Equal(first, File.GetLastWriteTimeUtc(file));
            Assert.Equal(updated, _kit.Repo.Rows.Single(x => x.Id == id).UpdatedAt);   // aucune écriture en double
            Assert.Contains(b.Value.Warnings, w => w.Contains("NAV_FLOOR absent"));
        }

        [Fact]
        public async Task Envoi_refuse_message_exact_rien_ecrit_rien_change()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("scene-minimale.glb");
            var r = await _service.UploadSceneAsync(id, bytes[..^8], GlbSceneValidator.ContentType, "test");
            Assert.Equal(400, r.HttpStatus);
            Assert.Equal(ExhibitionErrors.SceneInvalid, r.Code);
            Assert.Equal($"Longueur annoncée {bytes.Length} ≠ longueur réelle {bytes.Length - 8} (fichier tronqué ?).", r.Message);
            Assert.False(Directory.Exists(Path.Combine(_dir, "expositions")));
            Assert.Equal(SceneKinds.Procedural, _kit.Repo.Rows.Single(x => x.Id == id).SceneKind);
            var wrongType = await _service.UploadSceneAsync(id, bytes, "application/octet-stream", "test");
            Assert.Equal(400, wrongType.HttpStatus);
            Assert.Equal(404, (await _service.UploadSceneAsync(999, bytes, GlbSceneValidator.ContentType, "test")).HttpStatus);
        }

        [Fact]
        public async Task Delete_retour_au_procedural_fichier_garde()
        {
            var id = await DedicatedAsync();
            var up = await _service.UploadSceneAsync(id, Fixture("scene-minimale.glb"), GlbSceneValidator.ContentType, "test");
            var r = await _service.ClearSceneAsync(id, "test");
            Assert.True(r.Ok);
            Assert.Equal(SceneKinds.Procedural, r.Value!.SceneKind);
            Assert.Null(r.Value.SceneUrl);
            Assert.True(File.Exists(Path.Combine(_dir, "expositions", "EXPO-TEST-E4", "scene-8fdea15d3e60.glb")));
            Assert.True(up.Ok);
        }

        [Fact]
        public async Task Reponse_publique_scene_seulement_une_fois_publiee_avec_sha_et_bytes()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("scene-minimale.glb");
            await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test");
            Assert.Equal(404, (await _service.ResolveForCollectionAsync("horizons")).HttpStatus);   // brouillon : rien de public
            Assert.True((await _service.PublishAsync(id, "test")).Ok);
            var pub = await _service.ResolveForCollectionAsync("horizons");
            Assert.True(pub.Ok, pub.Message);
            var scene = pub.Value!.Exhibition.Scene!;
            Assert.Equal(new PublicSceneView("glb", "/media/expositions/EXPO-TEST-E4/scene-8fdea15d3e60.glb",
                "8fdea15d3e60bbb2ef5050e6cac10f2e34554ec5082642d68780e20c2c36a49a", bytes.Length), scene);
            Assert.Equal(SceneKinds.Glb, pub.Value.Exhibition.SceneKind);
            // retour au procédural : plus de scène publique
            await _service.ClearSceneAsync(id, "test");
            Assert.Null((await _service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Scene);
        }

        [Fact]
        public async Task Sans_scene_reponse_publique_inchangee_scene_null()
        {
            await _kit.ImportDefaultAsync();
            var id = _kit.Repo.Rows.Single().Id;
            Assert.True((await _service.PublishAsync(id, "test")).Ok);
            var pub = await _service.ResolveForCollectionAsync("horizons");
            Assert.True(pub.Ok, pub.Message);
            Assert.Null(pub.Value!.Exhibition.Scene);
            Assert.Equal(SceneKinds.Procedural, pub.Value.Exhibition.SceneKind);
        }

        [Fact]
        public void Type_mime_glb_inconnu_du_serveur_de_fichiers_statiques()
        {
            // Constat qui justifie la route GetSceneFile : StaticFileMiddleware ne sert pas « .glb » (pas de type connu).
            Assert.False(new FileExtensionContentTypeProvider().TryGetContentType("scene.glb", out _));
        }

        [Fact]
        public async Task Route_publique_sert_le_glb_en_model_gltf_binary_immuable_et_refuse_les_autres_noms()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("scene-minimale.glb");
            await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test");
            var controller = new Mimiarte.Api.Controllers.ExhibitionsController(_service)
            {
                ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() },
            };
            var ok = await controller.GetSceneFile("EXPO-TEST-E4", "scene-8fdea15d3e60.glb", _files);
            var file = Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(ok);
            Assert.Equal("model/gltf-binary", file.ContentType);
            Assert.Equal(bytes, file.FileContents);
            Assert.Equal("public, max-age=31536000, immutable", controller.Response.Headers["Cache-Control"].ToString());
            Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await controller.GetSceneFile("EXPO-TEST-E4", "scene-000000000000.glb", _files));
            Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await controller.GetSceneFile("EXPO-TEST-E4", "..%2Fappsettings.json", _files));
            Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await controller.GetSceneFile("..", "scene-8fdea15d3e60.glb", _files));
        }
    }
}
