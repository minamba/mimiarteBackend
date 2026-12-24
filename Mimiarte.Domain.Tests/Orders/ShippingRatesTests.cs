using Mimiarte.Domain.Orders;

namespace Mimiarte.Domain.Tests.Orders
{
    /// <summary>
    /// Tarifs de livraison par pays et par TAILLE VENDUE (correction Omar du 23/12/2026), lus dans les grilles Printumo
    /// COMPLÈTES du 23/12/2026 (Orders/Fixtures, 4 fichiers publics, non réduits), mise à jour hebdomadaire et garde-fous.
    /// </summary>
    public class ShippingRatesTests
    {
        private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Orders", "Fixtures", $"printumo-port-{name}-20261223.csv"));

        private static readonly PrintumoShippingFile[] RealFiles =
        {
            new("toile", false, Fixture("canvas-false")),
            new("toile", true, Fixture("canvas-true")),
            new("papier", false, Fixture("paper-false")),
            new("papier", true, Fixture("paper-true")),
        };

        /// <summary>Pays du site : zones, UE + Monaco et pays hors UE des grilles Printumo (OrderOptions.Countries(), lot du 24/12/2026).</summary>
        private static readonly string[] Site = ShippingRules.AcceptedCountries(ShippingRules.DefaultZones).ToArray();

        /// <summary>Tailles vendues (Fulfillment:Printumo:Supports de appsettings.example.json, 23/12/2026).</summary>
        public static readonly string[] SoldPaper =
        {
            "14.8x10.5", "21x14.8", "30.5x20.3", "29.7x21", "40x30", "40.6x30.5", "42x29.7", "40x40", "50x40", "59.4x42", "50x50",
            "61x45.7", "70x50", "70x70", "84.1x59.4", "91.4x61", "100x70", "100x100", "140x100",
        };
        /// <summary>Tailles vendues absentes des grilles de port Printumo du 23/12/2026 (vérifié dans les 4 CSV).</summary>
        private static readonly string[] AbsentFromGrids = { "60x45", "14.8x10.5", "40x40" };   // toile 60×45 ; papier A6 et 40×40

        public static readonly string[] SoldCanvas =
        {
            "20x20", "25x20", "30x20", "30x30", "40x30", "50x25", "45x30", "50x40", "55x40", "60x40", "50x50", "60x45", "65x50", "70x50",
            "80x45", "75x50", "70x55", "75x60", "85x55", "80x60", "70x70", "100x50", "90x60", "90x65", "90x70", "80x80", "120x60", "105x70",
            "100x75", "105x75", "100x80", "125x65", "120x70", "120x80", "100x100", "150x75", "125x90", "125x100", "140x100", "120x120",
            "140x105", "165x90", "150x100", "150x120", "135x135", "160x115", "165x120", "180x125",
        };

        private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Sold = new Dictionary<string, IReadOnlySet<string>>
        {
            ["papier"] = new HashSet<string>(SoldPaper), ["toile"] = new HashSet<string>(SoldCanvas),
        };

        private static PrintumoShippingParse ParseReal() => PrintumoShippingCsv.Parse(RealFiles, Site, Sold);

        private static Dictionary<(string, string), ShippingCost> RealCosts() => ParseReal().Costs.ToDictionary(c => (c.Country, c.Tier));

        private static List<ShippingRate> Current()
            => ParseReal().Costs.Select(c => ShippingImportPlanner.NewRate(c, DateTime.UnixEpoch, "test")).ToList();

        private static List<ShippingCost> With(IEnumerable<ShippingRate> rates, Func<ShippingRate, ShippingCost?> change)
            => rates.Select(r => change(r)).Where(c => c != null).Select(c => c!).ToList();

        // ------------------------------------------------------------------ clés

        [Theory]
        [InlineData("toile", "70x50", "aucun", "toile-70x50")]
        [InlineData("toile", "50x70", "noir", "toile-cadre-70x50")]
        [InlineData("papier", "84.1x59.4", "", "papier-84.1x59.4")]
        [InlineData("papier", "70x50", "chene", "papier-cadre-70x50")]
        [InlineData("Toile", "100x80", null, "toile-100x80")]
        public void Cle_une_taille_vendue_support_et_cadre(string support, string size, string? frame, string key)
            => Assert.Equal(key, ShippingTiers.ForLine(support, size, frame));

