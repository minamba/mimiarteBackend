using Mimiarte.Domain.Orders;

namespace Mimiarte.Domain.Tests.Orders
{
    /// <summary>
    /// Lot « livraison monde » (24/12/2026, oui de Min's 03:35) : 21 pays Printumo lus dans les grilles (ouverts seulement
    /// par « Charger / Appliquer » dans l'admin), Malte offerte comme le reste de l'UE (B013), motif de refus stable pour
    /// un message traduit (B010).
    /// </summary>
    public class LivraisonMondeTests
    {
        private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Orders", "Fixtures", $"printumo-port-{name}-20261223.csv"));

        private static readonly PrintumoShippingFile[] RealFiles =
        {
            new("toile", false, Fixture("canvas-false")),
            new("toile", true, Fixture("canvas-true")),
            new("papier", false, Fixture("paper-false")),
            new("papier", true, Fixture("paper-true")),
        };

        private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Sold = new Dictionary<string, IReadOnlySet<string>>
        {
            ["papier"] = new HashSet<string>(ShippingRatesTests.SoldPaper), ["toile"] = new HashSet<string>(ShippingRatesTests.SoldCanvas),
        };

        public static readonly string[] NewCountries =
            { "AE", "BH", "GI", "HK", "IL", "IM", "IS", "KR", "KW", "LI", "ME", "MY", "NZ", "OM", "QA", "SA", "SG", "SM", "TH", "TR", "AD" };

        private static PrintumoShippingParse Parse() => PrintumoShippingCsv.Parse(RealFiles, ShippingRules.AcceptedCountries(ShippingRules.DefaultZones), Sold);

        private static List<ShippingRate> Rates() => Parse().Costs.Select(c => ShippingImportPlanner.NewRate(c, DateTime.UnixEpoch, "test")).ToList();

        private static readonly ShippingLine Canvas = new("toile", "40 x 30 cm", "aucun", 1);
        private static readonly ShippingLine Paper = new("papier", "29.7 x 21 cm", "aucun", 1);
        private static readonly ShippingLine FramedPaper = new("papier", "29.7 x 21 cm", "noir", 1);

        [Fact]
        public void Les_21_pays_sont_acceptes_et_lus_plus_aucune_destination_ignoree()
        {
            Assert.Equal(21, NewCountries.Distinct().Count());
            var accepted = ShippingRules.AcceptedCountries(ShippingRules.DefaultZones);
            Assert.All(NewCountries, c => Assert.Contains(c, accepted));
            Assert.Equal(55, accepted.Count);   // 27 UE + MC + 6 + 21
            var p = Parse();
            Assert.Null(p.Error);
            Assert.Empty(p.IgnoredDestinations);
            var withCosts = p.Costs.Select(c => c.Country).ToHashSet();
            Assert.All(NewCountries, c => Assert.Contains(c, withCosts));
        }

        // Ce que disent les 4 grilles du 23/12/2026 (aucune capacité inventée) : 14 pays avec toile, 7 en papier seul.
        [Theory]
        [InlineData("AE", true, true, true)]
        [InlineData("NZ", true, true, false)]
        [InlineData("BH", true, false, false)]
        [InlineData("HK", true, false, false)]
        [InlineData("IL", true, false, false)]
        [InlineData("KR", true, false, false)]
        [InlineData("KW", true, false, false)]
        [InlineData("MY", true, false, false)]
        [InlineData("OM", true, false, false)]
        [InlineData("QA", true, false, false)]
        [InlineData("SA", true, false, false)]
        [InlineData("SG", true, false, false)]
        [InlineData("TH", true, false, false)]
        [InlineData("TR", true, false, false)]
        [InlineData("AD", false, true, true)]
        [InlineData("GI", false, true, true)]
        [InlineData("IS", false, true, true)]
        [InlineData("LI", false, true, true)]
        [InlineData("ME", false, true, true)]
        [InlineData("SM", false, true, true)]
        [InlineData("IM", false, true, false)]
        [InlineData("MT", false, true, true)]    // UE : papier seul (Printumo ne livre pas la toile à Malte)
        [InlineData("CY", true, true, true)]
        public void Supports_par_pays_conformes_aux_grilles(string country, bool canvas, bool paper, bool framedPaper)
        {
            var costs = Parse().Costs.Where(c => c.Country == country).ToList();
            Assert.Equal(canvas, costs.Any(c => ShippingTiers.Family(c.Tier) == ShippingTiers.Toile));
            Assert.Equal(canvas, costs.Any(c => ShippingTiers.Family(c.Tier) == ShippingTiers.ToileCadre));
            Assert.Equal(paper, costs.Any(c => ShippingTiers.Family(c.Tier) == ShippingTiers.Papier));
            Assert.Equal(framedPaper, costs.Any(c => ShippingTiers.Family(c.Tier) == ShippingTiers.PapierCadre));
        }

