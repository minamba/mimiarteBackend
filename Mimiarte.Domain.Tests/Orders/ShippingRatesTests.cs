using Mimiarte.Domain.Orders;

namespace Mimiarte.Domain.Tests.Orders
{
    /// <summary>Tarifs de livraison par pays et palier, grilles Printumo, mise à jour hebdomadaire (23/12/2026).</summary>
    public class ShippingRatesTests
    {
        // Extraits réels des grilles publiques Printumo du 23/12/2026 (toile non encadrée, papier encadré).
        public const string CanvasCsv = """
Aspect ratio,Size,Destination,Area,First item (EUR),Each additional item (EUR),Note
4:3,40 x 30 cm / 16 x 12″,European Union,,€8.00,€2.67,
4:3,40 x 30 cm / 16 x 12″,Switzerland,,€10.99,€3.66,
4:3,40 x 30 cm / 16 x 12″,United States,,€15.92,€5.31,
4:3,40 x 30 cm / 16 x 12″,Canada,Toronto Area,€18.50,€6.17,
4:3,40 x 30 cm / 16 x 12″,Canada,Rest of Canada,€24.00,€8.00,
4:3,40 x 30 cm / 16 x 12″,Hong Kong,,€101.00,€33.67,
3:2,90 x 60 cm / 36 x 24″,European Union,,€39.99,€13.33,
3:2,90 x 60 cm / 36 x 24″,Switzerland,,€39.90,€13.30,
3:2,90 x 60 cm / 36 x 24″,United States,,€33.45,€11.15,
3:2,90 x 60 cm / 36 x 24″,Canada,Rest of Canada,€71.00,€23.67,
""";
        public const string PaperFramedCsv = """
Aspect ratio,Size,Destination,Area,First item (EUR),Each additional item (EUR),Note
Portrait,29.7 x 21 cm / 11 x 8″ (A4),France,,€8.99,€4.50,
Portrait,29.7 x 21 cm / 11 x 8″ (A4),Germany,,€8.99,€4.50,
Portrait,29.7 x 21 cm / 11 x 8″ (A4),Monaco,,€9.49,€4.75,
Portrait,29.7 x 21 cm / 11 x 8″ (A4),Switzerland,,€11.99,€6.00,"Note, avec virgule"
""";

        private static readonly string[] Site = { "FR", "DE", "MC", "CH", "US", "CA" };

        private static PrintumoShippingParse ParseFixtures() => PrintumoShippingCsv.Parse(new[]
        {
            new PrintumoShippingFile("toile", false, CanvasCsv),
            new PrintumoShippingFile("papier", true, PaperFramedCsv),
        }, Site);

        [Theory]
        [InlineData("toile", 40, false, ShippingTiers.ToileS)]
        [InlineData("toile", 50, true, ShippingTiers.ToileS)]
        [InlineData("toile", 80, false, ShippingTiers.ToileM)]
        [InlineData("toile", 90, false, ShippingTiers.ToileL)]
        [InlineData("papier", 140, false, ShippingTiers.Papier)]
        [InlineData("papier", 40, true, ShippingTiers.CadreT1)]
        [InlineData("papier", 60, true, ShippingTiers.CadreT2)]
        [InlineData("papier", 90, true, ShippingTiers.CadreT3)]
        [InlineData("papier", 100, true, ShippingTiers.CadreT4)]
        public void Palier_selon_support_taille_et_cadre(string support, double cm, bool framed, string tier)
            => Assert.Equal(tier, ShippingTiers.For(support, cm, framed));

        [Fact]
        public void Ligne_de_commande_aucun_cadre_et_taille_illisible()
        {
            Assert.Equal(ShippingTiers.Papier, ShippingTiers.ForLine("papier", "70x50", "aucun"));
            Assert.Equal(ShippingTiers.CadreT3, ShippingTiers.ForLine("papier", "70x50", "noir"));
            Assert.Null(ShippingTiers.ForLine("papier", "grand", "noir"));
        }