        [Fact]
        public void Cle_illisible_libelle_et_longueur_en_base()
        {
            Assert.Null(ShippingTiers.ForLine("papier", "grand", "noir"));
            Assert.Equal("Toile encadrée 70 × 50 cm", ShippingTiers.Label("toile-cadre-70x50"));
            Assert.Equal("Papier roulé 84.1 × 59.4 cm", ShippingTiers.Label("papier-84.1x59.4"));
            Assert.Equal(ShippingTiers.PapierCadre, ShippingTiers.Family("papier-cadre-84.1x59.4"));
            // colonne tier = 40 caractères : la clé la plus longue possible tient
            Assert.All(ParseReal().Costs, c => Assert.True(c.Tier.Length <= 40, c.Tier));
        }

        // ------------------------------------------------------------------ grilles réelles complètes

        [Fact]
        public void Grilles_reelles_completes_lues_sans_erreur_tous_les_pays_et_toutes_les_tailles()
        {
            var p = ParseReal();
            Assert.Null(p.Error);
            var c = RealCosts();
            foreach (var cc in new[] { "FR", "DE", "CH", "NO", "GB", "US", "CA", "AU" })
            {
                foreach (var size in SoldCanvas.Except(AbsentFromGrids))
                {
                    Assert.True(c.ContainsKey((cc, $"toile-{size}")), $"{cc} toile {size}");
                    Assert.True(c.ContainsKey((cc, $"toile-cadre-{size}")), $"{cc} toile encadrée {size}");
                }
                foreach (var size in SoldPaper.Except(AbsentFromGrids))
                {
                    Assert.True(c.ContainsKey((cc, $"papier-{size}")), $"{cc} papier {size}");
                    Assert.True(c.ContainsKey((cc, $"papier-cadre-{size}")), $"{cc} papier encadré {size}");
                }
            }
            // 55 pays (lot « livraison monde », 24/12/2026) : 27 de l'UE (Malte comprise, B013) + Monaco (papier seul)
            // + 6 hors UE d'avant + 21 hors UE ouverts par ce lot. Toile : UE sans Malte (groupe « European Union » de Printumo,
            // 26 pays) + 6 + 14 (AE BH HK IL KR KW MY NZ OM QA SA SG TH TR).
            // Papier roulé : UE + MC + 6 + 9 (AD AE GI IM IS LI ME NZ SM) ; papier encadré : UE + MC + 6 + 7 (sans IM ni NZ).
            Assert.Equal(55, p.Costs.Select(x => x.Country).Distinct().Count());
            // toile 60 × 45, papier A6 et papier 40 × 40 : vendus mais absents des 4 grilles Printumo du 23/12 → aucun tarif
            // NZ et IM : 12 tarifs de moins (2 toiles × 2 et 7 papiers pour NZ, 1 papier pour IM) absents de LEUR grille (voir LivraisonMondeTests) → pas de tarif, non livrables.
            Assert.Equal((SoldCanvas.Length - 1) * 2 * (26 + 6 + 14) + (SoldPaper.Length - 2) * ((28 + 6 + 9) + (28 + 6 + 7)) - 12, p.Costs.Count);
            Assert.DoesNotContain(p.Costs, x => x.Tier.EndsWith("-60x45") || x.Tier.EndsWith("-14.8x10.5") || x.Tier.EndsWith("-40x40"));
            foreach (var s in AbsentFromGrids) Assert.Contains(p.Notes, n => n.Contains(s) && n.Contains("aucun tarif"));
            Assert.Empty(p.IgnoredDestinations);    // les 21 « Destinations Printumo ignorées » de l'admin sont lues
            Assert.Contains(p.Costs, x => x.Country == "MT");
        }