        // Mêmes tailles que la France, sauf la Nouvelle-Zélande (toile sans 165 × 120 ni 180 × 125 ; 7 tailles de papier en moins)
        // et l'île de Man (papier sans 140 × 100) : leur grille Printumo est plus courte → ces tailles restent sans tarif.
        [Fact]
        public void Tailles_absentes_des_grilles_NZ_et_IM_sans_tarif()
        {
            var c = Parse().Costs;
            int Count(string cc, string family) => c.Count(x => x.Country == cc && ShippingTiers.Family(x.Tier) == family);
            foreach (var cc in new[] { "AD", "AE", "GI", "IS", "LI", "ME", "SM" }) Assert.Equal(Count("FR", ShippingTiers.Papier), Count(cc, ShippingTiers.Papier));
            foreach (var cc in new[] { "AE", "BH", "HK", "IL", "KR", "KW", "MY", "OM", "QA", "SA", "SG", "TH", "TR" }) Assert.Equal(Count("FR", ShippingTiers.Toile), Count(cc, ShippingTiers.Toile));
            Assert.Equal(7, Count("FR", ShippingTiers.Papier) - Count("NZ", ShippingTiers.Papier));
            Assert.Equal(1, Count("FR", ShippingTiers.Papier) - Count("IM", ShippingTiers.Papier));
            Assert.Equal(2, Count("FR", ShippingTiers.Toile) - Count("NZ", ShippingTiers.Toile));
            Assert.Equal(2, Count("FR", ShippingTiers.ToileCadre) - Count("NZ", ShippingTiers.ToileCadre));
            Assert.DoesNotContain(c, x => x.Country == "NZ" && x.Tier == "toile-180x125");
            Assert.DoesNotContain(c, x => x.Country == "IM" && x.Tier == "papier-140x100");
        }

        [Theory]
        [InlineData("TR", "toile-40x30", 4000, 1333)]    // « Turkey » : 40 € quelle que soit la taille de toile
        [InlineData("NZ", "toile-40x30", 638, 319)]
        public void Cout_reel_lu_pour_un_nouveau_pays(string country, string tier, int first, int additional)
        {
            var c = Parse().Costs.Single(x => x.Country == country && x.Tier == tier);
            Assert.Equal(first, c.FirstCents);
            Assert.Equal(additional, c.AdditionalCents);
        }

        // Règle hors UE : coût HT × 1,20 (marge) × 1,20 (TVA) = × 1,44, arrondi à l'euro supérieur ; port payant ; douane.
        [Fact]
        public void Nouveau_pays_regle_hors_UE_x144_port_payant_douane_delai()
        {
            var tr = Rates().Single(r => r.Country == "TR" && r.Tier == "toile-40x30");
            Assert.Equal(ShippingRuleKinds.MargePourcent, tr.RuleKind);
            Assert.Equal(20m, tr.RuleValue);
            Assert.Equal(5800, tr.PriceCents);              // 40,00 × 1,44 = 57,60 → 58 €
            Assert.Equal(2000, tr.AdditionalPriceCents);    // 13,33 × 1,44 = 19,20 → 20 €
            Assert.True(tr.DutiesNotice);
            Assert.False(tr.Free);
            Assert.Equal((5, 12), (tr.MinDays, tr.MaxDays));
            var nz = Rates().Single(r => r.Country == "NZ" && r.Tier == "toile-40x30");
            Assert.Equal(1000, nz.PriceCents);              // 6,38 × 1,44 = 9,19 → 10 €
            var ad = Rates().First(r => r.Country == "AD");
            Assert.Equal((4, 8), (ad.MinDays, ad.MaxDays));  // Europe hors UE, comme CH / NO / GB
            Assert.True(ad.DutiesNotice);
        }