        [Theory]
        [InlineData(1099, ShippingRuleKinds.Offerte, 5, 100, 0)]
        [InlineData(1099, ShippingRuleKinds.MargeEuros, 0, 100, 1100)]
        [InlineData(1099, ShippingRuleKinds.MargeEuros, 2, 0, 1299)]
        [InlineData(1000, ShippingRuleKinds.MargePourcent, 10, 0, 1100)]
        [InlineData(1001, ShippingRuleKinds.MargePourcent, 10, 50, 1150)]
        [InlineData(500, ShippingRuleKinds.MargeEuros, -10, 0, 0)]
        public void Prix_client_cout_plus_regle(int cost, string kind, double value, int round, int expected)
            => Assert.Equal(expected, ShippingPricing.ClientCents(cost, kind, (decimal)value, round));

        [Fact]
        public void Prix_saisi_a_la_main_devient_la_regle()
        {
            var r = new ShippingRate { Country = "CH", Tier = ShippingTiers.ToileM, CostCents = 3990, CostAdditionalCents = 1330 };
            ShippingPricing.SetManualPrice(r, 4190);
            Assert.Equal(4190, r.PriceCents);
            Assert.Equal(ShippingRuleKinds.MargeEuros, r.RuleKind);
            Assert.Equal(2m, r.RuleValue);
            // le coût monte : la marge de Min's est gardée
            r.CostCents = 4100; ShippingPricing.Reprice(r);
            Assert.Equal(4300, r.PriceCents);
        }

        [Theory]
        [InlineData("marge-euros", 0, 0, 3, 7, -1, "positif")]
        [InlineData("inconnue", 0, 0, 3, 7, null, "Règle")]
        [InlineData("marge-euros", 0, 0, 7, 3, null, "Délai")]
        [InlineData("marge-pourcent", 900, 0, 3, 7, null, "%")]
        public void Saisies_invalides_refusees(string kind, double value, int round, int min, int max, int? price, string contains)
            => Assert.Contains(contains, ShippingPricing.Validate(kind, (decimal)value, round, min, max, price));

        [Fact]
        public void Csv_reel_lu_par_pays_et_palier_le_plus_cher_garde()
        {
            var p = ParseFixtures();
            Assert.Null(p.Error);
            var c = p.Costs.ToDictionary(x => (x.Country, x.Tier));
            Assert.Equal(800, c[("FR", ShippingTiers.ToileS)].FirstCents);          // « European Union » → FR
            Assert.Equal(3999, c[("DE", ShippingTiers.ToileL)].FirstCents);
            Assert.Equal(2400, c[("CA", ShippingTiers.ToileS)].FirstCents);         // zone la plus chère du Canada
            Assert.Equal(800, c[("CA", ShippingTiers.ToileS)].AdditionalCents);
            Assert.Equal(1199, c[("CH", ShippingTiers.CadreT1)].FirstCents);        // note entre guillemets avec virgule
            Assert.False(c.ContainsKey(("MC", ShippingTiers.ToileS)));              // Printumo ne livre pas la toile à Monaco
            Assert.True(c.ContainsKey(("MC", ShippingTiers.CadreT1)));
            Assert.Equal(new[] { "HK" }, p.IgnoredDestinations);                    // hors liste du site
        }

        [Theory]
        [InlineData("Size,Destination,Price\n40 x 30,France,8.00", "en-tête")]
        [InlineData(PrintumoShippingCsv.ExpectedHeader + "\n4:3,40 x 30 cm,France,,huit euros,€2.67,", "montant")]
        [InlineData(PrintumoShippingCsv.ExpectedHeader + "\n4:3,quarante,France,,€8.00,€2.67,", "taille")]
        [InlineData(PrintumoShippingCsv.ExpectedHeader + "\n4:3,40 x 30 cm,France,€8.00", "colonnes")]
        [InlineData("", "vide")]
        public void Format_inattendu_erreur_et_aucun_cout(string csv, string contains)
        {
            var p = PrintumoShippingCsv.Parse(new[] { new PrintumoShippingFile("toile", false, CanvasCsv), new PrintumoShippingFile("papier", true, csv) }, Site);
            Assert.Contains(contains, p.Error);
            Assert.Empty(p.Costs);
        }

