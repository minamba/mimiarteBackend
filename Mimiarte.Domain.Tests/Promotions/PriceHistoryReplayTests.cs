using Mimiarte.Domain.Promotions;
using Xunit;

namespace Mimiarte.Domain.Tests.Promotions
{
    /// <summary>
    /// Historique du prix pratiqué relevé à CHAQUE changement (correction d'Omar sur 0935) : une promotion de quelques heures
    /// laisse ses deux relevés, datés de son début et de sa fin, même si le relevé se fait après coup.
    /// </summary>
    public class PriceHistoryReplayTests
    {
        private static readonly DateTime T0 = new(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
        private static readonly PromoLine Line = new(7, 3, "toile", "40x30");
        private const string V = "toile|40x30|aucun|";

        private static PromoOffer Offer(int id, decimal percent, DateTime? starts, DateTime? ends, DateTime? activated, bool enabled = true)
            => new(id, $"Offre {id}", $"Offre {id}", DiscountKinds.Percent, percent, OfferTargets.Site, Array.Empty<string>(),
                starts, ends, enabled, false, activated);

        /// <summary>Prix pratiqué d'une variante à 109 € à l'instant t, avec les offres données (le calcul de la vente).</summary>
        private static Func<DateTime, IEnumerable<(string, decimal)>> PriceAt(IReadOnlyList<PromoOffer> offers)
            => t => new[] { (V, PromotionRules.Best(offers, Line, 109m, t)?.Price ?? 109m) };

        /// <summary>Relevés successifs aux instants donnés (comme le service : bornes rejouées puis « maintenant »).</summary>
        private static List<PricePoint> Record(IReadOnlyList<PromoOffer> offers, params DateTime[] runs)
        {
            var history = new List<PricePoint>();
            foreach (var now in runs)
            {
                var last = history.Count == 0 ? new Dictionary<string, PricePoint>() : new Dictionary<string, PricePoint> { [V] = history[^1] };
                var instants = PriceVariant.Instants(offers, now - TimeSpan.FromDays(31), now);
                history.AddRange(PriceVariant.Replay(last, instants, PriceAt(offers)).Select(a => a.Point));
            }
            return history;
        }

        [Fact]
        public void Promo_de_6_h_puis_nouvelle_offre_prix_barre_egal_au_prix_de_la_promo_de_6_h()
        {
            var startA = T0.AddDays(33).AddHours(1);
            var a = Offer(1, 10m, startA, startA.AddHours(6), T0.AddDays(32));          // 98,10 € pendant 6 h
            var startB = T0.AddDays(36);
            var b = Offer(2, 20m, startB, startB.AddDays(7), T0.AddDays(35));            // 87,20 €
            var offers = new[] { a, b };

            // Relevés à l'heure exacte de chaque borne (réveil planifié) + enregistrements des offres.
            var history = Record(offers, T0, T0.AddDays(32), startA, startA.AddHours(6), T0.AddDays(35), startB);
            Assert.Contains(history, p => p.AtUtc == startA && p.Price == 98.10m);
            Assert.Contains(history, p => p.AtUtc == startA.AddHours(6) && p.Price == 109m);

            var applied = PromotionRules.Apply(offers, Line, 109m, startB.AddHours(1), history);
            Assert.Equal(87.20m, applied!.Price);
            Assert.Equal(98.10m, applied.ReferencePrice);   // et non 109 € : la promo de 6 h compte
        }

        [Fact]
        public void Bornes_manquees_API_arretee_rejouees_a_leur_vraie_heure()
        {
            var startA = T0.AddDays(33).AddHours(1);
            var a = Offer(1, 10m, startA, startA.AddHours(6), T0.AddDays(32));
            var startB = T0.AddDays(36);
            var b = Offer(2, 20m, startB, startB.AddDays(7), T0.AddDays(35));
            var offers = new[] { a, b };

            // Un seul relevé après T0, deux jours après la promo de 6 h : ses bornes sont rejouées, datées de leur heure.
            var history = Record(offers, T0, T0.AddDays(35).AddHours(3));
            Assert.Equal(new[] { (T0, 109m), (startA, 98.10m), (startA.AddHours(6), 109m) }, history.Select(p => (p.AtUtc, p.Price)));
            Assert.Equal(98.10m, PromotionRules.Apply(offers, Line, 109m, startB.AddHours(1), history)!.ReferencePrice);
        }

        [Fact]
        public void Releves_repetes_n_ajoutent_rien()
        {
            var startA = T0.AddDays(33);
            var offers = new[] { Offer(1, 10m, startA, startA.AddHours(6), T0.AddDays(32)) };
            var once = Record(offers, T0, T0.AddDays(34));
            var twice = Record(offers, T0, T0.AddDays(34), T0.AddDays(34), T0.AddDays(34).AddMinutes(1));
            Assert.Equal(once, twice);
        }

        [Fact]
        public void Jamais_de_reecriture_du_passe_offre_eteinte_apres_coup()
        {
            var startA = T0.AddDays(33);
            var lit = Offer(1, 10m, startA, startA.AddHours(6), T0.AddDays(32));
            var history = Record(new[] { lit }, T0, startA, startA.AddHours(6));
            // Plus tard l'offre est éteinte : rejouer ses bornes avec son état actuel ne doit rien ajouter avant le dernier relevé.
            var off = lit with { Enabled = false, ActivatedAtUtc = null };
            var last = new Dictionary<string, PricePoint> { [V] = history[^1] };
            var now = startA.AddDays(1);
            var added = PriceVariant.Replay(last, PriceVariant.Instants(new[] { off }, now - TimeSpan.FromDays(31), now), PriceAt(new[] { off }));
            Assert.Empty(added);
        }

        [Fact]
        public void Variante_nouvelle_relevee_seulement_maintenant_pas_dans_le_passe()
        {
            var startA = T0.AddDays(-3);
            var offers = new[] { Offer(1, 10m, startA, startA.AddHours(6), T0.AddDays(-4)) };
            var now = T0;
            var added = PriceVariant.Replay(new Dictionary<string, PricePoint>(), PriceVariant.Instants(offers, now - TimeSpan.FromDays(31), now), PriceAt(offers));
            Assert.Equal(new[] { (now, 109m) }, added.Select(a => (a.Point.AtUtc, a.Point.Price)));
        }

        [Fact]
        public void Instants_tries_bornes_dans_la_fenetre_puis_maintenant()
        {
            var now = T0.AddDays(40);
            var offers = new[]
            {
                Offer(1, 10m, T0.AddDays(35), T0.AddDays(36), T0.AddDays(34)),
                Offer(2, 10m, T0, T0.AddDays(41), T0),            // début hors fenêtre, fin future : ni l'un ni l'autre
            };
            Assert.Equal(new[] { T0.AddDays(34), T0.AddDays(35), T0.AddDays(36), now }, PriceVariant.Instants(offers, now - TimeSpan.FromDays(31), now));
        }

        [Fact]
        public void Prochaine_borne_debut_ou_fin_d_une_offre_allumee()
        {
            var now = T0;
            var offers = new[]
            {
                Offer(1, 10m, T0.AddHours(5), T0.AddHours(11), T0),
                Offer(2, 10m, T0.AddHours(2), T0.AddHours(3), T0, enabled: false),   // éteinte : ignorée
                Offer(3, 10m, T0.AddHours(-1), T0.AddHours(4), T0),
            };
            Assert.Equal(T0.AddHours(4), PriceVariant.NextBoundary(offers, now));
            Assert.Equal(T0.AddHours(5), PriceVariant.NextBoundary(offers, T0.AddHours(4)));
            Assert.Null(PriceVariant.NextBoundary(offers, T0.AddHours(11)));
        }

        [Fact]
        public void Releve_pose_a_l_heure_meme_du_debut_n_est_pas_le_prix_de_reference()
        {
            var start = T0.AddDays(40);
            var history = new[] { new PricePoint(T0, 109m), new PricePoint(start, 87.20m) };
            Assert.Equal(109m, PromotionRules.ReferencePrice(history, start));
        }
    }
}
