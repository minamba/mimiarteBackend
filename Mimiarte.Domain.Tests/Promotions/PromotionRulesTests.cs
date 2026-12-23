using Mimiarte.Domain.Promotions;
using Xunit;

namespace Mimiarte.Domain.Tests.Promotions
{
    public class PromotionRulesTests
    {
        private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        private static readonly PromoLine Line = new(ArtworkId: 7, CollectionId: 3, Support: "toile", Size: "40x30");

        private static PromoOffer Offer(int id = 1, string kind = DiscountKinds.Percent, decimal value = 20m, string target = OfferTargets.Site,
            IReadOnlyList<string>? keys = null, DateTime? starts = null, DateTime? ends = null, bool enabled = true, bool countdown = false,
            DateTime? activated = null)
            => new(id, "Hiver", "Offre d’hiver", kind, value, target, keys ?? Array.Empty<string>(), starts, ends, enabled, countdown,
                activated ?? Now.AddDays(-1));

        // ------------------------------------------------------------------ remise

        [Theory]
        [InlineData(DiscountKinds.Percent, 20, 109, 87.20)]
        [InlineData(DiscountKinds.Percent, 15, 89, 75.65)]     // 75,65 pile
        [InlineData(DiscountKinds.Percent, 33.33, 100, 66.67)] // arrondi au centime
        [InlineData(DiscountKinds.Amount, 10, 109, 99)]
        public void Prix_remise(string kind, decimal value, decimal price, decimal expected)
            => Assert.Equal(expected, PromotionRules.DiscountedPrice(price, Offer(kind: kind, value: value)));

        [Fact]
        public void Remise_en_euros_plus_grande_que_le_prix_ne_s_applique_pas()
        {
            Assert.Null(PromotionRules.DiscountedPrice(30m, Offer(kind: DiscountKinds.Amount, value: 30m)));
            Assert.Null(PromotionRules.DiscountedPrice(30m, Offer(kind: DiscountKinds.Amount, value: 29.01m)));   // 0,99 € < 1 €
            Assert.Equal(1m, PromotionRules.DiscountedPrice(30m, Offer(kind: DiscountKinds.Amount, value: 29m)));
        }

        // ------------------------------------------------------------------ dates

        [Fact]
        public void Offre_active_seulement_dans_ses_dates_et_interrupteur_allume()
        {
            Assert.True(PromotionRules.IsActive(Offer(), Now));
            Assert.False(PromotionRules.IsActive(Offer(enabled: false), Now));
            Assert.True(PromotionRules.IsActive(Offer(starts: Now), Now));                 // début pile : active
            Assert.False(PromotionRules.IsActive(Offer(starts: Now.AddSeconds(1)), Now));
            Assert.False(PromotionRules.IsActive(Offer(ends: Now), Now));                  // fin pile : terminée
            Assert.True(PromotionRules.IsActive(Offer(ends: Now.AddSeconds(1)), Now));
        }

        // ------------------------------------------------------------------ cible

        [Theory]
        [InlineData(OfferTargets.Site, "", true)]
        [InlineData(OfferTargets.Collections, "3", true)]
        [InlineData(OfferTargets.Collections, "4", false)]
        [InlineData(OfferTargets.Artworks, "7", true)]
        [InlineData(OfferTargets.Artworks, "70", false)]
        [InlineData(OfferTargets.Supports, "toile", true)]
        [InlineData(OfferTargets.Supports, "papier", false)]
        [InlineData(OfferTargets.Sizes, "40x30", true)]
        [InlineData(OfferTargets.Sizes, "40x300", false)]
        public void Cible_de_l_offre(string target, string key, bool expected)
            => Assert.Equal(expected, PromotionRules.Targets(Offer(target: target, keys: key == "" ? null : new[] { key }), Line));