        private static List<ShippingRate> Current()
            => ParseFixtures().Costs.Select(c => ShippingImportPlanner.NewRate(c, DateTime.UnixEpoch, "test")).ToList();

        private static List<ShippingCost> With(IEnumerable<ShippingRate> rates, Func<ShippingRate, ShippingCost?> change)
            => rates.Select(r => change(r)).Where(c => c != null).Select(c => c!).ToList();

        [Fact]
        public void Nouvelle_ligne_regle_par_defaut_offerte_UE_et_Monaco_sinon_cout_arrondi()
        {
            var rates = Current().ToDictionary(r => (r.Country, r.Tier));
            Assert.Equal(0, rates[("FR", ShippingTiers.ToileS)].PriceCents);
            Assert.Equal(0, rates[("MC", ShippingTiers.CadreT1)].PriceCents);
            Assert.False(rates[("DE", ShippingTiers.ToileS)].DutiesNotice);
            Assert.Equal(1100, rates[("CH", ShippingTiers.ToileS)].PriceCents);   // 10,99 → 11 €
            Assert.True(rates[("US", ShippingTiers.ToileS)].DutiesNotice);
        }

        [Fact]
        public void Auto_sans_changement_rien_a_faire()
        {
            var cur = Current();
            var plan = ShippingImportPlanner.Plan(cur, ParseFixtures().Costs, automatic: true);
            Assert.All(plan, l => Assert.Equal(ShippingChangeKind.Unchanged, l.Kind));
            var (_, changes) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "auto", "auto");
            Assert.Empty(changes);
            Assert.Null(ShippingAlertText.Build(plan, null, "lundi 06:00", "https://site.test/admin/livraison"));
        }

        [Fact]
        public void Auto_petite_hausse_appliquee_grosse_hausse_retenue()
        {
            var cur = Current();
            var costs = With(cur, r => r switch
            {
                { Country: "CH", Tier: ShippingTiers.ToileL } => new ShippingCost(r.Country, r.Tier, 4190, r.CostAdditionalCents),   // +5 %
                { Country: "US", Tier: ShippingTiers.ToileL } => new ShippingCost(r.Country, r.Tier, 4200, r.CostAdditionalCents),   // +25,6 %
                _ => new ShippingCost(r.Country, r.Tier, r.CostCents, r.CostAdditionalCents),
            });
            var plan = ShippingImportPlanner.Plan(cur, costs, automatic: true);
            var (rates, changes) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "auto", "auto");
            var byKey = rates.ToDictionary(r => (r.Country, r.Tier));
            Assert.Equal(4190, byKey[("CH", ShippingTiers.ToileL)].CostCents);
            Assert.Equal(4200, byKey[("CH", ShippingTiers.ToileL)].PriceCents);
            var us = byKey[("US", ShippingTiers.ToileL)];
            Assert.Equal(3345, us.CostCents);                       // inchangé
            Assert.Equal(4200, us.PendingCostCents);                // à valider
            Assert.Contains("20 %", us.PendingReason);
            Assert.Contains(changes, c => c.Country == "CH" && c.Field == "prix client");
            var text = ShippingAlertText.Build(plan, null, "lundi 06:00", "https://site.test/admin/livraison")!;
            Assert.Contains("1 ligne appliquée", text);
            Assert.Contains("1 à valider", text);
            Assert.Contains("https://site.test/admin/livraison", text);

