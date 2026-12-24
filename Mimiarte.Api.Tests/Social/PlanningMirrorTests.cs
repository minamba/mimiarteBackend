using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Services.Social;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;
using Xunit;

namespace Mimiarte.Api.Tests.Social
{
    /// <summary>Doublure en mémoire de social_planning_mirror (même contrat que PlanningMirrorRepository).</summary>
    public sealed class InMemoryPlanningMirrorStore : IPlanningMirrorStore
    {
        public PlanningMirrorRecord? Current;
        public int Writes;
        public Task<PlanningMirrorRecord?> GetAsync(CancellationToken ct) => Task.FromResult(Current);
        public Task<bool> SaveIfChangedAsync(PlanningMirrorRecord record, CancellationToken ct)
        {
            if (Current?.SourceSha256 == record.SourceSha256) return Task.FromResult(false);
            Current = record; Writes++;
            return Task.FromResult(true);
        }
    }

    public class PlanningMirrorTests
    {
        private const string Sha = "a3f1c2d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
        private const string Key = "cle-de-service-de-test-0123456789abcdef";
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        private static PlanningMirrorChannel Ch(string net, string state = "Programme", string? link = null) =>
            new(net, state, null, null, link, new PlanningMirrorStory("Programme"));

        private static PlanningMirrorItem Item(string id = "f10be6838024", params PlanningMirrorChannel[] chans) =>
            new(id, "2026-12-27T11:00", "Carousel", "Deux silences", null,
                chans.Length > 0 ? chans.ToList() : new List<PlanningMirrorChannel> { Ch("instagram"), Ch("facebook") });

        private static PlanningMirrorSnapshot Snap(string sha = Sha, params PlanningMirrorItem[] items) =>
            new(sha, new DateTime(2026, 12, 24, 17, 0, 0, DateTimeKind.Utc), items.Length > 0 ? items.ToList() : new List<PlanningMirrorItem> { Item() });

        // ---------------------------------------------------------------- règles

        [Fact]
        public void Image_valide_acceptee() => Assert.Empty(PlanningMirrorRules.Validate(Snap()));

        [Fact]
        public void Image_reelle_du_24_12_envoyee_par_synchro_planning_py_acceptee()
        {
            // Sortie de « synchro-planning.py essai » sur le vrai planning.json (18 publications, Japon compris).
            var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Social", "Fixtures", "planning-miroir-20261224.json"));
            var s = JsonSerializer.Deserialize<PlanningMirrorSnapshot>(json, Web)!;
            Assert.Empty(PlanningMirrorRules.Validate(s));
            Assert.Equal(18, s.Items!.Count);
            Assert.All(s.Items, i => Assert.Equal(new[] { "instagram", "facebook" }, i.Channels.Select(c => c.Network)));
            Assert.Contains(s.Items, i => i.ScheduledAtParis == "2026-12-27T11:00");
            var bougies = s.Items.Single(i => i.Reference == "ABL-004");
            Assert.Equal("1519782831218497_122104424691589717", bougies.Channels.Single(c => c.Network == "facebook").MediaId);
            Assert.All(bougies.Channels, c => Assert.Equal("Publie", c.Story!.State));
        }

        [Theory]
        [InlineData("javascript:alert(1)")]
        [InlineData("http://www.instagram.com/p/x/")]
        [InlineData("https://evil.example/p/x/")]
        [InlineData("https://www.instagram.com.evil.example/p/")]
        [InlineData("https://user@www.facebook.com/x")]
        [InlineData("https://www.facebook.com:8443/x")]
        public void Lien_hors_https_instagram_facebook_refuse(string link) =>
            Assert.Contains(PlanningMirrorRules.Validate(Snap(Sha, Item("a", Ch("instagram", "Publie", link)))), e => e.Contains("lien refusé"));

        [Fact]
        public void Liens_instagram_et_facebook_acceptes() => Assert.Empty(PlanningMirrorRules.Validate(Snap(Sha,
            Item("a", Ch("instagram", "Publie", "https://www.instagram.com/p/DhVGlGlG5WB/"),
                Ch("facebook", "Publie", "https://www.facebook.com/122104424847589717/posts/122104424691589717")))));