        // Les trois exemples d'Omar : un coût PAR TAILLE, plus « la taille la plus chère du palier ».
        [Theory]
        [InlineData("US", "toile-100x80", 3345, 1115)]     // était facturé 295 € (palier L)
        [InlineData("US", "toile-150x120", 29500, 9833)]
        [InlineData("US", "toile-50x50", 1592, 531)]       // palier US propre à Printumo : même prix de 20x20 à 50x50
        [InlineData("US", "toile-20x20", 1592, 531)]
        [InlineData("CA", "toile-100x80", 7100, 2367)]     // Canada : zone la plus chère (Rest of Canada), Toronto 33 €
        [InlineData("CH", "toile-65x50", 1099, 366)]       // était facturé 39,90 € (palier M)
        [InlineData("FR", "toile-40x30", 800, 267)]        // « European Union » → chaque pays de l'UE
        [InlineData("CH", "papier-cadre-29.7x21", 1199, 600)]
        public void Cout_par_taille_lu_dans_les_vraies_grilles(string country, string tier, int first, int additional)
        {
            var c = RealCosts()[(country, tier)];
            Assert.Equal(first, c.FirstCents);
            Assert.Equal(additional, c.AdditionalCents);
        }

        [Fact]
        public void Toile_nue_et_toile_encadree_ont_chacune_leur_cout()
        {
            var c = RealCosts();
            Assert.Equal(638, c[("AU", "toile-30x30")].FirstCents);
            Assert.Equal(776, c[("AU", "toile-cadre-30x30")].FirstCents);
        }

        [Fact]
        public void Papier_exemplaire_en_plus_a_0_euro_accepte()
        {
            var c = RealCosts()[("US", "papier-29.7x21")];
            Assert.Equal(1299, c.FirstCents);
            Assert.Equal(0, c.AdditionalCents);
        }

        [Fact]
        public void Taille_vendue_absente_de_la_grille_reste_sans_tarif_et_le_dit()
        {
            var p = ParseReal();
            // A6 (14,8 × 10,5) est vendu mais absent des grilles papier : aucun coût inventé (Min's, 23/12 16:54), signalé.
            Assert.DoesNotContain(p.Costs, x => x.Tier == "papier-14.8x10.5" || x.Tier == "papier-cadre-14.8x10.5");
            Assert.Contains(p.Costs, x => x.Country == "US" && x.Tier == "papier-21x14.8");   // le A5 garde son vrai coût
            Assert.Contains(p.Notes, n => n.Contains("14.8x10.5") && n.Contains("aucun tarif"));
            Assert.DoesNotContain(p.Notes, n => n.Contains("coût du"));
        }

        [Fact]
        public void A6_sans_tarif_offert_dans_l_UE_et_a_Monaco_non_livrable_hors_UE()
        {
            var rates = Current();
            var a6 = new[] { new ShippingLine("papier", "14.8x10.5", "aucun", 2) };
            foreach (var cc in new[] { "FR", "DE", "MC" })
            {
                var q = ShippingRateQuote.Quote(rates, cc, a6);
                Assert.True(q.Available, cc);
                Assert.Equal(0, q.FeeCents);
                Assert.Equal((3, 8), (q.MinDays, q.MaxDays));
                Assert.False(q.DutiesNotice);
            }
            foreach (var cc in new[] { "US", "CH", "GB" })
            {
                var q = ShippingRateQuote.Quote(rates, cc, a6);
                Assert.False(q.Available, cc);
                Assert.Contains("n'est pas livrable", q.Error);
            }
            // avec une autre œuvre du panier, les frais sont ceux de l'autre œuvre (FR : 0 €)
            var mix = ShippingRateQuote.Quote(rates, "FR", new[] { a6[0], new ShippingLine("toile", "40x30", "aucun", 1) });
            Assert.True(mix.Available);
            Assert.Equal(0, mix.FeeCents);
            // une taille connue des grilles mais désactivée pour un pays UE reste refusée (pas d'ouverture par la bande)
            var off = rates.Select(r => r.Clone()).ToList();
            off.Single(r => r.Country == "FR" && r.Tier == "papier-21x14.8").Enabled = false;
            Assert.False(ShippingRateQuote.Quote(off, "FR", new[] { new ShippingLine("papier", "21x14.8", "aucun", 1) }).Available);
        }

