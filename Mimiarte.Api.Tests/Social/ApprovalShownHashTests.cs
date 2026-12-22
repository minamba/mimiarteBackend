using System.Text.Json;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Services.Social;
using Mimiarte.Domain.Social;
using Xunit;

namespace Mimiarte.Api.Tests.Social
{
    /// <summary>Raccourcis des tests : Min's valide le contenu qu'il voit (empreinte relue juste avant, comme le front).</summary>
    public static class ApprovalTestKit
    {
        public static async Task<string?> ShownHashAsync(this SocialPlanningService svc, int id) =>
            (await svc.GetAsync(id, default))?.ContentHash();

        public static async Task<ServiceResult<SocialPost>> ApproveShownAsync(this SocialPlanningService svc, int id, string by) =>
            await svc.ApproveAsync(id, by, await svc.ShownHashAsync(id), default);
    }

    /// <summary>
    /// Remarque d'Omar (22/12) : « Approuver » doit porter sur le contenu VU. Le front renvoie l'empreinte affichée
    /// (contentHash de la fiche) ; le back refuse (ETAT_CHANGE) si le contenu a changé entre l'affichage et le clic.
    /// </summary>
    public class ApprovalShownHashTests
    {
        private readonly Clock _clock = new();
        private readonly InMemorySocialPostStore _store = new();
        private SocialPlanningService Svc() => new(_store, Opt.Of(), _clock.Fn);
        private DateTime Demain(int h = 18) => SocialRules.UtcToParis(_clock.Now).Date.AddDays(1).AddHours(h);

        private SocialPostInput Prevu(string caption = "Alluvions") =>
            new(SocialPostKind.Reel, Demain(), 12, new[] { "https://mimiarte.com/media/r.mp4" }, caption, "#art",
                SocialNetworks.Instagram, "Reel Alluvions");

        private async Task<int> PostPrevu(SocialPlanningService svc)
        {
            var id = (await svc.CreateAsync(Prevu(), "slimane", default)).Value!.Id;
            Assert.True((await svc.SubmitAsync(id, "slimane", default)).Ok);
            return id;
        }

        [Fact]
        public async Task Approbation_d_un_contenu_modifie_entre_temps_refusee()
        {
            var svc = Svc();
            var id = await PostPrevu(svc);
            var shown = await svc.ShownHashAsync(id);          // la fiche affichée chez Min's
            var edit = await svc.UpdateAsync(id, Prevu("Légende changée par un autre"), "slimane", default);
            Assert.True(edit.Ok, edit.Message);
            Assert.Equal(SocialPostStatus.PendingApproval, edit.Value!.Status); // toujours « Prévu » : seul l'état ne suffit pas

            var r = await svc.ApproveAsync(id, "mins", shown, default);

            Assert.False(r.Ok);
            Assert.Equal("ETAT_CHANGE", r.Code);
            Assert.Equal("Le contenu a changé depuis son affichage : recharge la fiche et relis-le avant de valider.", r.Message);
            var stored = (await svc.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.PendingApproval, stored.Status);
            Assert.Null(stored.ApprovedHash); Assert.Null(stored.ApprovedBy); Assert.Null(stored.ApprovedAtUtc);
            Assert.DoesNotContain(await svc.EventsAsync(id, default), e => e.Detail.StartsWith("Prête"));
        }

        [Fact]
        public async Task Bouton_Pret_de_la_fiche_refuse_aussi_une_empreinte_perimee()
        {
            var svc = Svc();
            var id = await PostPrevu(svc);
            var shown = await svc.ShownHashAsync(id);
            await svc.UpdateAsync(id, Prevu("Autre"), "slimane", default);
            var r = await svc.SetStatusAsync(id, SocialPostStatus.Approved, "mins", true, null, null, shown, default);
            Assert.Equal("ETAT_CHANGE", r.Code);
            Assert.Null((await svc.GetAsync(id, default))!.ApprovedHash);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task Sans_empreinte_affichee_rien_n_est_valide(string? shown)
        {
            var svc = Svc();
            var id = await PostPrevu(svc);
            var r = await svc.ApproveAsync(id, "mins", shown, default);
            Assert.Equal("EMPREINTE_MANQUANTE", r.Code);
            Assert.Equal(SocialPostStatus.PendingApproval, (await svc.GetAsync(id, default))!.Status);
        }

        [Fact]
        public async Task Empreinte_affichee_juste_validation_de_ce_contenu_la()
        {
            var svc = Svc();
            var id = await PostPrevu(svc);
            var shown = await svc.ShownHashAsync(id);
            var r = await svc.ApproveAsync(id, "mins", shown!.ToUpperInvariant(), default); // hexadécimal : casse indifférente
            Assert.True(r.Ok, r.Message);
            Assert.Equal(SocialPostStatus.Approved, r.Value!.Status);
            Assert.Equal(shown, r.Value.ApprovedHash);
        }

        [Fact]
        public async Task Heure_deplacee_entre_temps_hors_empreinte_validation_acceptee()
        {
            var svc = Svc();
            var id = await PostPrevu(svc);
            var shown = await svc.ShownHashAsync(id);
            Assert.True((await svc.MoveAsync(id, Demain(21), "slimane", default)).Ok);
            Assert.True((await svc.ApproveAsync(id, "mins", shown, default)).Ok);
        }

        [Fact]
        public async Task La_fiche_renvoyee_au_front_porte_l_empreinte_du_contenu()
        {
            var svc = Svc();
            var id = await PostPrevu(svc);
            var post = (await svc.GetAsync(id, default))!;
            var json = JsonSerializer.SerializeToElement(SocialController.ToDto(post),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(post.ContentHash(), json.GetProperty("contentHash").GetString());
        }
    }
}
