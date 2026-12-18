using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Mimiarte.Domain.Exhibitions;

namespace Mimiarte.Domain.Tests.Exhibitions
{
    /// <summary>
    /// Validation pure d'une scène GLB (E4). Fichiers de test : ceux du moteur front (blockout-v2.glb, copie du blockout
    /// d'une exposition ; scene-minimale.glb, fabriquée par scripts/glb-test/fabriquer-glb-minimal.mjs).
    /// </summary>
    public class GlbSceneValidatorTests
    {
        private const string Glb = GlbSceneValidator.ContentType;

        public static string Fixture(string name, [CallerFilePath] string here = "")
            => Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", name);

        public static byte[] Minimal() => File.ReadAllBytes(Fixture("scene-minimale.glb"));
        public static byte[] Blockout() => File.ReadAllBytes(Fixture("blockout-v2.glb"));

        // Réécrit le chunk JSON d'un GLB (modification de la structure), longueurs recalculées.
        public static byte[] WithJson(byte[] glb, Action<JsonObject> change)
        {
            var jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
            var json = JsonNode.Parse(Encoding.UTF8.GetString(glb, 20, jsonLength))!.AsObject();
            change(json);
            var js = Encoding.UTF8.GetBytes(json.ToJsonString());
            var pad = (4 - js.Length % 4) % 4;
            js = js.Concat(Enumerable.Repeat((byte)' ', pad)).ToArray();
            var rest = glb.AsSpan(20 + jsonLength).ToArray();
            var outBytes = new byte[20 + js.Length + rest.Length];
            glb.AsSpan(0, 12).CopyTo(outBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(8), (uint)outBytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(12), (uint)js.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(outBytes.AsSpan(16), 0x4E4F534A);
            js.CopyTo(outBytes.AsSpan(20));
            rest.CopyTo(outBytes.AsSpan(20 + js.Length));
            return outBytes;
        }

        [Fact]
        public void Scene_minimale_valide_sha256_et_emplacements()
        {
            var bytes = Minimal();
            var r = GlbSceneValidator.Validate(bytes, Glb, new[] { "ART_TEST-001", "TEST-002" });
            Assert.True(r.Ok, string.Join(" ", r.Errors));
            Assert.Equal("8fdea15d3e60bbb2ef5050e6cac10f2e34554ec5082642d68780e20c2c36a49a", r.Sha256);
            Assert.Equal(bytes.Length, r.Bytes);
            Assert.Equal(new[] { "ART_TEST-001", "ART_TEST-002" }, r.Slots);
            Assert.True(r.HasNavFloor);
            Assert.Empty(r.Warnings);
            Assert.Equal("scene-8fdea15d3e60.glb", GlbSceneValidator.FileName(r.Sha256!));
        }

        [Fact]
        public void Blockout_valide_avec_avertissements_sol_et_emplacements_du_JSON()
        {
            var r = GlbSceneValidator.Validate(Blockout(), "model/gltf-binary; charset=binary", new[] { "ART_ALV-002", "ART_ALV-001" });
            Assert.True(r.Ok, string.Join(" ", r.Errors));
            Assert.Equal("df785bac5da3353487bb45d1198cb14d0ea69059aff4967e9020314b24dc1502", r.Sha256);
            Assert.False(r.HasNavFloor);
            Assert.Contains(r.Warnings, w => w.Contains("NAV_FLOOR absent"));
            Assert.Contains(r.Warnings, w => w.Contains("ART_ALV-001 du JSON absent"));
            Assert.DoesNotContain(r.Warnings, w => w.Contains("ART_ALV-002 du JSON"));
        }

        [Fact]
        public void Fichier_tronque_refuse_longueur()
        {
            var bytes = Minimal();
            var r = GlbSceneValidator.Validate(bytes[..(bytes.Length - 100)], Glb);
            Assert.False(r.Ok);
            Assert.Null(r.Sha256);
            Assert.Contains($"Longueur annoncée {bytes.Length} ≠ longueur réelle {bytes.Length - 100} (fichier tronqué ?).", r.Errors);
        }

        [Fact]
        public void Faux_entete_et_mauvaise_version_refuses()
        {
            var png = Minimal(); png[0] = 0x89; png[1] = (byte)'P';
            Assert.Contains("En-tête « glTF » absent : ce n'est pas un GLB.", GlbSceneValidator.Validate(png, Glb).Errors);
            var v1 = Minimal(); BinaryPrimitives.WriteUInt32LittleEndian(v1.AsSpan(4), 1);
            Assert.Contains("GLB version 1 : version 2 attendue.", GlbSceneValidator.Validate(v1, Glb).Errors);
            var json = Minimal(); BinaryPrimitives.WriteUInt32LittleEndian(json.AsSpan(16), 0x004E4942);
            Assert.Contains("Premier bloc JSON absent ou hors du fichier.", GlbSceneValidator.Validate(json, Glb).Errors);
        }

        [Fact]
        public void Uri_externe_refusee()
        {
            var bytes = WithJson(Minimal(), j => j["images"]![0]!.AsObject()["uri"] = "https://autre-site.example/lm.png");
            var r = GlbSceneValidator.Validate(bytes, Glb);
            Assert.False(r.Ok);
            Assert.Contains("images[0] : uri externe interdite (tout doit être embarqué dans le GLB).", r.Errors);
            var buf = WithJson(Minimal(), j => j["buffers"]![0]!.AsObject()["uri"] = "scene.bin");
            Assert.Contains("buffers[0] : uri externe interdite (tout doit être embarqué dans le GLB).", GlbSceneValidator.Validate(buf, Glb).Errors);
        }

        [Fact]
        public void Extension_requise_interdite_refusee_meshopt_acceptee()
        {
            var draco = WithJson(Minimal(), j => j["extensionsRequired"] = new JsonArray("KHR_draco_mesh_compression"));
            Assert.Contains("Extension requise non prise en charge : KHR_draco_mesh_compression.", GlbSceneValidator.Validate(draco, Glb).Errors);
            var meshopt = WithJson(Minimal(), j => j["extensionsRequired"] = new JsonArray("EXT_meshopt_compression", "KHR_texture_basisu"));
            Assert.True(GlbSceneValidator.Validate(meshopt, Glb).Ok);
        }

        // Réserve 1 d'Omar (18/12) : JSON mal typé = refus structuré au message exact, JAMAIS d'exception (sinon 500).
        // GLB fabriqués en mémoire depuis la scène minimale (aucun nouveau fichier).
        public static byte[] MalType(string cas) => WithJson(Minimal(), j =>
        {
            switch (cas)
            {
                case "extensionsRequired:[1]": j["extensionsRequired"] = new JsonArray(1); break;
                case "asset:\"x\"": j["asset"] = "x"; break;
                case "asset.version:2": j["asset"] = new JsonObject { ["version"] = 2 }; break;
                case "asset absent": j.Remove("asset"); break;
                case "extensionsRequired:\"KHR_x\"": j["extensionsRequired"] = "KHR_x"; break;
                case "extensionsUsed:[true]": j["extensionsUsed"] = new JsonArray(true); break;
                case "nodes:{}": j["nodes"] = new JsonObject(); break;
                case "buffers:1": j["buffers"] = 1; break;
                case "buffers:[1,null]": j["buffers"] = new JsonArray(1, null); break;
                default: throw new ArgumentOutOfRangeException(nameof(cas));
            }
        });

        [Theory]
        [InlineData("extensionsRequired:[1]", "extensionsRequired[0] : texte attendu.")]
        [InlineData("asset:\"x\"", "asset : objet attendu.")]
        [InlineData("asset.version:2", "asset.version : texte attendu.")]
        [InlineData("asset absent", "asset absent : objet attendu.")]
        [InlineData("extensionsRequired:\"KHR_x\"", "extensionsRequired : tableau attendu.")]
        [InlineData("extensionsUsed:[true]", "extensionsUsed[0] : texte attendu.")]
        [InlineData("nodes:{}", "nodes : tableau attendu.")]
        [InlineData("buffers:1", "buffers : tableau attendu.")]
        [InlineData("buffers:[1,null]", "buffers[0] : objet attendu.")]
        public void JSON_mal_type_refus_au_message_exact_sans_exception(string cas, string message)
        {
            var bytes = MalType(cas);
            var r = GlbSceneValidator.Validate(bytes, Glb);   // ne doit rien lever
            Assert.False(r.Ok);
            Assert.Null(r.Sha256);
            Assert.Contains(message, r.Errors);
            Assert.DoesNotContain(r.Errors, e => e.StartsWith("Bloc JSON mal typé", StringComparison.Ordinal));
        }

        [Fact]
        public void Trop_gros_refuse_avant_analyse()
        {
            var r = GlbSceneValidator.Validate(Minimal(), Glb, options: new GlbValidationOptions { MaxBytes = 1000 });
            Assert.False(r.Ok);
            Assert.Equal(new[] { "Scène de 5424 octets : plafond 1000 octets." }, r.Errors);
            Assert.Equal(10L * 1024 * 1024, new GlbValidationOptions().MaxBytes);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("application/octet-stream")]
        [InlineData("image/png")]
        public void Type_declare_autre_que_gltf_binary_refuse_meme_avec_de_bons_octets(string? type)
        {
            var r = GlbSceneValidator.Validate(Minimal(), type);
            Assert.False(r.Ok);
            Assert.Single(r.Errors);
            Assert.StartsWith("Type « ", r.Errors[0]);
        }

        [Fact]
        public void Sans_emplacement_ni_sol_refuse()
        {
            var bytes = WithJson(Minimal(), j =>
            {
                foreach (var n in j["nodes"]!.AsArray()) n!["name"] = "WALL_" + n["name"]!.GetValue<string>();
            });
            var r = GlbSceneValidator.Validate(bytes, Glb);
            Assert.Contains("Aucun emplacement ART_* dans la scène.", r.Errors);
            Assert.Contains("Aucun sol NAV_FLOOR (ni FLOOR_*) dans la scène.", r.Errors);
        }

        [Fact]
        public void Emplacements_attendus_lus_dans_le_JSON_de_l_exposition()
        {
            var slots = GlbSceneValidator.ExpectedSlots("{\"artworks\":[{\"id\":\"ART_X-1\"},{\"id\":\"Y-2\"},{\"nom\":\"z\"}]}");
            Assert.Equal(new[] { "ART_X-1", "Y-2" }, slots);
            Assert.Equal("ART_Y-2", GlbSceneValidator.SlotName("Y-2"));
            Assert.Empty(GlbSceneValidator.ExpectedSlots("pas du json"));
        }

        // 2e contrôle d'Omar (18/12) : buffers [1, null] → chaque élément doit être un objet (les deux signalés).
        [Fact]
        public void Buffers_1_null_refuses_chaque_element_objet_attendu()
        {
            var r = GlbSceneValidator.Validate(MalType("buffers:[1,null]"), Glb);
            Assert.False(r.Ok);
            Assert.Contains("buffers[0] : objet attendu.", r.Errors);
            Assert.Contains("buffers[1] : objet attendu.", r.Errors);
        }

        // 2e contrôle d'Omar : JSON du GLB décodé en UTF-8 STRICT (un octet 0xFF n'est jamais remplacé en silence par « � »).
        [Fact]
        public void Json_du_glb_utf8_invalide_refuse_message_exact()
        {
            var bytes = WithJson(Minimal(), j => j["asset"]!.AsObject()["generator"] = "@@UTF8@@");
            var at = bytes.AsSpan().IndexOf("@@UTF8@@"u8);
            Assert.True(at > 20);
            bytes[at] = 0xFF;                                     // octet jamais valide en UTF-8, même longueur
            var r = GlbSceneValidator.Validate(bytes, Glb);       // ne doit rien lever
            Assert.False(r.Ok);
            Assert.Equal(new[] { "JSON du GLB : UTF-8 invalide." }, r.Errors);
            Assert.Equal(GlbSceneValidator.InvalidUtf8Message, r.Errors[0]);
        }

        // 2e contrôle d'Omar : configuration « [] » (racine non objet) → aucune exception, erreur exacte pour l'envoi.
        [Theory]
        [InlineData("[]")]
        [InlineData("3")]
        [InlineData("\"texte\"")]
        public void Configuration_racine_non_objet_aucune_exception_message_exact(string config)
        {
            Assert.Empty(GlbSceneValidator.ExpectedSlots(config));
            Assert.Equal("Configuration de l'exposition : objet attendu à la racine.", GlbSceneValidator.ConfigError(config));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("{}")]
        [InlineData("{\"artworks\":[]}")]
        [InlineData("pas du json")]
        public void Configuration_objet_absente_ou_illisible_pas_d_erreur_de_racine(string? config)
            => Assert.Null(GlbSceneValidator.ConfigError(config));
    }
}
