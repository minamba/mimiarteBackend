using Mimiarte.Api.Services.Exhibitions;
using Mimiarte.Domain.Exhibitions;
using static Mimiarte.Api.Tests.Exhibitions.ExhibitionTestKit;

namespace Mimiarte.Api.Tests.Exhibitions
{
    /// <summary>Exposition choisie par collection (n'importe quel espace, partageable) et aperçu admin (brouillon compris).</summary>
    public class ExhibitionChoiceTests
    {
        private static ExhibitionRecord Expo(int id, string status, bool isDefault = false, int? collection = null)
            => new() { Id = id, Code = $"E{id}", Status = status, IsDefault = isDefault, CollectionId = collection };

        [Fact]
        public void Resolveur_exposition_choisie_publiee_prime_sur_dediee_et_defaut()
        {
            var all = new[] { Expo(1, ExhibitionStatuses.Published, isDefault: true), Expo(2, ExhibitionStatuses.Published, collection: 7),
                Expo(3, ExhibitionStatuses.Published, collection: 8) };
            var r = ExhibitionResolver.Resolve(7, 3, all, chosenExhibitionId: 3);   // espace d'une AUTRE collection
            Assert.Equal(3, r.Exhibition!.Id);
            Assert.True(r.IsChosen);
            Assert.Equal("exposition choisie", r.Reason);
        }

        [Fact]
        public void Resolveur_exposition_choisie_non_publiee_ou_absente_retour_a_la_regle_automatique_explique()
        {
            var all = new[] { Expo(1, ExhibitionStatuses.Published, isDefault: true), Expo(4, ExhibitionStatuses.Draft) };
            var draft = ExhibitionResolver.Resolve(7, 3, all, chosenExhibitionId: 4);
            Assert.Equal(1, draft.Exhibition!.Id);
            Assert.False(draft.IsChosen);
            Assert.Equal("exposition choisie E4 non publiée, à la place : exposition par défaut", draft.Reason);

            var gone = ExhibitionResolver.Resolve(7, 3, all, chosenExhibitionId: 99);
            Assert.Equal(1, gone.Exhibition!.Id);
            Assert.StartsWith("exposition choisie introuvable", gone.Reason);
        }

        [Fact]
        public void Resolveur_le_minimum_de_deux_oeuvres_reste_la_regle_meme_avec_un_choix()
        {
            var r = ExhibitionResolver.Resolve(7, 1, new[] { Expo(3, ExhibitionStatuses.Published) }, chosenExhibitionId: 3);
            Assert.Null(r.Exhibition);
        }