        [Fact]
        public void Monaco_papier_seul()
        {
            var c = RealCosts();
            Assert.DoesNotContain(c.Keys, k => k.Item1 == "MC" && ShippingTiers.IsCanvas(k.Item2));
            Assert.Equal(949, c[("MC", "papier-29.7x21")].FirstCents);
        }

        [Theory]
        [InlineData("Size,Destination,Price\n40 x 30,France,8.00", "en-tête")]
        [InlineData(PrintumoShippingCsv.ExpectedHeader + "\n4:3,40 x 30 cm,France,,huit euros,€2.67,", "montant")]
        [InlineData(PrintumoShippingCsv.ExpectedHeader + "\n4:3,quarante,France,,€8.00,€2.67,", "taille")]
        [InlineData(PrintumoShippingCsv.ExpectedHeader + "\n4:3,40 x 30 cm,France,€8.00", "colonnes")]
        [InlineData("", "vide")]
        public void Format_inattendu_erreur_et_aucun_cout(string csv, string contains)
        {
            var p = PrintumoShippingCsv.Parse(new[] { RealFiles[0], new PrintumoShippingFile("papier", true, csv) }, Site, Sold);
            Assert.Contains(contains, p.Error);
            Assert.Empty(p.Costs);
        }

        // ------------------------------------------------------------------ prix client

        [Theory]
        [InlineData(1099, ShippingRuleKinds.Offerte, 5, 100, 0, 0)]
        [InlineData(1099, ShippingRuleKinds.MargeEuros, 0, 100, 0, 1100)]
        [InlineData(1099, ShippingRuleKinds.MargeEuros, 2, 0, 0, 1299)]
        [InlineData(1000, ShippingRuleKinds.MargePourcent, 10, 0, 0, 1100)]
        [InlineData(1001, ShippingRuleKinds.MargePourcent, 10, 50, 0, 1150)]
        [InlineData(500, ShippingRuleKinds.MargeEuros, -10, 0, 0, 0)]
        // TVA sur les frais de port (Min's, 23/12 16:54) : appliquée APRÈS la règle, AVANT l'arrondi ; « offerte » reste à 0.
        [InlineData(1099, ShippingRuleKinds.Offerte, 5, 100, 0.20, 0)]
        [InlineData(1000, ShippingRuleKinds.MargePourcent, 20, 0, 0.20, 1440)]     // 10 × 1,20 × 1,20
        [InlineData(3345, ShippingRuleKinds.MargePourcent, 20, 100, 0.20, 4900)]   // 33,45 × 1,44 = 48,17 → 49 €
        [InlineData(1099, ShippingRuleKinds.MargeEuros, 2, 0, 0.20, 1559)]         // (10,99 + 2) × 1,20 = 15,588 → 15,59
        [InlineData(1000, ShippingRuleKinds.MargePourcent, 20, 0, 0.055, 1266)]    // autre taux des réglages : 12 × 1,055
        public void Prix_client_cout_plus_regle_puis_TVA(int cost, string kind, double value, int round, double vat, int expected)
            => Assert.Equal(expected, ShippingPricing.ClientCents(cost, kind, (decimal)value, round, (decimal)vat));

        [Fact]
        public void Prix_saisi_a_la_main_devient_la_regle()
        {
            var r = new ShippingRate { Country = "CH", Tier = "toile-70x50", CostCents = 3990, CostAdditionalCents = 1330 };
            ShippingPricing.SetManualPrice(r, 4190, 0m);
            Assert.Equal(4190, r.PriceCents);
            Assert.Equal(ShippingRuleKinds.MargeEuros, r.RuleKind);
            Assert.Equal(2m, r.RuleValue);
            r.CostCents = 4100; ShippingPricing.Reprice(r, 0m);   // le coût monte : la marge de Min's est gardée
            Assert.Equal(4300, r.PriceCents);
        }