        [Theory]
        [InlineData("ABC")]
        [InlineData("A3F1C2D4E5F60718293A4B5C6D7E8F90A1B2C3D4E5F60718293A4B5C6D7E8F90")]
        public void Empreinte_invalide_refusee(string sha) => Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(sha)));

        [Fact]
        public void Etats_reseaux_ids_dates_controles()
        {
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a", Ch("instagram", "Brouillon")))));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a", Ch("tiktok")))));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a", Ch("instagram"), Ch("instagram")))));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a"), Item("a"))));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a b"))));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a") with { ScheduledAtParis = "27/12/2026 11:00" })));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a") with { Kind = "Tweet" })));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a", Ch("instagram") with { Story = new("Brouillon") }))));
            Assert.NotEmpty(PlanningMirrorRules.Validate(Snap(Sha, Item("a", Ch("instagram") with { MediaId = "<script>" }))));
            Assert.NotEmpty(PlanningMirrorRules.Validate(new PlanningMirrorSnapshot(Sha, null, null)));
            Assert.NotEmpty(PlanningMirrorRules.Validate(null));
        }

        [Fact]
        public void Planning_vide_accepte() => Assert.Empty(PlanningMirrorRules.Validate(new PlanningMirrorSnapshot(Sha, null, new())));

        // ---------------------------------------------------------------- service

        [Fact]
        public async Task Meme_empreinte_rien_ecrit_idempotent()
        {
            var store = new InMemoryPlanningMirrorStore();
            var svc = new PlanningMirrorService(store);
            var a = await svc.PutAsync(Snap(), default);
            var b = await svc.PutAsync(Snap(), default);
            Assert.True(a.Ok && a.Changed);
            Assert.True(b.Ok); Assert.False(b.Changed);
            Assert.Equal(1, store.Writes);
            Assert.Equal(Sha, b.Record!.SourceSha256);
        }

        [Fact]
        public async Task Nouvelle_empreinte_remplace_toute_l_image()
        {
            var store = new InMemoryPlanningMirrorStore();
            var svc = new PlanningMirrorService(store);
            await svc.PutAsync(Snap(Sha, Item("a"), Item("b")), default);
            var r = await svc.PutAsync(Snap(new string('b', 64), Item("b")), default);  // « a » annulé et retiré
            Assert.True(r.Changed);
            Assert.Equal(new[] { "b" }, store.Current!.Items.Select(i => i.Id));
        }

        [Fact]
        public async Task Image_invalide_refusee_l_ecran_garde_la_precedente()
        {
            var store = new InMemoryPlanningMirrorStore();
            var svc = new PlanningMirrorService(store);
            await svc.PutAsync(Snap(), default);
            var r = await svc.PutAsync(Snap(new string('c', 64), Item("a", Ch("instagram", "Inconnu"))), default);
            Assert.False(r.Ok);
            Assert.Equal("MIROIR_INVALIDE", r.Code);
            Assert.Equal(Sha, store.Current!.SourceSha256);
            Assert.Equal(1, store.Writes);
        }

        // ---------------------------------------------------------------- API de service (clé)

        private static SocialPlanningMirrorServiceController Service(InMemoryPlanningMirrorStore store, string? presented)
        {
            var c = new SocialPlanningMirrorServiceController(new PlanningMirrorService(store),
                Options.Create(new SocialServiceKeyOptions { Key = Key }));
            var http = new DefaultHttpContext();
            if (presented is not null) http.Request.Headers[SocialServiceController.Header] = presented;
            c.ControllerContext = new ControllerContext { HttpContext = http };
            return c;
        }

        [Theory]
        [InlineData(null)]
        [InlineData("mauvaise-cle-mauvaise-cle-mauvaise-cle")]
        public async Task Sans_la_bonne_cle_401_et_rien_ecrit(string? presented)
        {
            var store = new InMemoryPlanningMirrorStore();
            Assert.IsType<UnauthorizedObjectResult>(await Service(store, presented).Put(Snap()));
            Assert.IsType<UnauthorizedObjectResult>(await Service(store, presented).Get());
            Assert.Equal(0, store.Writes);
        }

        [Fact]
        public async Task Avec_la_cle_put_puis_get_rend_la_meme_image()
        {
            var store = new InMemoryPlanningMirrorStore();
            var put = Assert.IsType<OkObjectResult>(await Service(store, Key).Put(Snap()));
            Assert.Contains("\"changed\":true", JsonSerializer.Serialize(put.Value, Web));
            var again = Assert.IsType<OkObjectResult>(await Service(store, Key).Put(Snap()));
            Assert.Contains("\"changed\":false", JsonSerializer.Serialize(again.Value, Web));
            var get = Assert.IsType<OkObjectResult>(await Service(store, Key).Get());
            var json = JsonSerializer.Serialize(get.Value, Web);
            Assert.Contains("\"synced\":true", json);
            Assert.Contains("\"network\":\"facebook\"", json);
            Assert.Contains(Sha, json);
        }

        [Fact]
        public async Task Image_invalide_400_avec_le_detail()
        {
            var bad = Assert.IsType<BadRequestObjectResult>(await Service(new(), Key).Put(Snap("x")));
            Assert.Contains("MIROIR_INVALIDE", JsonSerializer.Serialize(bad.Value, Web));
        }

        [Fact]
        public async Task Admin_sans_image_synced_false_liste_vide()
        {
            var c = new SocialPlanningMirrorController(new PlanningMirrorService(new InMemoryPlanningMirrorStore()))
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            var json = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(await c.Get()).Value, Web);
            Assert.Contains("\"synced\":false", json);
            Assert.Contains("\"items\":[]", json);
        }

        [Fact]
        public void Aucune_route_du_lot_ne_touche_aux_fiches_ni_a_la_publication()
        {
            // Le lot n'expose que trois routes planning-mirror (GET admin, GET et PUT service).
            var routes = new[] { typeof(SocialPlanningMirrorController), typeof(SocialPlanningMirrorServiceController) }
                .SelectMany(t => t.GetMethods())
                .SelectMany(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), false)
                    .Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>())
                .Select(a => $"{string.Join(",", a.HttpMethods)} {a.Template}").OrderBy(x => x).ToList();
            Assert.Equal(new[] { "GET api/admin/social/planning-mirror", "GET api/service/social/planning-mirror",
                "PUT api/service/social/planning-mirror" }, routes);
        }
    }
}