        // Rien n'est ouvert sans le clic de Min's : la mise à jour automatique crée les nouveaux pays DÉSACTIVÉS « à valider ».
        [Fact]
        public void Mise_a_jour_automatique_n_ouvre_aucun_nouveau_pays()
        {
            var costs = Parse().Costs;
            var plan = ShippingImportPlanner.Plan(Array.Empty<ShippingRate>(), costs, automatic: true);
            Assert.All(plan.Where(l => NewCountries.Contains(l.Country)), l => Assert.True(l.Held));
            var (rates, _) = ShippingImportPlanner.Apply(Array.Empty<ShippingRate>(), plan, DateTime.UnixEpoch, "auto", "auto");
            Assert.All(rates.Where(r => NewCountries.Contains(r.Country)), r => Assert.False(r.Enabled));
            var q = ShippingRateQuote.Quote(rates, "TR", new[] { Canvas });
            Assert.False(q.Available);
            Assert.Equal(ShippingErrorCodes.CountryNotServed, q.ErrorCode);
        }

        // Avant « Charger / Appliquer » : la table actuelle (33 pays) ne contient aucun des 21 → refusés, motif stable.
        [Fact]
        public void Avant_application_les_21_pays_restent_fermes()
        {
            var before = Rates().Where(r => !NewCountries.Contains(r.Country) && r.Country != "MT").ToList();
            foreach (var cc in NewCountries)
            {
                var q = ShippingRateQuote.Quote(before, cc, new[] { Paper });
                Assert.False(q.Available, cc);
                Assert.Equal(ShippingErrorCodes.CountryNotServed, q.ErrorCode);
            }
        }

        [Fact]
        public void Apres_application_frais_payants_et_format_absent_refuse_avec_son_motif()
        {
            var rates = Rates();
            var ok = ShippingRateQuote.Quote(rates, "SG", new[] { Canvas });
            Assert.True(ok.Available);
            Assert.True(ok.FeeCents > 0);
            Assert.True(ok.DutiesNotice);
            Assert.Null(ok.ErrorCode);
            var paperToSg = ShippingRateQuote.Quote(rates, "SG", new[] { Paper });   // toile seule vers Singapour
            Assert.False(paperToSg.Available);
            Assert.Equal(ShippingErrorCodes.FormatNotDeliverable, paperToSg.ErrorCode);
            var canvasToIs = ShippingRateQuote.Quote(rates, "IS", new[] { Canvas });  // papier seul vers l'Islande
            Assert.Equal(ShippingErrorCodes.FormatNotDeliverable, canvasToIs.ErrorCode);
            var framedToIm = ShippingRateQuote.Quote(rates, "IM", new[] { FramedPaper });   // papier roulé seul vers l'île de Man
            Assert.Equal(ShippingErrorCodes.FormatNotDeliverable, framedToIm.ErrorCode);
            Assert.True(ShippingRateQuote.Quote(rates, "IM", new[] { Paper }).Available);
        }

        // ------------------------------------------------------------------ B013 Malte

        [Fact]
        public void Malte_dans_la_zone_UE_par_defaut_papier_lu_comme_Chypre_sans_toile()
        {
            Assert.Contains("MT", ShippingRules.Countries(ShippingRules.DefaultZones));
            Assert.Equal(28, ShippingRules.Countries(ShippingRules.DefaultZones).Count);   // FR + 26 pays de l'UE + MC
            var c = Parse().Costs;
            Assert.DoesNotContain(c, x => x.Country == "MT" && ShippingTiers.IsCanvas(x.Tier));
            var mt = c.Where(x => x.Country == "MT").Select(x => (x.Tier, x.FirstCents, x.AdditionalCents)).OrderBy(x => x.Tier).ToList();
            var cy = c.Where(x => x.Country == "CY" && !ShippingTiers.IsCanvas(x.Tier)).Select(x => (x.Tier, x.FirstCents, x.AdditionalCents)).OrderBy(x => x.Tier).ToList();
            Assert.NotEmpty(mt);
            Assert.Equal(cy, mt);
            Assert.All(Rates().Where(r => r.Country == "MT"), r => Assert.True(r.Free));
        }