        [Fact]
        public async Task Un_meme_espace_sert_plusieurs_collections_et_le_public_le_recoit()
        {
            var kit = new ExhibitionTestKit();
            await kit.Service.PublishAsync(await kit.ImportDefaultAsync(), "test");
            var alv = await kit.ImportDedicatedAsync("EXPO-ALV-01", Alluvions);
            Assert.True((await kit.Service.PublishAsync(alv, "test")).Ok);

            var set = await kit.Service.SetCollectionExhibitionAsync(Horizons, alv, "test");
            Assert.True(set.Ok, set.Message);
            Assert.Equal("chosen", set.Value!.Exhibition);
            Assert.Equal("EXPO-ALV-01", set.Value.Code);
            Assert.Equal(alv, set.Value.ChosenExhibitionId);
            Assert.Equal(alv, set.Value.ExhibitionId);

            Assert.Equal("EXPO-ALV-01", (await kit.Service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Code);

            // Retour à la règle automatique : l'exposition par défaut revient.
            var auto = await kit.Service.SetCollectionExhibitionAsync(Horizons, null, "test");
            Assert.Equal("default", auto.Value!.Exhibition);
            Assert.Null(auto.Value.ChosenExhibitionId);
            Assert.Equal("EXPO-DEFAUT-01", (await kit.Service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Code);
        }

        [Fact]
        public async Task Le_choix_garde_les_reglages_de_la_collection_et_inversement()
        {
            var kit = new ExhibitionTestKit();
            var def = await kit.ImportDefaultAsync();
            kit.Repo.Settings[Horizons] = new CollectionExhibitionSettingsRecord { CollectionId = Horizons, SettingsJson = "{\"plaster\":\"X\"}" };
            await kit.Service.SetCollectionExhibitionAsync(Horizons, def, "test");
            Assert.Equal("{\"plaster\":\"X\"}", kit.Repo.Settings[Horizons].SettingsJson);
            await kit.Repo.SaveCollectionSettingsAsync(Horizons, "{}");
            Assert.Equal(def, kit.Repo.Settings[Horizons].ExhibitionId);
        }

        [Fact]
        public async Task Choix_refuse_pour_collection_ou_exposition_inconnue()
        {
            var kit = new ExhibitionTestKit();
            var def = await kit.ImportDefaultAsync();
            Assert.Equal(404, (await kit.Service.SetCollectionExhibitionAsync(999, def, "test")).HttpStatus);
            Assert.Equal(404, (await kit.Service.SetCollectionExhibitionAsync(Horizons, 999, "test")).HttpStatus);
            Assert.Empty(kit.Repo.Settings);
        }

        [Fact]
        public async Task Collection_depubliee_aucune_exposition_dans_la_liste_admin()
        {
            var kit = new ExhibitionTestKit();
            await kit.Service.PublishAsync(await kit.ImportDefaultAsync(), "test");
            kit.Collections.First(c => c.Id == Horizons).IsPublished = false;
            var row = (await kit.Service.ListAsync()).Collections.First(c => c.CollectionId == Horizons);
            Assert.Equal("none", row.Exhibition);
            Assert.Null(row.ExhibitionId);
            Assert.Equal("collection dépubliée", row.Reason);
        }

        [Fact]
        public async Task Apercu_d_un_brouillon_avec_des_oeuvres_publiees_du_catalogue_prises_tour_a_tour()
        {
            var kit = new ExhibitionTestKit();
            var def = await kit.ImportDefaultAsync();   // brouillon : invisible du public…
            Assert.Equal(404, (await kit.Service.ResolveForCollectionAsync("horizons")).HttpStatus);

            var preview = await kit.Service.PreviewAsync(def);   // … mais visible en aperçu
            Assert.True(preview.Ok, preview.Message);
            Assert.Equal("EXPO-DEFAUT-01", preview.Value!.Exhibition.Code);
            Assert.Equal(new[] { "aube", "laisse-de-crue", "midi", "crepuscule" }, preview.Value.Artworks.Select(a => a.Slug));
            Assert.All(preview.Value.Artworks, a => Assert.True(a.IsPublished));   // jamais le brouillon « brouillon-secret »
            Assert.Null(preview.Value.Exhibition.Scene);                          // décor procédural

            Assert.Equal(404, (await kit.Service.PreviewAsync(999)).HttpStatus);
        }

        [Fact]
        public async Task Apercu_pour_une_collection_ses_oeuvres_publiees_sinon_la_demonstration()
        {
            var kit = new ExhibitionTestKit();
            var def = await kit.ImportDefaultAsync();
            // Horizons : 3 œuvres publiées → les siennes (jamais le brouillon).
            var horizons = await kit.Service.PreviewAsync(def, Horizons);
            Assert.Equal(new[] { "aube", "midi", "crepuscule" }, horizons.Value!.Artworks.Select(a => a.Slug));
            // Alluvions : 1 seule → démonstration du catalogue ; collection inconnue : idem.
            Assert.Equal(4, (await kit.Service.PreviewAsync(def, Alluvions)).Value!.Artworks.Count);
            Assert.Equal(4, (await kit.Service.PreviewAsync(def, 999)).Value!.Artworks.Count);
        }

        [Fact]
        public void Jeton_de_scene_d_apercu_lie_au_code_au_fichier_et_a_l_heure()
        {
            var now = DateTime.UtcNow;
            var token = ScenePreviewToken.Create("EXPO-A", "scene-0123456789ab.glb", now.AddHours(1));
            Assert.True(ScenePreviewToken.IsValid(token, "EXPO-A", "scene-0123456789ab.glb", now));
            Assert.False(ScenePreviewToken.IsValid(token, "EXPO-B", "scene-0123456789ab.glb", now));   // autre exposition
            Assert.False(ScenePreviewToken.IsValid(token, "EXPO-A", "scene-ba9876543210.glb", now));   // autre fichier
            Assert.False(ScenePreviewToken.IsValid(token, "EXPO-A", "scene-0123456789ab.glb", now.AddHours(2)));   // expiré
            Assert.False(ScenePreviewToken.IsValid("123-abc", "EXPO-A", "scene-0123456789ab.glb", now));
            Assert.False(ScenePreviewToken.IsValid(null, "EXPO-A", "scene-0123456789ab.glb", now));
        }

        [Fact]
        public async Task Scene_d_apercu_refusee_sans_jeton_valide()
        {
            var kit = new ExhibitionTestKit();
            await kit.ImportDefaultAsync();
            Assert.Null(await kit.Service.PreviewSceneFileSha256Async("1-00", "EXPO-DEFAUT-01", "scene-0123456789ab.glb"));
            var token = ScenePreviewToken.Create("EXPO-DEFAUT-01", "scene-0123456789ab.glb", DateTime.UtcNow.AddHours(1));
            // Jeton valide, mais l'exposition n'a pas cette scène (procédurale) : rien n'est servi.
            Assert.Null(await kit.Service.PreviewSceneFileSha256Async(token, "EXPO-DEFAUT-01", "scene-0123456789ab.glb"));
        }
    }
}
