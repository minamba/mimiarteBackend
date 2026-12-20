using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Exhibitions;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Exhibitions;
using Mimiarte.Security;
using Moq;
using static Mimiarte.Api.Tests.Exhibitions.ExhibitionTestKit;

namespace Mimiarte.Api.Tests.Exhibitions
{
    /// <summary>Service des expositions : critères d'acceptation de la fiche E1 (public, import, transitions, réglages).</summary>
    public class ExhibitionServiceTests
    {
        // ------------------------------------------------------------------ public : rien ne change tant que rien n'est publié

        [Fact]
        public async Task Sans_exposition_publiee_toutes_les_collections_404_exposition_absente()
        {
            var kit = new ExhibitionTestKit();
            await kit.ImportDefaultAsync();   // L'Hémicycle en brouillon, comme après le démarrage
            foreach (var slug in new[] { "horizons", "alluvions", "vide", "inconnue" })
            {
                var r = await kit.Service.ResolveForCollectionAsync(slug);
                Assert.Equal(404, r.HttpStatus);
                Assert.Equal(ExhibitionErrors.Absent, r.Code);
            }
        }

        [Fact]
        public async Task Hemicycle_publie_sert_les_collections_d_au_moins_deux_oeuvres_publiees()
        {
            var kit = new ExhibitionTestKit();
            var id = await kit.ImportDefaultAsync();
            Assert.True((await kit.Service.PublishAsync(id, "test")).Ok);

            var horizons = await kit.Service.ResolveForCollectionAsync("horizons");
            Assert.Equal(200, horizons.HttpStatus);
            Assert.Equal("EXPO-DEFAUT-01", horizons.Value!.Exhibition.Code);
            Assert.True(horizons.Value.Exhibition.IsDefault);
            Assert.Equal("Procedural", horizons.Value.Exhibition.SceneKind);
            Assert.Equal("CHAUX_GREGE", horizons.Value.Exhibition.Settings["plaster"]!.GetValue<string>());
            Assert.NotNull(horizons.Value.Exhibition.Config!["cameras"]);

            // Alluvions : 1 seule œuvre publiée ; Vide : 0.
            Assert.Equal(ExhibitionErrors.Absent, (await kit.Service.ResolveForCollectionAsync("alluvions")).Code);
            Assert.Equal(ExhibitionErrors.Absent, (await kit.Service.ResolveForCollectionAsync("vide")).Code);
        }

        [Fact]
        public async Task Public_jamais_d_oeuvre_non_publiee_ordre_du_catalogue_et_from_price_de_l_offre()
        {
            var kit = new ExhibitionTestKit();
            await kit.Service.PublishAsync(await kit.ImportDefaultAsync(), "test");

            var view = (await kit.Service.ResolveForCollectionAsync("horizons")).Value!;

            Assert.Equal(new[] { "aube", "midi", "crepuscule" }, view.Artworks.Select(a => a.Slug));   // sans le brouillon
            Assert.All(view.Artworks, a => Assert.True(a.IsPublished));
            kit.ArtworkService.Verify(a => a.GetArtworksAsync(Horizons, true), Times.Never);
            // FromPrice = même fonction que l'offre (OfferContext), pas un second calcul.
            foreach (var a in view.Artworks)
                Assert.Equal(Offers().FromPrice(kit.Artworks.Single(x => x.Id == a.Id)), a.FromPrice);
            Assert.Equal(109m, view.Artworks[0].FromPrice);
            Assert.Equal(69m, view.Artworks[1].FromPrice);
            // Pixels de l'image du site et du fichier HD transmis.
            Assert.Equal((4000, 3000, 8000, 6000), (view.Artworks[0].ImageWidth, view.Artworks[0].ImageHeight,
                view.Artworks[0].PrintWidth, view.Artworks[0].PrintHeight));
        }