        // Production du 24/12 : table chargée SANS Malte. Malte prend les tarifs PAPIER de la France (offerts), sans attendre
        // un chargement ; la toile est refusée avec son motif (Printumo ne la livre pas à Malte).
        [Fact]
        public void Malte_sans_ligne_papier_offert_comme_la_France_toile_refusee()
        {
            var table = Rates().Where(r => r.Country != "MT").ToList();
            foreach (var withRows in new[] { table, Rates() })
            {
                var canvas = ShippingRateQuote.Quote(withRows, "MT", new[] { Canvas });
                Assert.False(canvas.Available);
                Assert.Equal(ShippingErrorCodes.FormatNotDeliverable, canvas.ErrorCode);
                var absent = ShippingRateQuote.Quote(withRows, "MT", new[] { new ShippingLine("toile", "60 x 45 cm", "aucun", 1) });
                Assert.Equal(ShippingErrorCodes.FormatNotDeliverable, absent.ErrorCode);   // taille absente des grilles : jamais « offerte »
                Assert.False(ShippingRateQuote.Quote(withRows, "MT", new[] { Paper, Canvas }).Available);
            }
            foreach (var line in new[] { Paper, FramedPaper })
            {
                var q = ShippingRateQuote.Quote(table, "mt", new[] { line });
                Assert.True(q.Available, line.Support);
                Assert.Equal(0, q.FeeCents);
                Assert.False(q.DutiesNotice);
                Assert.Equal((3, 8), (q.MinDays, q.MaxDays));
            }
        }

        // Correction Omar (24/12/2026) : le repli sur la France ne rouvre JAMAIS un pays de l'UE fermé. Printumo retire le
        // Portugal (mise à jour automatique : « retiré par Printumo » à valider), Min's applique → lignes PT désactivées
        // sans motif en attente → devis refusé « pays-non-livre » et PT absent de la liste de la commande.
        [Fact]
        public void Portugal_retire_par_Printumo_puis_applique_refuse_pays_non_livre()
        {
            var rates = Rates();
            var costs = Parse().Costs.Where(c => c.Country != "PT").ToList();
            var plan = ShippingImportPlanner.Plan(rates, costs, automatic: true);
            var (held, _) = ShippingImportPlanner.Apply(rates, plan, DateTime.UnixEpoch, "auto", "auto");
            var pt = held.Where(r => r.Country == "PT").ToList();
            Assert.NotEmpty(pt);
            Assert.All(pt, r => Assert.StartsWith("retiré", r.PendingReason));
            Assert.True(ShippingRateQuote.Quote(held, "PT", new[] { Paper }).Available);   // à valider : rien ne change encore
            foreach (var r in pt) ShippingImportPlanner.ResolvePending(r, accept: true, DateTime.UnixEpoch, "Min's", 0.20m);
            Assert.All(pt, r => { Assert.False(r.Enabled); Assert.Null(r.PendingReason); });
            foreach (var line in new[] { Paper, FramedPaper, Canvas })
            {
                var q = ShippingRateQuote.Quote(held, "PT", new[] { line });
                Assert.False(q.Available, line.Support);
                Assert.Equal(ShippingErrorCodes.CountryNotServed, q.ErrorCode);
            }
            Assert.False(ShippingRateQuote.UsesReferenceRates(held, "PT"));
            Assert.DoesNotContain("PT", ShippingRateQuote.DeliverableCountries(held));
            Assert.Contains("FR", ShippingRateQuote.DeliverableCountries(held));
            // Même chose pour un pays fermé à la main par Min's (une seule ligne désactivée suffit à bloquer le repli).
            var closed = Rates().Select(r => { if (r.Country == "DE") r.Enabled = false; return r; }).ToList();
            Assert.Equal(ShippingErrorCodes.CountryNotServed, ShippingRateQuote.Quote(closed, "DE", new[] { Paper }).ErrorCode);
            Assert.DoesNotContain("DE", ShippingRateQuote.DeliverableCountries(closed));
        }