        [Fact]
        public void Prix_saisi_a_la_main_est_TTC_la_marge_gardee_est_HT()
        {
            var r = new ShippingRate { Country = "CH", Tier = "toile-70x50", CostCents = 3990, CostAdditionalCents = 1330 };
            ShippingPricing.SetManualPrice(r, 5000, 0.20m);
            Assert.Equal(5000, r.PriceCents);                    // le prix saisi est gardé au centime
            Assert.Equal(1.77m, r.RuleValue);                    // 50 ÷ 1,20 = 41,67 − 39,90 = 1,77 € HT
            Assert.Equal(1596, r.AdditionalPriceCents);          // 13,30 × 1,20 (exemplaire en plus : sans la marge fixe)
            r.CostCents = 4100; ShippingPricing.Reprice(r, 0.20m);
            Assert.Equal(5132, r.PriceCents);                    // (41 + 1,77) × 1,20 = 51,324
        }

        [Theory]
        [InlineData("marge-euros", 0, 0, 3, 7, -1, "positif")]
        [InlineData("inconnue", 0, 0, 3, 7, null, "Règle")]
        [InlineData("marge-euros", 0, 0, 7, 3, null, "Délai")]
        [InlineData("marge-pourcent", 900, 0, 3, 7, null, "%")]
        public void Saisies_invalides_refusees(string kind, double value, int round, int min, int max, int? price, string contains)
            => Assert.Contains(contains, ShippingPricing.Validate(kind, (decimal)value, round, min, max, price));

        // Règle par défaut hors UE (Min's, 23/12 16:54) : coût HT × 1,20, puis TVA 20 % sur le port, arrondi à l'euro supérieur.
        [Theory]
        [InlineData("US", "toile-100x80", 4900, 1700)]     // 33,45 × 1,44 = 48,17 → 49 € ; 11,15 × 1,44 = 16,06 → 17 €
        [InlineData("US", "toile-150x120", 42500, 14200)]  // 295 × 1,44 = 424,80 → 425 € ; 98,33 × 1,44 = 141,60 → 142 €
        [InlineData("CA", "toile-100x80", 10300, 3500)]    // Rest of Canada, la plus chère : 71 × 1,44 = 102,24 → 103 € ; 23,67 × 1,44 = 34,08 → 35 €
        [InlineData("CH", "toile-65x50", 1600, 600)]       // 10,99 × 1,44 = 15,83 → 16 € ; 3,66 × 1,44 = 5,27 → 6 €
        [InlineData("US", "papier-29.7x21", 1900, 0)]      // 12,99 × 1,44 = 18,71 → 19 € ; en plus 0 €
        public void Nouvelle_ligne_hors_UE_cout_TTC_arrondi_a_l_euro(string country, string tier, int price, int additional)
        {
            var r = Current().Single(x => x.Country == country && x.Tier == tier);
            Assert.Equal(ShippingRuleKinds.MargePourcent, r.RuleKind);
            Assert.Equal(20m, r.RuleValue);
            Assert.Equal(100, r.RoundCents);
            Assert.Equal(price, r.PriceCents);
            Assert.Equal(additional, r.AdditionalPriceCents);
            Assert.True(r.DutiesNotice);
        }

        [Fact]
        public void Nouvelle_ligne_UE_et_Monaco_offertes_3_a_8_jours_regle_hors_UE_reglable()
        {
            var rates = Current().ToDictionary(r => (r.Country, r.Tier));
            Assert.Equal(0, rates[("FR", "toile-150x120")].PriceCents);
            Assert.Equal(0, rates[("MC", "papier-cadre-29.7x21")].PriceCents);
            Assert.False(rates[("DE", "toile-40x30")].DutiesNotice);
            Assert.Equal((3, 8), (rates[("FR", "toile-40x30")].MinDays, rates[("FR", "toile-40x30")].MaxDays));
            Assert.Equal((4, 10), (rates[("US", "toile-40x30")].MinDays, rates[("US", "toile-40x30")].MaxDays));
            // réglage : coût + 5 € sans arrondi
            var custom = ShippingImportPlanner.NewRate(new ShippingCost("CH", "toile-65x50", 1099, 366), DateTime.UnixEpoch, "t",
                new ShippingDefaults(ShippingRuleKinds.MargeEuros, 5m, 0));
            Assert.Equal(1919, custom.PriceCents);   // (10,99 + 5) × 1,20 = 19,188 → 19,19 (sans arrondi)
            var fr = ShippingImportPlanner.NewRate(new ShippingCost("FR", "toile-65x50", 800, 267), DateTime.UnixEpoch, "t",
                new ShippingDefaults(ShippingRuleKinds.MargeEuros, 5m, 0));
            Assert.Equal(0, fr.PriceCents);   // l'UE reste offerte quel que soit le réglage hors UE
        }