        [Fact]
        public void Une_seule_offre_par_article_la_plus_avantageuse()
        {
            var offers = new[]
            {
                Offer(id: 1, value: 10m),
                Offer(id: 2, kind: DiscountKinds.Amount, value: 30m, target: OfferTargets.Collections, keys: new[] { "3" }),   // 79 €
                Offer(id: 3, value: 50m, enabled: false),
                Offer(id: 4, value: 40m, target: OfferTargets.Collections, keys: new[] { "9" }),
            };
            var best = PromotionRules.Best(offers, Line, 109m, Now);
            Assert.Equal(2, best!.Value.Offer.Id);
            Assert.Equal(79m, best.Value.Price);
        }

        // ------------------------------------------------------------------ prix de référence (Omnibus, 30 jours)

        [Fact]
        public void Prix_barre_est_le_plus_bas_des_30_jours_avant_la_remise()
        {
            var start = Now;
            var history = new[]
            {
                new PricePoint(start.AddDays(-60), 120m),
                new PricePoint(start.AddDays(-20), 99m),   // baisse dans la fenêtre : c'est le prix de référence
                new PricePoint(start.AddDays(-5), 109m),
            };
            Assert.Equal(99m, PromotionRules.ReferencePrice(history, start));
        }

        [Fact]
        public void Prix_en_vigueur_au_debut_de_la_fenetre_compte()
        {
            var start = Now;
            var history = new[] { new PricePoint(start.AddDays(-40), 95m), new PricePoint(start.AddDays(-10), 109m) };
            Assert.Equal(95m, PromotionRules.ReferencePrice(history, start));   // 95 € valait encore jusqu'à J-10
        }

        [Fact]
        public void Historique_trop_court_pas_de_prix_barre()
        {
            var start = Now;
            Assert.Null(PromotionRules.ReferencePrice(new[] { new PricePoint(start.AddDays(-29), 109m) }, start));
            Assert.Null(PromotionRules.ReferencePrice(Array.Empty<PricePoint>(), start));
            Assert.Equal(109m, PromotionRules.ReferencePrice(new[] { new PricePoint(start.AddDays(-30), 109m) }, start));   // 30 jours pile
        }

        [Fact]
        public void Releve_apres_le_debut_de_la_remise_ignore()
        {
            var start = Now.AddDays(-2);
            var history = new[] { new PricePoint(start.AddDays(-31), 109m), new PricePoint(start.AddDays(1), 87.2m) };
            Assert.Equal(109m, PromotionRules.ReferencePrice(history, start));
        }

        [Fact]
        public void Apply_sans_historique_garde_la_remise_sans_prix_barre()
        {
            var applied = PromotionRules.Apply(new[] { Offer() }, Line, 109m, Now, Array.Empty<PricePoint>());
            Assert.Equal(87.2m, applied!.Price);
            Assert.Null(applied.ReferencePrice);
            Assert.Equal("Offre d’hiver", applied.Mention);
        }

        [Fact]
        public void Apply_reference_inferieure_au_nouveau_prix_aucun_prix_barre()
        {
            // Prix monté de 80 à 109 il y a 10 jours : -10 % donne 98,10 €, plus cher que 80 € : pas de « fausse remise ».
            var history = new[] { new PricePoint(Now.AddDays(-60), 80m), new PricePoint(Now.AddDays(-11), 109m) };
            var applied = PromotionRules.Apply(new[] { Offer(value: 10m) }, Line, 109m, Now, history);
            Assert.Equal(98.1m, applied!.Price);
            Assert.Null(applied.ReferencePrice);
        }

        [Fact]
        public void Apply_avec_historique_complet_donne_le_prix_barre()
        {
            var history = new[] { new PricePoint(Now.AddDays(-90), 109m) };
            var applied = PromotionRules.Apply(new[] { Offer() }, Line, 109m, Now, history);
            Assert.Equal(109m, applied!.ReferencePrice);
        }

        [Fact]
        public void Debut_de_remise_est_la_plus_tardive_des_deux_dates()
        {
            Assert.Equal(Now, PromotionRules.DiscountStart(Offer(starts: Now, activated: Now.AddDays(-3))));
            Assert.Equal(Now, PromotionRules.DiscountStart(Offer(starts: Now.AddDays(-3), activated: Now)));
        }

