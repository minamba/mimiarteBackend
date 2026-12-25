using Mimiarte.Domain.Pricing;
using Xunit;

namespace Mimiarte.Domain.Tests.Pricing
{
    /// <summary>
    /// Supplément de passe-partout de la grille (défaut du 25/12/2026 : papier 50x50 noir + passe-partout à 289 € au lieu de 259 €).
    /// Décision de Min's (terminal, 25/12/2026 05:10, « texte oui pour le passe partout ») : 259 € pour les 4 cadres si la marge reste positive.
    /// </summary>
    public class OfferMatSurchargeTests
    {
        [Fact]
        public void Passe_partout_sans_cout_en_plus_ne_coute_rien()
            => Assert.Equal(0m, PriceLadderPricing.MatSurcharge(5419, 5419, 2.5m, 0.20m));

        [Fact]
        public void Passe_partout_moins_cher_ne_donne_jamais_un_supplement_negatif()
            => Assert.Equal(0m, PriceLadderPricing.MatSurcharge(5000, 5419, 2.5m, 0.20m));

        [Fact]
        public void Un_cout_en_plus_devient_une_option_du_moteur_en_dizaines()
        {
            // 10 € HT × 2,5 × 1,2 = 30 € : le prix de la grille (fini en 9) reste fini en 9.
            Assert.Equal(30m, PriceLadderPricing.MatSurcharge(6419, 5419, 2.5m, 0.20m));
            // 1 € HT × 2,5 × 1,2 = 3 € : arrondi à la dizaine la plus proche = 0 (comme le RoundTo9 du moteur).
            Assert.Equal(0m, PriceLadderPricing.MatSurcharge(5519, 5419, 2.5m, 0.20m));
        }

        [Fact]
        public void Le_supplement_ne_depend_que_des_couts_pas_du_prix_releve_par_le_plancher()
        {
            // Même coût pour la version de base (159 €, non relevée) et le passe-partout (189 €, relevé au plancher) : 0 €.
            var grille = PriceLadderSeed.Entries(DateTime.UnixEpoch);
            var mat = PriceLadderPricing.MatSurcharge(5419, 5419, 2.5m, 0.20m);
            Assert.Equal(259m, PriceLadderPricing.DisplayPriceFor(PriceLadderSnapshot.Of(grille), "1:1", "papier", "noir", "50x50", mat, () => 189m));
            Assert.Equal(259m, PriceLadderPricing.OrderPriceFor(PriceLadderSnapshot.Of(grille), "1:1", "papier", "noir", "50x50", mat, () => 189m));
        }

        [Theory]
        [InlineData("noir")]
        [InlineData("chene")]
        [InlineData("blanc")]
        [InlineData("chene-fonce")]
        public void Chiffrage_259_euros_papier_50x50_avec_passe_partout_marge_positive_et_au_dessus_de_50_pourcent(string frame)
        {
            // Coût payé de l'échelle (collections/prix-r064/echelle-premium.md) : 65,03 € = (production + port France) HT × 1,20,
            // le même pour les 4 cadres ; le passe-partout n'ajoute aucun coût dans la table PrintCost du site.
            var fees = MarginFees.Standard;
            var grille = PriceLadderSeed.Entries(DateTime.UnixEpoch);
            var prix = PriceLadderPricing.DisplayPriceFor(PriceLadderSnapshot.Of(grille), "1:1", "papier", frame, "50x50", 0m, () => 0m);
            Assert.Equal(259m, prix);
            var marge = MarginFloor.Margin(prix, 65.03m, fees);
            Assert.Equal(157.98m, Math.Round(marge, 2));                   // 259 − 31,86 − 3,89 − 0,25 − 65,03
            Assert.True(MarginFloor.Rate(prix, 65.03m, fees) > 0.60m);     // 61,0 %
            Assert.Equal(189, MarginFloor.MinPrice(65.03m, fees));         // plancher 50 % : le 189 € vu dans le moteur
        }
    }
}