        // ------------------------------------------------------------------ mises à jour

        [Fact]
        public void Auto_sans_changement_rien_a_faire()
        {
            var cur = Current();
            var plan = ShippingImportPlanner.Plan(cur, ParseReal().Costs, automatic: true);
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
                { Country: "CH", Tier: "toile-100x80" } => new ShippingCost(r.Country, r.Tier, r.CostCents * 105 / 100, r.CostAdditionalCents),   // +5 %
                { Country: "US", Tier: "toile-100x80" } => new ShippingCost(r.Country, r.Tier, 4200, r.CostAdditionalCents),                      // +25,6 %
                _ => new ShippingCost(r.Country, r.Tier, r.CostCents, r.CostAdditionalCents),
            });
            var chOld = cur.Single(r => r.Country == "CH" && r.Tier == "toile-100x80").CostCents;
            var plan = ShippingImportPlanner.Plan(cur, costs, automatic: true);
            var (rates, changes) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "auto", "auto");
            var byKey = rates.ToDictionary(r => (r.Country, r.Tier));
            Assert.Equal(chOld * 105 / 100, byKey[("CH", "toile-100x80")].CostCents);
            var us = byKey[("US", "toile-100x80")];
            Assert.Equal(3345, us.CostCents);                       // inchangé
            Assert.Equal(4200, us.PendingCostCents);                // à valider
            Assert.Contains("20 %", us.PendingReason);
            Assert.Contains(changes, c => c.Country == "CH" && c.Field == "coût Printumo");
            var text = ShippingAlertText.Build(plan, null, "lundi 06:00", "https://site.test/admin/livraison")!;
            Assert.Contains("1 ligne appliquée", text);
            Assert.Contains("1 à valider", text);

            ShippingImportPlanner.ResolvePending(us, accept: true, DateTime.UtcNow, "mins", 0.20m);   // Min's valide
            Assert.Equal(4200, us.CostCents);
            Assert.Equal(6100, us.PriceCents);                      // 42 × 1,44 = 60,48 → 61 €
            Assert.Null(us.PendingReason);
        }

        // Garde-fous ajoutés (Omar) : baisse de plus de 50 % ou coût à 0 € = « à valider », au bouton COMME en automatique.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Baisse_de_plus_de_50_pourcent_ou_cout_a_0_euro_a_valider(bool automatic)
        {
            var cur = Current();
            var costs = With(cur, r => r switch
            {
                { Country: "US", Tier: "toile-150x120" } => new ShippingCost(r.Country, r.Tier, 10000, r.CostAdditionalCents),   // −66 %
                { Country: "CH", Tier: "toile-65x50" } => new ShippingCost(r.Country, r.Tier, 0, 0),                             // 0 €
                { Country: "GB", Tier: "toile-65x50" } => new ShippingCost(r.Country, r.Tier, r.CostCents / 2, r.CostAdditionalCents),   // −50 % pile : appliquée
                _ => new ShippingCost(r.Country, r.Tier, r.CostCents, r.CostAdditionalCents),
            });
            var plan = ShippingImportPlanner.Plan(cur, costs, automatic);
            var held = plan.Where(l => l.Held).ToList();
            Assert.Equal(2, held.Count);
            Assert.Contains(held, l => l.Country == "US" && l.HoldReason!.Contains("baisse de 66,1".Replace(',', '.')));
            Assert.Contains(held, l => l.Country == "CH" && l.HoldReason!.Contains("0 €"));
            var (rates, _) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "x", automatic ? "auto" : "bouton");
            var byKey = rates.ToDictionary(r => (r.Country, r.Tier));
            Assert.Equal(29500, byKey[("US", "toile-150x120")].CostCents);   // prix inchangé tant que Min's n'a pas validé
            Assert.Equal(1099, byKey[("CH", "toile-65x50")].CostCents);
            Assert.NotNull(byKey[("CH", "toile-65x50")].PendingReason);
            Assert.Null(byKey[("GB", "toile-65x50")].PendingReason);
        }

        [Fact]
        public void Premier_chargement_ligne_a_0_euro_creee_desactivee_a_valider()
        {
            var plan = ShippingImportPlanner.Plan(Array.Empty<ShippingRate>(), new[] { new ShippingCost("US", "toile-40x30", 0, 0), new ShippingCost("US", "toile-50x50", 1592, 531) }, automatic: false);
            var (rates, _) = ShippingImportPlanner.Apply(Array.Empty<ShippingRate>(), plan, DateTime.UtcNow, "mins", "bouton");
            var zero = rates.Single(r => r.Tier == "toile-40x30");
            Assert.False(zero.Enabled);
            Assert.Contains("0 €", zero.PendingReason);
            Assert.True(rates.Single(r => r.Tier == "toile-50x50").Enabled);
        }

        [Fact]
        public void Auto_pays_nouveau_ou_retire_mis_a_valider()
        {
            var cur = Current().Where(r => r.Country != "US").ToList();                // US inconnu → nouveau
            var costs = ParseReal().Costs.Where(c => c.Country != "CH").ToList();      // CH absent → retiré
            var plan = ShippingImportPlanner.Plan(cur, costs, automatic: true);
            Assert.All(plan.Where(l => l.Kind is ShippingChangeKind.New or ShippingChangeKind.Removed), l => Assert.True(l.Held));
            var (rates, _) = ShippingImportPlanner.Apply(cur, plan, DateTime.UtcNow, "auto", "auto");
            Assert.All(rates.Where(r => r.Country == "US"), r => Assert.False(r.Enabled));
            Assert.All(rates.Where(r => r.Country == "CH"), r => { Assert.True(r.Enabled); Assert.NotNull(r.PendingReason); });
        }

        [Fact]
        public void Bouton_applique_nouveau_et_retire()
        {
            var cur = Current().Where(r => r.Country != "US").ToList();
            var costs = ParseReal().Costs.Where(c => c.Country != "CH").ToList();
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

        // ------------------------------------------------------------------ devis

        [Fact]
        public void Devis_par_taille_premier_exemplaire_le_plus_cher_puis_exemplaires_en_plus()
        {
            var rates = Current();
            var q = ShippingRateQuote.Quote(rates, "US", new[]
            {
                new ShippingLine("toile", "40x30", "aucun", 2),
                new ShippingLine("toile", "100x80", "aucun", 1),
            });
            Assert.True(q.Available);
            // 100 × 80 : 49 € ; 40 × 30 en plus : 5,31 × 1,2 × 1,2 (TVA) = 7,65 → 8 € ×2
            Assert.Equal(4900 + 800 * 2, q.FeeCents);
            Assert.True(q.DutiesNotice);
        }

        [Fact]
        public void Devis_toile_encadree_au_cout_de_la_toile_encadree()
        {
            var rates = Current();
            var nue = ShippingRateQuote.Quote(rates, "AU", new[] { new ShippingLine("toile", "30x30", "aucun", 1) });
            var cadre = ShippingRateQuote.Quote(rates, "AU", new[] { new ShippingLine("toile", "30x30", "noir", 1) });
            Assert.Equal(1000, nue.FeeCents);     // 6,38 × 1,44 = 9,19 → 10 €
            Assert.Equal(1200, cadre.FeeCents);   // 7,76 × 1,44 = 11,17 → 12 €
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
        public void Devis_pays_desactive_ou_taille_sans_tarif_refuse()
        {
            var rates = Current();
            foreach (var r in rates.Where(r => r.Country == "CH")) r.Enabled = false;
            Assert.False(ShippingRateQuote.Quote(rates, "CH", new[] { new ShippingLine("toile", "40x30", "aucun", 1) }).Available);
            var noTier = ShippingRateQuote.Quote(rates, "US", new[] { new ShippingLine("papier", "33x33", "aucun", 1) });
            Assert.False(noTier.Available);
            Assert.Contains("Papier roulé 33 × 33 cm", noTier.Error);
        }
    }
}
