using System.Text.Json.Nodes;
using Mimiarte.Domain.Exhibitions;

namespace Mimiarte.Domain.Tests.Exhibitions
{
    /// <summary>Filtre de la réponse publique (réserve 1 d'Omar sur E1) : aucune donnée interne, version neutre.</summary>
    public class ExhibitionPublicFilterTests
    {
        private static readonly string Json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Exhibitions", "exposition-defaut.json"));

        [Theory]
        [InlineData("voir 02-dossier-architectural.md, section Materiaux")]
        [InlineData("aucune generee (voir 03-transmission-developpeurs.md)")]
        [InlineData("lire le dossier.md")]
        [InlineData("centre de la toile, Voir placementRules")]
        [InlineData("0.1.0-concept (18/12/2026, Zakariya) : a valider par Min's")]
        [InlineData("à valider")]
        [InlineData("visuels approuves par Min’s")]
        [InlineData("image approuvee (Eddy)")]
        [InlineData("relu par OMAR")]
        [InlineData("Mins et Minsu")]
        [InlineData("Ismail")]
        public void Textes_internes_reconnus(string text) => Assert.True(ExhibitionPublicFilter.IsInternalText(text));

        [Theory]
        [InlineData("pouvoir et savoir")]         // « voir » seulement comme mot
        [InlineData("les chemins du jardin")]     // « mins » seulement comme mot
        [InlineData("Adamantin, glissade")]       // prénoms seulement comme mots
        [InlineData("L'Hémicycle")]
        [InlineData("CHAUX_GREGE")]
        [InlineData("API catalogue : image de l'oeuvre")]
        public void Textes_publics_gardes(string text) => Assert.False(ExhibitionPublicFilter.IsInternalText(text));

        [Theory]
        [InlineData("note", true)]
        [InlineData("Notes", true)]
        [InlineData("northNote", true)]
        [InlineData("toConfirm", true)]
        [InlineData("internalRef", true)]
        [InlineData("visualReferences", true)]
        [InlineData("validationCriteria", true)]
        [InlineData("notation", false)]
        [InlineData("presets", false)]
        [InlineData("cameras", false)]
        public void Cles_internes(string key, bool expected) => Assert.Equal(expected, ExhibitionPublicFilter.IsInternalKey(key));

        [Fact]
        public void Filtre_recursif_objets_et_tableaux_sans_modifier_l_original()
        {
            var original = JsonNode.Parse("""
                {"version":"0.1 a valider par Min's","note":"interne","a":{"b":[{"note":"x","k":1},"voir doc.md","ok",2],
                 "northNote":"n","label":"Teinte"},"materials":"voir 02-dossier.md","keep":"pouvoir"}
                """)!;
            var before = original.ToJsonString();

            var clean = ExhibitionPublicFilter.PublicConfig(original)!;

            Assert.Equal("""{"version":"1.0.0","a":{"b":[{"k":1},"ok",2],"label":"Teinte"},"keep":"pouvoir"}""", clean.ToJsonString());
            Assert.Equal(before, original.ToJsonString());   // l'admin garde le JSON complet
        }

        [Fact]
        public void Config_sans_version_n_en_recoit_pas_et_reglages_restent_un_objet()
        {
            Assert.Equal("{\"x\":1}", ExhibitionPublicFilter.PublicConfig(JsonNode.Parse("{\"x\":1}"))!.ToJsonString());
            Assert.Null(ExhibitionPublicFilter.PublicConfig(null));
            var settings = ExhibitionPublicFilter.PublicSettings(JsonNode.Parse("{\"plaster\":\"CHAUX_GREGE\",\"note\":\"x\",\"featuredArtwork\":null}")!.AsObject());
            Assert.Equal("{\"plaster\":\"CHAUX_GREGE\",\"featuredArtwork\":null}", settings.ToJsonString());
        }

        [Fact]
        public void Vrai_json_de_l_hemicycle_filtre_garde_ce_que_lit_le_moteur()
        {
            var full = JsonNode.Parse(Json)!;
            var pub = ExhibitionPublicFilter.PublicConfig(full)!;
            var text = pub.ToJsonString();

            Assert.Equal("1.0.0", pub["version"]!.GetValue<string>());
            Assert.Null(pub["visualReferences"]);
            Assert.Null(pub["validationCriteria"]);
            Assert.Null(pub["coordinateSystem"]!["northNote"]);
            Assert.Null(pub["frames"]!["note"]);
            Assert.DoesNotContain("\"note\"", text, StringComparison.OrdinalIgnoreCase);
            Assert.False(ExhibitionPublicFilter.IsInternalText(text));

            // Ce que le moteur lit est intact.
            foreach (var key in new[] { "exhibitionId", "coordinateSystem", "dimensions", "defaultExhibition", "rooms", "architecture",
                         "materialsPbr", "textures", "lighting", "artworks", "frames", "furniture", "cameras", "navigation", "interactions" })
                Assert.NotNull(pub[key]);
            Assert.Equal("m", pub["coordinateSystem"]!["unit"]!.GetValue<string>());
            Assert.Equal(full["artworks"]!.AsArray().Count, pub["artworks"]!.AsArray().Count);
            Assert.Equal(full["cameras"]!.ToJsonString(), pub["cameras"]!.ToJsonString());
            Assert.Equal(full["defaultExhibition"]!["adminParameters"]!["plaster"]!["presets"]!.ToJsonString(),
                pub["defaultExhibition"]!["adminParameters"]!["plaster"]!["presets"]!.ToJsonString());
            Assert.Equal("L'Hémicycle", pub["title"]!["fr"]!.GetValue<string>());
            Assert.Equal("The Hemicycle", pub["title"]!["en"]!.GetValue<string>());
        }
    }
}