        // ------------------------------------------------------------------ saisie

        [Fact]
        public void Compte_a_rebours_exige_une_date_de_fin()
        {
            Assert.NotNull(PromotionRules.Validate(Offer(countdown: true)));
            Assert.Null(PromotionRules.Validate(Offer(countdown: true, ends: Now.AddDays(3))));
        }

        [Fact]
        public void Saisies_refusees()
        {
            Assert.NotNull(PromotionRules.Validate(Offer(value: 0m)));
            Assert.NotNull(PromotionRules.Validate(Offer(value: 90.01m)));
            Assert.Null(PromotionRules.Validate(Offer(value: 90m)));
            Assert.NotNull(PromotionRules.Validate(Offer(target: OfferTargets.Collections)));       // aucune collection choisie
            Assert.NotNull(PromotionRules.Validate(Offer(starts: Now, ends: Now)));
            Assert.NotNull(PromotionRules.Validate(Offer(kind: "gratuit")));
        }

        // ------------------------------------------------------------------ visuel de l'accueil

        [Fact]
        public void Un_seul_visuel_affiche_et_fin_de_date_rend_le_heros()
        {
            var visuals = new[]
            {
                new PromoVisual(1, IsShown: false, IsVisible: true, null, null),
                new PromoVisual(2, IsShown: true, IsVisible: true, null, Now.AddHours(1)),
            };
            Assert.Equal(2, PromotionRules.ShownVisual(visuals, Now));
            Assert.Null(PromotionRules.ShownVisual(visuals, Now.AddHours(1)));                     // date de fin : héros normal
            Assert.Null(PromotionRules.ShownVisual(new[] { visuals[1] with { IsVisible = false } }, Now));
            Assert.Null(PromotionRules.ShownVisual(new[] { visuals[1] with { StartsAtUtc = Now.AddMinutes(1) } }, Now));
        }

        // ------------------------------------------------------------------ fichiers

        [Fact]
        public void Poids_et_formats_des_fichiers()
        {
            Assert.Null(PromotionRules.CheckMedia(".webp", 600 * 1024, expectVideo: false));
            Assert.NotNull(PromotionRules.CheckMedia(".webp", 600 * 1024 + 1, expectVideo: false));
            Assert.Null(PromotionRules.CheckMedia(".mp4", 4 * 1024 * 1024, expectVideo: true));
            Assert.NotNull(PromotionRules.CheckMedia(".mp4", 4 * 1024 * 1024 + 1, expectVideo: true));
            Assert.NotNull(PromotionRules.CheckMedia(".mp4", 1000, expectVideo: false));
            Assert.NotNull(PromotionRules.CheckMedia(null, 1000, expectVideo: false));
        }

        [Fact]
        public void Type_reel_par_le_contenu()
        {
            Assert.Equal(".jpg", PromotionRules.DetectMedia(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
            Assert.Equal(".mp4", PromotionRules.DetectMedia(new byte[] { 0, 0, 0, 0x20, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D }));
            Assert.Equal(".webm", PromotionRules.DetectMedia(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }));
            Assert.Null(PromotionRules.DetectMedia(new byte[] { 0x3C, 0x73, 0x76, 0x67 }));   // <svg : refusé
        }

        [Fact]
        public void Historique_ne_garde_que_les_changements()
        {
            var last = new Dictionary<string, decimal> { ["toile|40x30|aucun|"] = 109m, ["papier|40x30|noir|"] = 89m };
            var changes = PriceVariant.Changes(last, new[] { ("toile|40x30|aucun|", 109m), ("papier|40x30|noir|", 79m), ("toile|60x45|aucun|", 149m) });
            Assert.Equal(new[] { "papier|40x30|noir|", "toile|60x45|aucun|" }, changes.Select(c => c.Variant));
        }
    }
}
