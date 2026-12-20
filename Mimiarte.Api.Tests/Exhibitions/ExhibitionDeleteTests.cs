using Mimiarte.Domain.Exhibitions;
using Xunit;
using static Mimiarte.Api.Tests.Exhibitions.ExhibitionTestKit;

namespace Mimiarte.Api.Tests.Exhibitions
{
    /// <summary>
    /// Suppression d'une exposition (demande de l'utilisateur, 20/12/2026) : brouillon ou retirée seulement ; jamais une
    /// exposition publiée (la retirer d'abord) ni l'exposition par défaut ; les collections qui l'avaient choisie
    /// repassent en « Automatique ».
    /// </summary>
    public class ExhibitionDeleteTests
    {
        [Fact]
        public async Task Un_brouillon_se_supprime_et_les_collections_qui_l_avaient_choisie_repassent_en_automatique()
        {
            var kit = new ExhibitionTestKit();
            await kit.ImportDefaultAsync();
            var id = await kit.ImportDedicatedAsync("EXPO-HBL-01", Horizons);
            Assert.True((await kit.Service.SetCollectionExhibitionAsync(Alluvions, id, "test")).Ok);

            var r = await kit.Service.DeleteAsync(id, "test");

            Assert.Equal(200, r.HttpStatus);
            Assert.Null(await kit.Repo.GetByIdAsync(id));
            Assert.Null(kit.Repo.Settings[Alluvions].ExhibitionId);
            Assert.Equal(404, (await kit.Service.DeleteAsync(id, "test")).HttpStatus);
        }

        [Fact]
        public async Task Une_exposition_publiee_se_retire_avant_d_etre_supprimee()
        {
            var kit = new ExhibitionTestKit();
            await kit.ImportDefaultAsync();
            var id = await kit.ImportDedicatedAsync("EXPO-ALV-01", Horizons);
            Assert.True((await kit.Service.PublishAsync(id, "test")).Ok);

            var refused = await kit.Service.DeleteAsync(id, "test");
            Assert.Equal(409, refused.HttpStatus);
            Assert.Equal(ExhibitionErrors.ForbiddenTransition, refused.Code);
            Assert.Contains("retirez-la d'abord", refused.Message);
            Assert.NotNull(await kit.Repo.GetByIdAsync(id));

            Assert.True((await kit.Service.WithdrawAsync(id, "test")).Ok);
            Assert.Equal(200, (await kit.Service.DeleteAsync(id, "test")).HttpStatus);
        }

        [Fact]
        public async Task L_exposition_par_defaut_ne_se_supprime_jamais()
        {
            var kit = new ExhibitionTestKit();
            var id = await kit.ImportDefaultAsync();
            var r = await kit.Service.DeleteAsync(id, "test");
            Assert.Equal(409, r.HttpStatus);
            Assert.NotNull(await kit.Repo.GetByIdAsync(id));
        }
    }
}