            // Min's valide : le coût retenu s'applique
            ShippingImportPlanner.ResolvePending(us, accept: true, DateTime.UtcNow, "mins");
            Assert.Equal(4200, us.CostCents);
            Assert.Null(us.PendingReason);
        }

        [Fact]
        public void Auto_pays_nouveau_ou_retire_mis_a_valider()
        {
            var cur = Current().Where(r => r.Country != "US").ToList();        // US inconnu → nouveau
            var costs = ParseFixtures().Costs.Where(c => c.Country != "CH").ToList();   // CH absent → retiré
            var plan = ShippingImportPlanner.Plan(cur, costs, automatic: true);
            Assert.All(plan.Where(l => l.Kind is ShippingChangeKind.New or ShippingChangeKind.Removed), l => Assert.True(l.Held));
            var (rates, _) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "auto", "auto");
            Assert.All(rates.Where(r => r.Country == "US"), r => Assert.False(r.Enabled));
            Assert.All(rates.Where(r => r.Country == "CH"), r => { Assert.True(r.Enabled); Assert.NotNull(r.PendingReason); });
        }

        [Fact]
        public void Bouton_applique_tout_y_compris_nouveau_et_retire()
        {
            var cur = Current().Where(r => r.Country != "US").ToList();
            var costs = ParseFixtures().Costs.Where(c => c.Country != "CH").ToList();
            var plan = ShippingImportPlanner.Plan(cur, costs, automatic: false);
            Assert.DoesNotContain(plan, l => l.Held);
            var (rates, _) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "mins", "bouton");
            Assert.All(rates.Where(r => r.Country == "US"), r => Assert.True(r.Enabled));
            Assert.All(rates.Where(r => r.Country == "CH"), r => Assert.False(r.Enabled));
        }

        [Fact]
        public void Pays_offert_jamais_rendu_payant_par_une_hausse()
        {
            var cur = Current();
            var costs = With(cur, r => new ShippingCost(r.Country, r.Tier, r.CostCents + 500, r.CostAdditionalCents + 100));
            var plan = ShippingImportPlanner.Plan(cur, costs, automatic: true);
            var (rates, _) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "auto", "auto");
            Assert.All(rates.Where(r => ShippingImportPlanner.EuAndMonaco.Contains(r.Country)), r =>
            {
                Assert.Equal(0, r.PriceCents);
                Assert.Equal(0, r.AdditionalPriceCents);
            });
        }

        [Fact]
        public void Erreur_de_chargement_message_aucun_prix_modifie()
        {
            var text = ShippingAlertText.Build(Array.Empty<ShippingPlanLine>(), "Format inattendu", "lundi 06:00", "https://site.test/admin/livraison")!;
            Assert.StartsWith("⚠️ Chargement des tarifs Printumo échoué", text);
            Assert.Contains("aucun prix modifié", text);
        }

        [Fact]
        public void Devis_premier_exemplaire_le_plus_cher_puis_exemplaires_en_plus()
        {
            var rates = Current();
            var q = ShippingRateQuote.Quote(rates, "US", new[]
            {
                new ShippingLine("toile", "40x30", "aucun", 2),
                new ShippingLine("toile", "90x60", "aucun", 1),
            });
            Assert.True(q.Available);
            // L : 33,45 → 34 € ; S en plus : 5,31 → 6 € ×2
            Assert.Equal(3400 + 600 * 2, q.FeeCents);
            Assert.True(q.DutiesNotice);
        }

        [Fact]
        public void Devis_toile_vers_Monaco_refusee_papier_accepte()
        {
            var rates = Current();
            var canvas = ShippingRateQuote.Quote(rates, "MC", new[] { new ShippingLine("toile", "40x30", "aucun", 1) });
            Assert.False(canvas.Available);
            Assert.Contains("Monaco", canvas.Error);
            var paper = ShippingRateQuote.Quote(rates, "mc", new[] { new ShippingLine("papier", "29.7x21", "noir", 1) });
            Assert.True(paper.Available);
            Assert.Equal(0, paper.FeeCents);
        }

        [Fact]
        public void Devis_pays_desactive_ou_palier_absent_refuse()
        {
            var rates = Current();
            foreach (var r in rates.Where(r => r.Country == "CH")) r.Enabled = false;
            Assert.False(ShippingRateQuote.Quote(rates, "CH", new[] { new ShippingLine("toile", "40x30", "aucun", 1) }).Available);
            var noTier = ShippingRateQuote.Quote(rates, "US", new[] { new ShippingLine("papier", "70x50", "aucun", 1) });
            Assert.False(noTier.Available);
            Assert.Contains("Papier roulé", noTier.Error);
        }
    }
}
