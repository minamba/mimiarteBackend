using Mimiarte.Domain.Promotions;
using Xunit;

namespace Mimiarte.Domain.Tests.Promotions
{
    /// <summary>Cartes des listes (« à partir de » remisé, prix barré légal de la variante retenue) et mention par langue.</summary>
    public class PromotionCardsAndMentionsTests
    {
        private static AppliedDiscount D(decimal original, decimal price, decimal? reference = null)
            => new(1, "Offre d’hiver", original, price, reference, null, false, "Hiver",
                new Dictionary<string, string> { ["en"] = "Winter offer" });

        // ------------------------------------------------------------------ cartes

        [Fact]
        public void Carte_prix_de_la_variante_remisee_la_moins_chere()
        {
            var card = PromotionRules.CardPrice(new (decimal, AppliedDiscount?)[] { (109m, D(109m, 87.2m)), (89m, D(89m, 71.2m)), (150m, null) });
            Assert.NotNull(card);
            Assert.Equal(71.2m, card!.Price);
            Assert.Null(card.ReferencePrice);   // pas d'historique de 30 jours : pas de prix barré
        }

        [Fact]
        public void Carte_prix_barre_seulement_celui_de_la_variante_retenue()
        {
            var card = PromotionRules.CardPrice(new (decimal, AppliedDiscount?)[] { (109m, D(109m, 87.2m, 109m)), (89m, D(89m, 71.2m)) });
            Assert.Equal(71.2m, card!.Price);
            Assert.Null(card.ReferencePrice);   // le prix barré de la variante à 87,20 n'est pas repris
            var legal = PromotionRules.CardPrice(new (decimal, AppliedDiscount?)[] { (89m, D(89m, 71.2m, 89m)) });
            Assert.Equal(89m, legal!.ReferencePrice);
        }

        [Fact]
        public void Carte_variante_non_remisee_moins_chere_garde_le_prix_normal()
        {
            // Une offre sur la toile seulement : le papier à 49 € reste le « à partir de » ; la carte ne montre pas d'offre.
            Assert.Null(PromotionRules.CardPrice(new (decimal, AppliedDiscount?)[] { (109m, D(109m, 87.2m)), (49m, null) }));
        }

        [Fact]
        public void Carte_egalite_la_variante_remisee_l_emporte()
        {
            var card = PromotionRules.CardPrice(new (decimal, AppliedDiscount?)[] { (71.2m, null), (89m, D(89m, 71.2m)) });
            Assert.Equal(71.2m, card!.Price);
        }

        [Fact]
        public void Carte_sans_offre_ni_prix()
        {
            Assert.Null(PromotionRules.CardPrice(Array.Empty<(decimal, AppliedDiscount?)>()));
            Assert.Null(PromotionRules.CardPrice(new (decimal, AppliedDiscount?)[] { (109m, null), (89m, null) }));
            Assert.Null(PromotionRules.CardPrice(new (decimal, AppliedDiscount?)[] { (0m, null) }));
        }

        // ------------------------------------------------------------------ mention par langue

        [Theory]
        [InlineData("en", "Winter offer")]
        [InlineData("de", "Offre d’hiver")]   // pas saisie
        [InlineData("fr", "Offre d’hiver")]
        [InlineData(null, "Offre d’hiver")]
        public void Mention_par_langue_vide_egale_francais(string? lang, string expected)
            => Assert.Equal(expected, D(109m, 87.2m).MentionIn(lang));

        [Fact]
        public void Mention_blanche_repli_francais()
            => Assert.Equal("Offre", PromotionRules.MentionFor("Offre", new Dictionary<string, string> { ["de"] = "   " }, "de"));

        [Fact]
        public void Apply_transmet_nom_et_mentions_de_l_offre()
        {
            var mentions = new Dictionary<string, string> { ["de"] = "Winterangebot" };
            var offer = new PromoOffer(3, "Hiver interne", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, Array.Empty<string>(),
                null, null, true, false, DateTime.UtcNow.AddDays(-1), mentions);
            var d = PromotionRules.Apply(new[] { offer }, new PromoLine(7, 3, "toile", "40x30"), 109m, DateTime.UtcNow, Array.Empty<PricePoint>());
            Assert.Equal("Hiver interne", d!.OfferName);
            Assert.Equal("Winterangebot", d.MentionIn("de"));
        }

        [Fact]
        public void Mention_traduite_trop_longue_refusee()
        {
            var offer = new PromoOffer(3, "Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Site, Array.Empty<string>(),
                null, null, true, false, null, new Dictionary<string, string> { ["en"] = new string('x', 61) });
            Assert.Equal("La mention (EN) dépasse 60 caractères.", PromotionRules.Validate(offer));
            Assert.Null(PromotionRules.Validate(offer with { Mentions = new Dictionary<string, string> { ["en"] = new string('x', 60) } }));
        }
    }
}