        // Malte après la mise à jour du lundi : ses lignes sont créées désactivées « à valider » → elle garde les tarifs
        // papier de la France (offerts) et reste proposée à la commande ; la toile reste refusée.
        [Fact]
        public void Malte_a_valider_apres_le_lundi_garde_le_papier_offert_et_la_liste()
        {
            var table = Rates().Where(r => r.Country != "MT" && !NewCountries.Contains(r.Country)).ToList();   // table du 24/12
            var plan = ShippingImportPlanner.Plan(table, Parse().Costs, automatic: true);
            var (rates, _) = ShippingImportPlanner.Apply(table, plan, DateTime.UnixEpoch, "auto", "auto");
            var mt = rates.Where(r => r.Country == "MT").ToList();
            Assert.NotEmpty(mt);
            Assert.All(mt, r => { Assert.False(r.Enabled); Assert.NotNull(r.PendingReason); });
            Assert.True(ShippingRateQuote.UsesReferenceRates(rates, "MT"));
            var q = ShippingRateQuote.Quote(rates, "MT", new[] { Paper });
            Assert.True(q.Available);
            Assert.Equal(0, q.FeeCents);
            Assert.Equal(ShippingErrorCodes.FormatNotDeliverable, ShippingRateQuote.Quote(rates, "MT", new[] { Canvas }).ErrorCode);
            var list = ShippingRateQuote.DeliverableCountries(rates);
            Assert.Contains("MT", list);
            Assert.Equal("FR", list[0]);
            Assert.DoesNotContain("TR", list);   // nouveau pays hors UE « à valider » : jamais proposé (pas de repli hors UE)
            // Table sans Malte (production du 24/12) : Malte proposée aussi ; table vide : liste vide (zones de la config).
            Assert.Contains("MT", ShippingRateQuote.DeliverableCountries(table));
            Assert.Empty(ShippingRateQuote.DeliverableCountries(Array.Empty<ShippingRate>()));
        }

        [Fact]
        public void Tous_les_pays_de_l_UE_et_Monaco_acceptes_meme_si_la_configuration_en_oublie()
        {
            // Groupe « European Union » de Printumo = l'UE sans Malte (relevé du 24/12/2026).
            Assert.Equal(PrintumoShippingCsv.EuropeanUnion.OrderBy(x => x), ShippingRules.EuAndMonacoCountries.Where(c => c != "MC" && c != "MT").OrderBy(x => x));
            Assert.Equal(26, PrintumoShippingCsv.EuropeanUnion.Count);
            var configured = ShippingRules.Effective(new List<ShippingZone> { new() { Code = "UE", Countries = new() { "FR", "DE" } } });
            var accepted = ShippingRules.AcceptedCountries(configured);
            Assert.All(ShippingRules.EuAndMonacoCountries, c => Assert.Contains(c, accepted));
            Assert.Equal(ShippingImportPlanner.EuAndMonaco.OrderBy(x => x), ShippingRules.EuAndMonacoCountries.OrderBy(x => x));
        }

        [Fact]
        public void Monaco_et_pays_hors_UE_ne_prennent_jamais_les_tarifs_de_la_France()
        {
            var table = Rates().Where(r => r.Country != "MC" && r.Country != "JP").ToList();
            Assert.Equal(ShippingErrorCodes.CountryNotServed, ShippingRateQuote.Quote(table, "MC", new[] { Paper }).ErrorCode);
            Assert.Equal(ShippingErrorCodes.CountryNotServed, ShippingRateQuote.Quote(table, "JP", new[] { Paper }).ErrorCode);
            Assert.Equal(ShippingErrorCodes.MonacoCanvas, ShippingRateQuote.Quote(table, "MC", new[] { Canvas }).ErrorCode);
            // Une table vide reste vide pour tout le monde (aucun tarif inventé).
            Assert.Equal(ShippingErrorCodes.CountryNotServed, ShippingRateQuote.Quote(Array.Empty<ShippingRate>(), "MT", new[] { Paper }).ErrorCode);
        }
    }
}