        [Fact]
        public async Task Dediee_publiee_remplace_le_defaut_puis_retiree_retour_a_l_hemicycle()
        {
            var kit = new ExhibitionTestKit();
            await kit.Service.PublishAsync(await kit.ImportDefaultAsync(), "test");
            var dedicated = await kit.ImportDedicatedAsync("EXPO-HORIZONS", Horizons);

            Assert.Equal("EXPO-DEFAUT-01", (await kit.Service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Code);
            await kit.Service.PublishAsync(dedicated, "test");
            Assert.Equal("EXPO-HORIZONS", (await kit.Service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Code);
            await kit.Service.WithdrawAsync(dedicated, "test");
            Assert.Equal("EXPO-DEFAUT-01", (await kit.Service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Code);
        }

        // ------------------------------------------------------------------ import et transitions idempotents

        [Fact]
        public async Task Importer_deux_fois_donne_une_seule_ligne_et_garde_l_etat()
        {
            var kit = new ExhibitionTestKit();
            var first = await kit.Service.ImportAsync(DefaultJson, "test");
            Assert.Equal(201, first.HttpStatus);
            Assert.True(first.Value!.Created);
            Assert.Equal(ExhibitionStatuses.Draft, first.Value.Exhibition.Status);
            await kit.Service.PublishAsync(first.Value.Exhibition.Id, "test");

            var changed = DefaultJson.Replace("0.1.0-concept", "0.2.0-concept");
            var second = await kit.Service.ImportAsync(changed, "test");
            Assert.Equal(200, second.HttpStatus);
            Assert.False(second.Value!.Created);
            Assert.Single(kit.Repo.Rows);
            Assert.Equal(ExhibitionStatuses.Published, kit.Repo.Rows[0].Status);   // état inchangé
            Assert.StartsWith("0.2.0-concept", kit.Repo.Rows[0].ConfigVersion);
            Assert.Equal(changed, kit.Repo.Rows[0].ConfigJson);
        }

        [Fact]
        public async Task Import_accepte_une_collection_absente_et_preserve_le_rattachement_local_au_reimport()
        {
            var kit = new ExhibitionTestKit();
            await kit.ImportDefaultAsync();
            var json = "{\"exhibitionId\":\"EXPO-X\",\"coordinateSystem\":{\"unit\":\"m\"},\"collectionId\":{\"siteCollectionId\":999}}";
            var r = await kit.Service.ImportAsync(json, "test");
            Assert.Equal(201, r.HttpStatus);
            Assert.Null(r.Value!.Exhibition.CollectionId);
            Assert.Equal(ExhibitionStatuses.Draft, r.Value.Exhibition.Status);

            await kit.ImportDedicatedAsync("EXPO-Y", Horizons);
            var updated = await kit.Service.ImportAsync(json.Replace("EXPO-X", "EXPO-Y"), "test");
            Assert.Equal(200, updated.HttpStatus);
            Assert.Equal(Horizons, updated.Value!.Exhibition.CollectionId);

            var otherDefault = "{\"exhibitionId\":\"EXPO-DEFAUT-02\",\"isDefault\":true,\"coordinateSystem\":{\"unit\":\"m\"}}";
            Assert.Equal(ExhibitionErrors.DefaultExists, (await kit.Service.ImportAsync(otherDefault, "test")).Code);
            Assert.Equal(400, (await kit.Service.ImportAsync("{\"exhibitionId\":\"E\",\"coordinateSystem\":{\"unit\":\"cm\"}}", "test")).HttpStatus);
        }

        [Fact]
        public async Task Publier_deux_fois_et_retirer_deux_fois_ne_change_rien_la_seconde_fois()
        {
            var kit = new ExhibitionTestKit();
            var id = await kit.ImportDefaultAsync();
            Assert.True((await kit.Service.PublishAsync(id, "test")).Value!.Changed);
            var publishedAt = kit.Repo.Rows[0].PublishedAt;
            Assert.False((await kit.Service.PublishAsync(id, "test")).Value!.Changed);
            Assert.Equal(publishedAt, kit.Repo.Rows[0].PublishedAt);
            Assert.True((await kit.Service.WithdrawAsync(id, "test")).Value!.Changed);
            Assert.False((await kit.Service.WithdrawAsync(id, "test")).Value!.Changed);
            Assert.Equal(ExhibitionStatuses.Withdrawn, kit.Repo.Rows[0].Status);
        }

        [Fact]
        public async Task Deuxieme_dediee_publiee_409_exposition_deja_publiee()
        {
            var kit = new ExhibitionTestKit();
            var a = await kit.ImportDedicatedAsync("EXPO-A", Horizons);
            var b = await kit.ImportDedicatedAsync("EXPO-B", Horizons);
            Assert.True((await kit.Service.PublishAsync(a, "test")).Ok);
            var r = await kit.Service.PublishAsync(b, "test");
            Assert.Equal(409, r.HttpStatus);
            Assert.Equal(ExhibitionErrors.AlreadyPublished, r.Code);
            Assert.Equal(ExhibitionStatuses.Draft, kit.Repo.Rows.Single(x => x.Id == b).Status);
        }

        [Fact]
        public async Task Retirer_un_brouillon_409()
        {
            var kit = new ExhibitionTestKit();
            var r = await kit.Service.WithdrawAsync(await kit.ImportDefaultAsync(), "t");
            Assert.Equal((409, ExhibitionErrors.ForbiddenTransition), (r.HttpStatus, r.Code));
            Assert.Equal(ExhibitionStatuses.Draft, kit.Repo.Rows[0].Status);
        }

        [Fact]
        public async Task Rattacher_le_defaut_refuse_et_titre_modifie()
        {
            var kit = new ExhibitionTestKit();
            var id = await kit.ImportDefaultAsync();
            var refused = await kit.Service.UpdateAsync(id, new UpdateExhibitionRequest(Title("L'Hémicycle"), Horizons, null), "t");
            Assert.Equal(ExhibitionErrors.DefaultHasNoCollection, refused.Code);

            var ok = await kit.Service.UpdateAsync(id, new UpdateExhibitionRequest(Title("L'Hémicycle"), null,
                JsonNode.Parse("{\"wood\":\"NOYER\"}")!.AsObject()), "t");
            Assert.True(ok.Ok, ok.Message);
            Assert.Equal("L'Hémicycle", ok.Value!.Title!["fr"]!.GetValue<string>());
            Assert.Equal("NOYER", ok.Value.Settings!["wood"]!.GetValue<string>());
        }

        private static JsonObject Title(string fr) => new() { ["fr"] = fr };

        // ------------------------------------------------------------------ réglages par collection

        [Fact]
        public async Task Reglages_de_collection_valides_enregistres_et_fusionnes_dans_la_reponse_publique()
        {
            var kit = new ExhibitionTestKit();
            await kit.Service.PublishAsync(await kit.ImportDefaultAsync(), "test");

            var saved = await kit.Service.SaveCollectionSettingsAsync(Horizons,
                JsonNode.Parse("{\"plaster\":\"CHAUX_ARDOISE\",\"artLightTemperature_K\":3000,\"featuredArtwork\":103}")!.AsObject(), "t");
            Assert.True(saved.Ok, saved.Message);

            var settings = (await kit.Service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Settings;
            Assert.Equal("CHAUX_ARDOISE", settings["plaster"]!.GetValue<string>());
            Assert.Equal(3000, settings["artLightTemperature_K"]!.GetValue<int>());
            Assert.Equal(103, settings["featuredArtwork"]!.GetValue<int>());
            Assert.Equal("CHENE_NATUREL", settings["wood"]!.GetValue<string>());   // valeur par défaut du JSON
        }

        [Theory]
        [InlineData("{\"plaster\":\"ROSE\"}")]
        [InlineData("{\"artLightTemperature_K\":5000}")]
        [InlineData("{\"featuredArtwork\":102}")]   // brouillon
        [InlineData("{\"featuredArtwork\":201}")]   // œuvre d'une autre collection
        [InlineData("{\"frame\":\"NOIR\"}")]        // liste à relever
        public async Task Reglages_hors_liste_400(string json)
        {
            var kit = new ExhibitionTestKit();
            await kit.ImportDefaultAsync();
            var r = await kit.Service.SaveCollectionSettingsAsync(Horizons, JsonNode.Parse(json)!.AsObject(), "t");
            Assert.Equal(400, r.HttpStatus);
            Assert.Equal(ExhibitionErrors.InvalidSettings, r.Code);
            Assert.Empty(kit.Repo.Settings);
        }

        [Fact]
        public async Task Oeuvre_signature_depubliee_jamais_exposee()
        {
            var kit = new ExhibitionTestKit();
            await kit.Service.PublishAsync(await kit.ImportDefaultAsync(), "test");
            await kit.Service.SaveCollectionSettingsAsync(Horizons, JsonNode.Parse("{\"featuredArtwork\":103}")!.AsObject(), "t");
            kit.Artworks.Single(a => a.Id == 103).IsPublished = false;
            Assert.Null((await kit.Service.ResolveForCollectionAsync("horizons")).Value!.Exhibition.Settings["featuredArtwork"]);
        }

        // ------------------------------------------------------------------ liste admin

        [Fact]
        public async Task Liste_admin_dit_pour_chaque_collection_dediee_defaut_ou_aucune_avec_la_raison()
        {
            var kit = new ExhibitionTestKit();
            await kit.Service.PublishAsync(await kit.ImportDefaultAsync(), "test");
            var list = await kit.Service.ListAsync();
            Assert.Single(list.Exhibitions);
            Assert.Equal("default", list.Collections.Single(c => c.CollectionId == Horizons).Exhibition);
            var alluvions = list.Collections.Single(c => c.CollectionId == Alluvions);
            Assert.Equal("none", alluvions.Exhibition);
            Assert.Contains("moins de 2", alluvions.Reason);

            await kit.Service.PublishAsync(await kit.ImportDedicatedAsync("EXPO-H", Horizons), "t");
            var h = (await kit.Service.ListAsync()).Collections.Single(c => c.CollectionId == Horizons);
            Assert.Equal(("dedicated", "EXPO-H"), (h.Exhibition, h.Code));
        }

        // ------------------------------------------------------------------ données de départ

        [Fact]
        public async Task Demarrage_importe_l_hemicycle_en_brouillon_une_seule_fois()
        {
            var kit = new ExhibitionTestKit();
            Assert.True(await kit.Service.EnsureDefaultAsync(DefaultJson));
            Assert.False(await kit.Service.EnsureDefaultAsync(DefaultJson.Replace("0.1.0", "9.9.9")));   // jamais réécrit
            var row = Assert.Single(kit.Repo.Rows);
            Assert.Equal(("EXPO-DEFAUT-01", true, ExhibitionStatuses.Draft, SceneKinds.Procedural, (int?)null),
                (row.Code, row.IsDefault, row.Status, row.SceneKind, row.CollectionId));
            Assert.StartsWith("0.1.0", row.ConfigVersion);
        }
    }

    /// <summary>Droit « expositions » exigé sur TOUT l'admin des expositions ; l'endpoint public est anonyme.</summary>
    public class ExhibitionPermissionTests
    {
        private static IEnumerable<MethodInfo> Actions() => typeof(ExhibitionsController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Any());

        [Fact]
        public void Chaque_endpoint_admin_exige_le_role_admin_et_le_droit_expositions()
        {
            var admin = Actions().Where(m => m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>()
                .Any(h => h.Template!.StartsWith("api/admin/"))).ToList();
            Assert.Equal(13, admin.Count);   // + POST / DELETE …/scene (E4), + aperçu et choix de l'exposition d'une collection, + DELETE (suppression)
            foreach (var m in admin)
            {
                Assert.Contains(m.GetCustomAttributes<AuthorizeAttribute>(), a => a.Roles == Roles.Admin);
                Assert.Equal(new[] { AdminPermissions.Expositions }, m.GetCustomAttribute<RequirePermissionAttribute>()!.Permissions);
                Assert.Null(m.GetCustomAttribute<AllowAnonymousAttribute>());
            }
        }

        [Fact]
        public void Endpoint_public_anonyme()
        {
            var pub = Actions().Single(m => m.Name == nameof(ExhibitionsController.GetForCollection));
            Assert.NotNull(pub.GetCustomAttribute<AllowAnonymousAttribute>());
            Assert.Null(pub.GetCustomAttribute<RequirePermissionAttribute>());
        }

        [Fact]
        public void Droit_expositions_connu_et_donne_par_defaut_a_l_administrateur()
        {
            Assert.True(AdminPermissions.IsKnown("expositions"));
            Assert.Contains("expositions", SystemRoles.EffectivePermissions(SystemRoles.Admin, null));
            Assert.DoesNotContain("expositions", SystemRoles.EffectivePermissions(SystemRoles.Admin, "collections,oeuvres"));
        }

        private static async Task<IActionResult?> RunFilter(ClaimsPrincipal user, AccessProfile? profile)
        {
            var reader = new Mock<IAdminAccessReader>();
            reader.Setup(r => r.GetProfileAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>())).ReturnsAsync(profile);
            var http = new DefaultHttpContext
            {
                User = user,
                RequestServices = new ServiceCollection().AddSingleton(reader.Object).BuildServiceProvider(),
            };
            var ctx = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>());
            await new RequirePermissionAttribute(AdminPermissions.Expositions).OnAuthorizationAsync(ctx);
            return ctx.Result;
        }

        private static ClaimsPrincipal Connected() => new(new ClaimsIdentity(new[] { new Claim("sub", "u1") }, "test"));

        [Fact]
        public async Task Anonyme_401()
            => Assert.IsType<ChallengeResult>(await RunFilter(new ClaimsPrincipal(new ClaimsIdentity()), null));

        [Fact]
        public async Task Admin_sans_le_droit_expositions_403_droit_manquant()
        {
            var profile = AccessProfile.Create("u1", null, false, 3, "Catalogue", null, "collections,oeuvres");
            var result = Assert.IsType<ObjectResult>(await RunFilter(Connected(), profile));
            Assert.Equal(403, result.StatusCode);
            Assert.Contains(RequirePermissionAttribute.MissingCode, JsonSerializer.Serialize(result.Value));
        }

        [Fact]
        public async Task Admin_avec_le_droit_expositions_passe()
            => Assert.Null(await RunFilter(Connected(), AccessProfile.Create("u1", null, false, 3, "Expos", null, "expositions")));
    }
}
