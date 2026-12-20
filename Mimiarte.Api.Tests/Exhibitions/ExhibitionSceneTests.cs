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

        // GLB fabriqué en mémoire : chunk JSON réécrit avec "asset":{"version":2} (nombre), longueurs recalculées.
        private static byte[] AssetVersionNumber(byte[] glb)
        {
            var jsonLength = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
            var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Encoding.UTF8.GetString(glb, 20, jsonLength))!.AsObject();
            json["asset"] = new System.Text.Json.Nodes.JsonObject { ["version"] = 2 };
            var js = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
            js = js.Concat(Enumerable.Repeat((byte)' ', (4 - js.Length % 4) % 4)).ToArray();
            var rest = glb.AsSpan(20 + jsonLength).ToArray();
            var outBytes = new byte[20 + js.Length + rest.Length];
            glb.AsSpan(0, 8).CopyTo(outBytes);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(8), (uint)outBytes.Length);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(12), (uint)js.Length);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(16), 0x4E4F534A);
            js.CopyTo(outBytes.AsSpan(20));
            rest.CopyTo(outBytes.AsSpan(20 + js.Length));
            return outBytes;
        }

        // Réserve 1 d'Omar (18/12) : asset.version numérique → POST 400 SCENE_INVALIDE au message exact, jamais 500.
        [Fact]
        public async Task Post_scene_json_mal_type_400_SCENE_INVALIDE_pas_500_rien_ecrit()
        {
            var id = await DedicatedAsync();
            var bad = AssetVersionNumber(Fixture("scene-minimale.glb"));
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            http.Request.ContentType = GlbSceneValidator.ContentType;
            http.Request.Body = new MemoryStream(bad);
            var controller = new Mimiarte.Api.Controllers.ExhibitionsController(_service)
            {
                ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = http },
            };
            var result = Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(await controller.UploadScene(id));
            Assert.Equal(400, result.StatusCode);
            var body = System.Text.Json.JsonSerializer.SerializeToElement(result.Value);
            Assert.Equal(ExhibitionErrors.SceneInvalid, body.GetProperty("code").GetString());
            Assert.Equal("SCENE_INVALIDE", body.GetProperty("code").GetString());
            Assert.Equal("asset.version : texte attendu.", body.GetProperty("message").GetString());
            Assert.False(Directory.Exists(Path.Combine(_dir, "expositions")));
            Assert.Equal(SceneKinds.Procedural, _kit.Repo.Rows.Single(x => x.Id == id).SceneKind);
        }

        // Remarque d'Omar (18/12) : un fichier abîmé de MÊME taille doit être remplacé (sha256, pas la taille) ; l'empreinte
        // de la route publique doit redevenir juste (cache vidé comme après un redémarrage, puis renvoi).
        [Fact]
        public async Task Fichier_abime_meme_taille_reecrit_et_sha_public_juste_ensuite()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("scene-minimale.glb");
            const string sha = "8fdea15d3e60bbb2ef5050e6cac10f2e34554ec5082642d68780e20c2c36a49a";
            Assert.True((await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test")).Ok);
            Assert.True((await _service.PublishAsync(id, "test")).Ok);
            var file = Path.Combine(_dir, "expositions", "EXPO-TEST-E4", "scene-8fdea15d3e60.glb");
            var damaged = (byte[])bytes.Clone();
            damaged[^1] ^= 0xFF;                                  // 1 octet changé, même taille
            await File.WriteAllBytesAsync(file, damaged);
            var digests = (System.Collections.IDictionary)typeof(ExhibitionService)
                .GetField("SceneDigests", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            digests.Remove("/media/expositions/EXPO-TEST-E4/scene-8fdea15d3e60.glb");   // redémarrage : empreinte recalculée du disque
            Assert.NotEqual(sha, (await _service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Scene!.Sha256);

            var again = await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test");
            Assert.True(again.Ok, again.Message);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(file));                     // réécrit
            Assert.False(File.Exists(file + ".partiel"));
            Assert.Equal(sha, (await _service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Scene!.Sha256);
            Assert.Equal(sha, GlbSceneValidator.Sha256Hex(await File.ReadAllBytesAsync(file)));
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

        // ------------------------------------------------------------------ route publique du fichier (2e contrôle d'Omar)

        private const string ShaMin = "8fdea15d3e60bbb2ef5050e6cac10f2e34554ec5082642d68780e20c2c36a49a";
        private const string FileMin = "scene-8fdea15d3e60.glb";

        private Mimiarte.Api.Controllers.ExhibitionsController Controller(Microsoft.AspNetCore.Http.HttpContext? http = null)
            => new(_service) { ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = http ?? new Microsoft.AspNetCore.Http.DefaultHttpContext() } };

        // 404 de la route : NotFound + « no-store » (un refus ne doit pas rester en cache).
        private async Task AssertSceneNotFound(string code, string file)
        {
            var c = Controller();
            Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await c.GetSceneFile(code, file, _files));
            Assert.Equal("no-store", c.Response.Headers["Cache-Control"].ToString());
        }

        private async Task<Microsoft.AspNetCore.Mvc.FileContentResult> AssertSceneServed(string file, byte[] bytes, string sha)
        {
            var c = Controller();
            var result = Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(await c.GetSceneFile("EXPO-TEST-E4", file, _files));
            Assert.Equal("model/gltf-binary", result.ContentType);
            Assert.Equal(bytes, result.FileContents);
            Assert.Equal("public, max-age=300", c.Response.Headers["Cache-Control"].ToString());
            Assert.DoesNotContain("immutable", c.Response.Headers["Cache-Control"].ToString());
            Assert.Equal($"\"{sha}\"", result.EntityTag!.Tag.ToString());
            Assert.False(result.EntityTag.IsWeak);
            return result;
        }

        // Autre scène valide (autre sha) : chunk JSON réécrit avec asset.generator changé, longueurs recalculées.
        private static byte[] OtherScene(byte[] glb)
        {
            var jsonLength = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
            var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Encoding.UTF8.GetString(glb, 20, jsonLength))!.AsObject();
            json["asset"]!.AsObject()["generator"] = "MimiArte test autre scene";
            var js = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
            js = js.Concat(Enumerable.Repeat((byte)' ', (4 - js.Length % 4) % 4)).ToArray();
            var rest = glb.AsSpan(20 + jsonLength).ToArray();
            var outBytes = new byte[20 + js.Length + rest.Length];
            glb.AsSpan(0, 8).CopyTo(outBytes);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(8), (uint)outBytes.Length);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(12), (uint)js.Length);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(16), 0x4E4F534A);
            js.CopyTo(outBytes.AsSpan(20));
            rest.CopyTo(outBytes.AsSpan(20 + js.Length));
            return outBytes;
        }

        [Fact]
        public async Task Route_publique_brouillon_jamais_publie_404()
        {
            var id = await DedicatedAsync();
            Assert.True((await _service.UploadSceneAsync(id, Fixture("scene-minimale.glb"), GlbSceneValidator.ContentType, "test")).Ok);
            Assert.Equal(ExhibitionStatuses.Draft, _kit.Repo.Rows.Single(x => x.Id == id).Status);
            Assert.True(File.Exists(Path.Combine(_dir, "expositions", "EXPO-TEST-E4", FileMin)));   // le fichier existe bien
            await AssertSceneNotFound("EXPO-TEST-E4", FileMin);
        }

        [Fact]
        public async Task Route_publique_sert_la_scene_courante_publiee_cache_court_etag_et_refuse_les_autres_noms()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("scene-minimale.glb");
            Assert.True((await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test")).Ok);
            Assert.True((await _service.PublishAsync(id, "test")).Ok);
            var result = await AssertSceneServed(FileMin, bytes, ShaMin);

            // If-None-Match = ETag → 304 sans corps (exécuteur réel d'ASP.NET Core)
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.LoggingServiceCollectionExtensions.AddLogging(services);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<
                Microsoft.AspNetCore.Mvc.Infrastructure.IActionResultExecutor<Microsoft.AspNetCore.Mvc.FileContentResult>,
                Microsoft.AspNetCore.Mvc.Infrastructure.FileContentResultExecutor>(services);
            http.RequestServices = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
            http.Request.Method = "GET";
            http.Request.Headers.IfNoneMatch = $"\"{ShaMin}\"";
            http.Response.Body = new MemoryStream();
            await result.ExecuteResultAsync(new Microsoft.AspNetCore.Mvc.ActionContext(http, new Microsoft.AspNetCore.Routing.RouteData(),
                new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor()));
            Assert.Equal(304, http.Response.StatusCode);
            Assert.Equal(0, http.Response.Body.Length);

            await AssertSceneNotFound("EXPO-TEST-E4", "scene-000000000000.glb");
            await AssertSceneNotFound("EXPO-TEST-E4", "..%2Fappsettings.json");
            await AssertSceneNotFound("..", FileMin);
            await AssertSceneNotFound("EXPO-INCONNUE", FileMin);
        }

        [Fact]
        public async Task Route_publique_ancienne_scene_404_apres_nouvel_envoi_et_apres_delete()
        {
            var id = await DedicatedAsync();
            var first = Fixture("scene-minimale.glb");
            Assert.True((await _service.UploadSceneAsync(id, first, GlbSceneValidator.ContentType, "test")).Ok);
            Assert.True((await _service.PublishAsync(id, "test")).Ok);
            await AssertSceneServed(FileMin, first, ShaMin);

            // nouvel envoi (autre sha) : l'ancienne URL 404 et son fichier SUPPRIMÉ (20/12/2026), la nouvelle 200
            var second = OtherScene(first);
            var up = await _service.UploadSceneAsync(id, second, GlbSceneValidator.ContentType, "test");
            Assert.True(up.Ok, up.Message);
            var newFile = GlbSceneValidator.FileName(up.Value!.Sha256);
            Assert.NotEqual(FileMin, newFile);
            Assert.False(File.Exists(Path.Combine(_dir, "expositions", "EXPO-TEST-E4", FileMin)));
            await AssertSceneNotFound("EXPO-TEST-E4", FileMin);
            await AssertSceneServed(newFile, second, up.Value.Sha256);

            // DELETE (retour au procédural, fichier gardé) : plus rien de servi
            Assert.True((await _service.ClearSceneAsync(id, "test")).Ok);
            Assert.True(File.Exists(Path.Combine(_dir, "expositions", "EXPO-TEST-E4", newFile)));
            await AssertSceneNotFound("EXPO-TEST-E4", newFile);
            await AssertSceneNotFound("EXPO-TEST-E4", FileMin);
        }

        [Fact]
        public async Task Route_publique_exposition_retiree_404()
        {
            var id = await DedicatedAsync();
            var bytes = Fixture("scene-minimale.glb");
            Assert.True((await _service.UploadSceneAsync(id, bytes, GlbSceneValidator.ContentType, "test")).Ok);
            Assert.True((await _service.PublishAsync(id, "test")).Ok);
            await AssertSceneServed(FileMin, bytes, ShaMin);
            Assert.True((await _service.WithdrawAsync(id, "test")).Ok);
            Assert.Equal(ExhibitionStatuses.Withdrawn, _kit.Repo.Rows.Single(x => x.Id == id).Status);
            await AssertSceneNotFound("EXPO-TEST-E4", FileMin);
        }

        // 2e contrôle d'Omar : configuration « [] » (racine non objet) → POST scène 400 SCENE_INVALIDE au message exact, rien d'écrit.
        [Fact]
        public async Task Post_scene_configuration_racine_tableau_400_message_exact_rien_ecrit()
        {
            var id = await DedicatedAsync();
            _kit.Repo.Rows.Single(x => x.Id == id).ConfigJson = "[]";
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            http.Request.ContentType = GlbSceneValidator.ContentType;
            http.Request.Body = new MemoryStream(Fixture("scene-minimale.glb"));
            var result = Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(await Controller(http).UploadScene(id));
            Assert.Equal(400, result.StatusCode);
            var body = System.Text.Json.JsonSerializer.SerializeToElement(result.Value);
            Assert.Equal("SCENE_INVALIDE", body.GetProperty("code").GetString());
            Assert.Equal("Configuration de l'exposition : objet attendu à la racine.", body.GetProperty("message").GetString());
            Assert.False(Directory.Exists(Path.Combine(_dir, "expositions")));
            Assert.Equal(SceneKinds.Procedural, _kit.Repo.Rows.Single(x => x.Id == id).SceneKind);
        }
    }
}
