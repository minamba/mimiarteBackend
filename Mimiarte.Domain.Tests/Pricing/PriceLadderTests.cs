using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Tests.Pricing
{
    /// <summary>Grille de prix par format (échelle premium R064 du 24/12/2026 04:51, grandes toiles R065).</summary>
    public class PriceLadderTests
    {
        private static readonly MarginFees Fees = MarginFees.Standard;
        private static readonly DateTime At = new(2026, 12, 24, 6, 0, 0, DateTimeKind.Utc);
        private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pricing", "Fixtures", name));

        private static List<PriceLadderEntry> Seed() => PriceLadderSeed.Entries(At);

        /// <summary>Coût payé et marge FR de chaque ligne, tels que publiés dans l'échelle (CSV généré depuis le .md).</summary>
        private static Dictionary<(string, string, string), (decimal Cost, decimal Margin)> CsvCosts()
        {
            var lines = Fixture("echelle-premium.csv").Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1);
            return lines.Select(l => l.Split(',')).ToDictionary(c => (c[0], c[2], c[3]),
                c => (decimal.Parse(c[8], CultureInfo.InvariantCulture), decimal.Parse(c[7], CultureInfo.InvariantCulture)));
        }

        private static Func<PriceLadderEntry, decimal?> Costs(Dictionary<(string, string, string), decimal>? over = null)
        {
            var csv = CsvCosts();
            return e => over != null && over.TryGetValue((e.Ratio, e.Finish, e.Size), out var o) ? o
                      : csv.TryGetValue((e.Ratio, e.Finish, e.Size), out var c) ? c.Cost : null;
        }

        // ---------- Les 133 prix de l'échelle ----------

        [Fact]
        public void Seed_has_133_rows_identical_to_the_R065_markdown_scale()
        {
            // Relecture INDÉPENDANTE du .md (pas du script Python) : prix en gras des tableaux de la section
            // « Échelles par proportion », une ligne par orientation (« a × b / b × a » = deux lignes).
            var md = Fixture("echelle-premium-20261224.md");
            var section = md[md.IndexOf("## Échelles par proportion", StringComparison.Ordinal)..md.IndexOf("## Leviers du site", StringComparison.Ordinal)];
            var expected = new List<(decimal W, decimal H, int Price)>();
            foreach (Match m in Regex.Matches(section, @"^\| ([\d,]+ × [\d,]+(?: / [\d,]+ × [\d,]+)?) \| [^|]+\| [^|]+\| \*\*(\d+) €\*\*", RegexOptions.Multiline))
                foreach (var part in m.Groups[1].Value.Split(" / "))
                {
                    var d = part.Split(" × ").Select(x => decimal.Parse(x.Replace(',', '.'), CultureInfo.InvariantCulture)).ToArray();
                    expected.Add((d[0], d[1], int.Parse(m.Groups[2].Value)));
                }
            // R065 : la colonne « Prix R065 » (jamais « Sans baisse ») remplace les toiles d'au moins 4 600 cm².
            var r065 = md[md.IndexOf("## R065 grands formats", StringComparison.Ordinal)..];
            var replaced = new HashSet<int>();
            var finish = "";
            var seed = Seed();
            foreach (var line in r065.Split('\n'))
            {
                if (line.StartsWith("### ")) finish = line.Trim() == "### Toile sans cadre" ? PriceLadderFinishes.CanvasBare
                                                    : line.Trim() == "### Toile cadre flottant" ? PriceLadderFinishes.CanvasFramed : "";
                var m = Regex.Match(line, @"^\| \d:\d \| ([\d,]+ × [\d,]+(?: / [\d,]+ × [\d,]+)?) \| [^|]+\| [^|]+\| [^|]+\| \*\*(\d+) €\*\*");
                if (finish == "" || !m.Success) continue;
                foreach (var part in m.Groups[1].Value.Split(" / "))
                {
                    var d = part.Split(" × ").Select(x => decimal.Parse(x.Replace(',', '.'), CultureInfo.InvariantCulture)).ToArray();
                    var i = seed.FindIndex(e => e.Finish == finish && e.WidthCm == d[0] && e.HeightCm == d[1]);
                    Assert.True(replaced.Add(i) && i >= 0, $"ligne R065 en double ou inconnue : {finish} {part}");
                    expected[i] = (d[0], d[1], int.Parse(m.Groups[2].Value));
                }
            }
            var large = Enumerable.Range(0, seed.Count).Where(i => seed[i].Support == "toile" && seed[i].AreaCm2 >= 4600m).ToHashSet();
            Assert.Equal(74, replaced.Count);
            Assert.True(large.SetEquals(replaced));
            Assert.Equal(133, expected.Count);
            Assert.Equal(133, seed.Count);
            Assert.Equal(expected, seed.Select(e => (e.WidthCm, e.HeightCm, e.Price)).ToList());
            Assert.Equal(133, seed.Select(e => (e.Ratio, e.Finish, e.Size)).Distinct().Count());
            Assert.Equal(8, seed.Select(e => e.Ratio).Distinct().Count());
        }

        [Fact]
        public void Square_canvas_scale_is_209_329_339_349_389_399()
        {
            var fam = PriceLadderLookup.Family(Seed(), "1:1", PriceLadderFinishes.CanvasBare).Select(e => (e.Size, e.Price)).ToList();
            Assert.Equal(new[] { ("20x20", 79), ("30x30", 119), ("50x50", 209), ("70x70", 329), ("80x80", 339), ("100x100", 349), ("120x120", 389), ("135x135", 399) }, fam);
        }

        [Fact]
        public void Every_scale_price_keeps_the_margin_of_its_band_and_matches_the_published_margin()
        {
            var csv = CsvCosts();
            foreach (var e in Seed())
            {
                var (cost, published) = csv[(e.Ratio, e.Finish, e.Size)];
                var rate = MarginFloor.Rate(e.Price, cost, Fees);
                Assert.True(rate >= Fees.MinRateFor(e), $"{e.Ratio} {e.Finish} {e.Size} : {rate:P2}");
                Assert.InRange(rate * 100 - published, -0.06m, 0.06m); // même méthode que la fiche (arrondi à 0,1 %)
                Assert.True(e.Price >= MarginFloor.MinPrice(e, cost, Fees));
            }
        }

        [Fact]
        public void The_whole_scale_passes_every_guard()
        {
            Assert.Empty(PriceLadderRules.ValidateAll(Seed(), Costs(), Fees));
        }

        [Fact]
        public void Applied_to_the_52_public_offers_every_price_comes_from_the_scale()
        {
            // Relevé public du 24/12/2026 (52 œuvres, 2 624 prix, 133 combinaisons) : avec la grille, CHAQUE prix de
            // chaque œuvre vaut celui de l'échelle (cadres et passe-partout compris), sans repli sur le calcul.
            var ladder = Seed();
            var scale = ladder.ToDictionary(e => (e.Ratio, e.Finish, e.Size), e => e.Price);
            using var doc = JsonDocument.Parse(Fixture("offres-publiques-20261224.json"));
            int prices = 0; var combos = new HashSet<(string, string, string)>();
            foreach (var o in doc.RootElement.GetProperty("oeuvres").EnumerateArray())
            {
                var ratio = PriceLadderRatios.Of(o.GetProperty("imageWidth").GetInt32(), o.GetProperty("imageHeight").GetInt32());
                Assert.NotNull(ratio);
                foreach (var p in o.GetProperty("prices").EnumerateArray())
                {
                    var support = p.GetProperty("support").GetString()!;
                    var frame = p.GetProperty("frame").GetString();
                    var size = p.GetProperty("size").GetString()!;
                    var price = PriceLadderPricing.PriceFor(ladder, ratio, support, frame, size, 0m, () => throw new Exception($"repli pour {ratio} {support} {size}"));
                    var key = (ratio!, PriceLadderFinishes.Of(support, frame)!, size);
                    Assert.Equal(scale[key], price);
                    combos.Add(key); prices++;
                }
            }
            Assert.Equal(52, doc.RootElement.GetProperty("oeuvres").GetArrayLength());
            Assert.Equal(2624, prices);
            Assert.Equal(133, combos.Count);
        }

        // ---------- Plancher 50 %, arrondi au 9 supérieur ----------

        [Theory]
        [InlineData("75.94", 79)] [InlineData("79", 79)] [InlineData("79.01", 89)] [InlineData("80", 89)]
        [InlineData("100", 109)] [InlineData("0.5", 9)] [InlineData("118.2", 119)]
        public void UpToNine(string x, int expected) => Assert.Equal(expected, PriceRounding.UpToNine(decimal.Parse(x, CultureInfo.InvariantCulture)));

        [Fact]
        public void MinPrice_is_the_first_price_ending_in_9_at_50_percent()
        {
            Assert.Equal(79, MarginFloor.MinPrice(27.24m, Fees));   // toile 20 x 20 : (27,24 + 0,25) / 0,362 = 75,94
            Assert.Equal(449, MarginFloor.MinPrice(160.56m, Fees));  // toile 70 x 70 (exemple de Min's)
            Assert.True(MarginFloor.Rate(69, 27.24m, Fees) < 0.50m);
            Assert.Equal(32.688m, MarginFloor.PaidCost(27.24m, Fees));
            Assert.Equal(27.24m, MarginFloor.PaidCost(27.24m, Fees with { VatFranchise = false }));
        }

        // ---------- Garde-fous de la saisie (un test par refus) ----------

        private static (List<PriceLadderEntry> Ladder, PriceLadderEntry Entry) Square(string finish, string size)
        {
            var l = Seed();
            return (l, l.Single(e => e.Ratio == "1:1" && e.Finish == finish && e.Size == size));
        }

        private static List<string> Codes(PriceLadderEntry e, int price, List<PriceLadderEntry> l, decimal? cost = -1)
            => PriceLadderRules.Validate(e, price, l, cost == -1 ? Costs()(e) : cost, Fees).Select(x => x.Code).ToList();

        [Fact]
        public void A_valid_change_is_accepted()
        {
            var (l, e) = Square(PriceLadderFinishes.CanvasBare, "50x50");
            Assert.Empty(Codes(e, 219, l));
        }

        [Fact]
        public void Refused_when_not_ending_in_9() { var (l, e) = Square(PriceLadderFinishes.CanvasBare, "50x50"); Assert.Equal(new[] { "fin-9" }, Codes(e, 210, l)); }

        [Fact]
        public void Refused_below_50_percent()
        {
            var (l, e) = Square(PriceLadderFinishes.PaperFramed, "70x70"); // papier : 50 %, coût payé 108,59 € → plancher 309 €
            Assert.Contains("sous-plancher", Codes(e, 299, l));
            Assert.Empty(Codes(e, 309, l));
        }

        // ---------- R065 (Min's, Telegram 24/12/2026 05:02 puis 05:14 « ta reco ») : toiles d'au moins 4 600 cm² à 35 % minimum ----------

        [Fact]
        public void Large_canvas_band_is_35_percent_the_rest_stays_at_50()
        {
            Assert.Equal(4600m, Fees.LargeCanvasMinAreaCm2);                    // seuil par défaut (Min's 05:14)
            Assert.Equal(0.50m, Fees.MinRateFor("toile", 4599m));               // borne : 4 599 cm² = 50 %
            Assert.Equal(0.35m, Fees.MinRateFor("toile", 4600m));               // borne : 4 600 cm² = 35 %
            Assert.Equal(0.35m, Fees.MinRateFor("toile", 61m * 76.2m));         // 4 648 cm² : grande toile
            Assert.Equal(0.35m, Fees.MinRateFor("toile", 55.9m * 83.8m));       // 4 684 cm² : grande toile
            Assert.Equal(0.35m, Fees.MinRateFor("toile", 71.1m * 71.1m));
            Assert.Equal(0.50m, Fees.MinRateFor("toile", 53.3m * 71.1m));       // 70x55 réel 3 790 cm²
            Assert.Equal(0.50m, Fees.MinRateFor("papier", 100m * 100m));        // le papier reste à 50 %
            var l = Seed();
            var framed = l.Single(e => e.Ratio == "1:1" && e.Finish == PriceLadderFinishes.CanvasFramed && e.Size == "70x70");
            Assert.Equal(0.35m, Fees.MinRateFor(framed));                        // toile encadrée comprise
            Assert.Equal(319, MarginFloor.MinPrice(160.56m, Fees, "toile", "70x70")); // (160,56 + 0,25) / 0,512 = 314,1
            Assert.Equal(449, MarginFloor.MinPrice(160.56m, Fees, "toile", "70x55")); // 3 790 cm² : 50 %
        }

        [Fact]
        public void Large_canvas_accepts_35_to_40_percent_and_refuses_below_35()
        {
            var (l, e) = Square(PriceLadderFinishes.CanvasBare, "70x70"); // coût payé 160,56 € → plancher 35 % = 319 €
            Assert.Contains("sous-plancher", Codes(e, 309, l));
            Assert.Empty(Codes(e, 319, l));
            Assert.Empty(Codes(e, 329, l));                                        // prix R065 (37,3 %)
            Assert.Contains("35,0 %", PriceLadderRules.Validate(e, 309, l, 160.56m, Fees).Single(x => x.Code == "sous-plancher").Message);
            var (lp, paper) = Square(PriceLadderFinishes.PaperFramed, "100x100");  // papier 100 x 100 à 40 % : refusé (50 %)
            Assert.Contains("sous-plancher", Codes(paper, 449, lp));
        }

        [Fact]
        public void Margin_settings_outside_the_rules_are_refused()
        {
            Assert.Throws<ArgumentException>(() => (Fees with { LargeCanvasMinMarginRate = 0.30m }).Checked());
            Assert.Throws<ArgumentException>(() => (Fees with { MinMarginRate = 0.34m, LargeCanvasMinMarginRate = 0.34m }).Checked());
            Assert.Throws<ArgumentException>(() => (Fees with { LargeCanvasMinMarginRate = 0.55m }).Checked());
            Assert.Throws<ArgumentException>(() => (Fees with { MinMarginRate = 0.40m }).Checked());              // général sous 50 %
            Assert.Throws<ArgumentException>(() => (Fees with { MinMarginRate = 0.499m }).Checked());
            Assert.Throws<ArgumentException>(() => (Fees with { LargeCanvasMinAreaCm2 = 1m }).Checked());         // toutes les toiles à 35 %
            Assert.Throws<ArgumentException>(() => (Fees with { LargeCanvasMinAreaCm2 = 4599m }).Checked());      // borne basse
            Assert.Contains("LargeCanvasMinAreaCm2", Assert.Single((Fees with { LargeCanvasMinAreaCm2 = 4599m }).Problems()));
            Assert.Empty(Fees.Problems());
            Assert.Empty((Fees with { MinMarginRate = 0.55m }).Problems());
            Assert.Equal(0.40m, (Fees with { LargeCanvasMinMarginRate = 0.40m }).Checked().MinRateFor("toile", 6000m));
            // Le seuil ne peut que monter : 4 900 (70 × 70) reste possible en une ligne de config.
            var f4900 = (Fees with { LargeCanvasMinAreaCm2 = 4900m }).Checked();
            Assert.Equal(0.50m, f4900.MinRateFor("toile", 4899m));
            Assert.Equal(0.35m, f4900.MinRateFor("toile", 4900m));
            Assert.Equal(0.50m, f4900.MinRateForFormat("toile", "75x60"));   // 61 × 76,2 = 4 648 cm²
            Assert.Equal(0.35m, f4900.MinRateForFormat("toile", "80x60"));   // 61 × 81,3 = 4 959 cm² (réel), pas 4 800
        }

        [Fact]
        public void Engine_and_ladder_use_the_same_real_area()
        {
            var l = Seed();
            var e = l.Single(x => x.Ratio == "3:4" && x.Finish == PriceLadderFinishes.CanvasBare && x.Size == "80x60");
            Assert.Equal(e.AreaCm2, FormatArea.Cm2("toile", "80x60", l));        // grille en base
            Assert.Equal(e.AreaCm2, FormatArea.Cm2("toile", "80x60"));           // sans grille : l'échelle validée
            Assert.Equal(61m * 81.3m, e.AreaCm2);                                 // 4 959,3 cm², jamais 4 800
            Assert.Equal(Fees.MinRateFor(e), Fees.MinRateForFormat("toile", "80x60", l));
            Assert.Equal(2500m, FormatArea.Cm2("papier", "50x50", new List<PriceLadderEntry>()));
            Assert.Equal(999m, FormatArea.Cm2("toile", "999x1"));                 // format inconnu : le code
            Assert.Equal(0m, FormatArea.Cm2("toile", "illisible"));              // 0 = tranche générale (la plus haute)
            Assert.Equal(0.50m, Fees.MinRateForFormat("toile", "illisible"));
            // Pour CHAQUE ligne de l'échelle : moteur et grille donnent la même tranche.
            foreach (var x in l) Assert.Equal(Fees.MinRateFor(x), Fees.MinRateForFormat(PriceLadderFinishes.SupportOf(x.Finish), x.Size, l));
            foreach (var x in l) Assert.Equal(Fees.MinRateFor(x), Fees.MinRateForFormat(PriceLadderFinishes.SupportOf(x.Finish), x.Size));
        }

        [Fact]
        public void Two_surfaces_for_one_format_are_refused()
        {
            var l = Seed();
            l.Single(x => x.Ratio == "4:3" && x.Finish == PriceLadderFinishes.CanvasBare && x.Size == "80x60").WidthCm = 80m;
            Assert.Contains(PriceLadderRules.ValidateAll(l, Costs(), Fees), x => x.Code == PriceLadderErrorCodes.Dimensions);
            Assert.DoesNotContain(PriceLadderRules.ValidateAll(Seed(), Costs(), Fees), x => x.Code == PriceLadderErrorCodes.Dimensions);
        }

        [Fact]
        public void Monday_import_on_a_large_canvas_raises_only_to_the_35_percent_floor()
        {
            var l = Seed();
            // 70 x 70 toile nue : coût payé 160,56 → 250 € ; 35 % → (250,25) / 0,512 = 488,8 → 489 € (et non 709 € à 50 %)
            var raises = PriceLadderCostUpdate.Plan(l, Costs(new() { [("1:1", PriceLadderFinishes.CanvasBare, "70x70")] = 250m }), Fees);
            var r = raises.Single(x => x.Entry.Finish == PriceLadderFinishes.CanvasBare && x.Entry.Size == "70x70");
            Assert.Equal(489, r.NewPrice);
            Assert.Equal(0.35m, r.MinRate);
            Assert.Contains("35,0 %", PriceLadderCostUpdate.AlertText(raises));
            // 80 x 80 (339 €) n'est relevée que pour rester au-dessus du 70 x 70, pas pour son coût
            var next = raises.Single(x => x.Entry.Finish == PriceLadderFinishes.CanvasBare && x.Entry.Size == "80x80");
            Assert.Equal((499, PriceLadderChangeReasons.CostOrder), (next.NewPrice, next.Reason));
            Assert.DoesNotContain(raises, x => x.Entry.Size == "50x50");
        }

        [Fact]
        public void Refused_when_the_cost_is_unknown() { var (l, e) = Square(PriceLadderFinishes.CanvasBare, "50x50"); Assert.Equal(new[] { "cout-inconnu" }, Codes(e, 219, l, null)); }

        [Fact]
        public void Refused_when_not_strictly_increasing_with_size()
        {
            var (l, e) = Square(PriceLadderFinishes.CanvasBare, "50x50"); // voisins 119 et 329
            Assert.Contains("taille", Codes(e, 119, l));   // égal au plus petit
            Assert.Contains("taille", Codes(e, 329, l));   // égal au plus grand
            Assert.Contains("taille", Codes(e, 339, l));
            Assert.Empty(Codes(e, 129, l));
            Assert.Empty(Codes(e, 299, l));
        }

        [Fact]
        public void Refused_when_framed_canvas_is_not_dearer_than_bare_canvas()
        {
            var (l, framed) = Square(PriceLadderFinishes.CanvasFramed, "20x20"); // toile nue 79 €, encadrée 129 €
            l.Single(e => e.Ratio == "1:1" && e.Finish == PriceLadderFinishes.CanvasBare && e.Size == "20x20").Price = 99;
            Assert.Contains("cadre", Codes(framed, 99, l, 0m));
            Assert.DoesNotContain("cadre", Codes(framed, 109, l, 0m));
            var bare = l.Single(e => e.Ratio == "1:1" && e.Finish == PriceLadderFinishes.CanvasBare && e.Size == "30x30");
            Assert.Contains("cadre", Codes(bare, 169, l)); // toile nue 30 x 30 au prix de l'encadrée (169 €)
        }

        // ---------- Moteur : grille, sinon calcul actuel ----------

        [Fact]
        public void Engine_uses_the_scale_and_falls_back_to_the_current_calculation()
        {
            var l = Seed();
            Assert.Equal("4:5", PriceLadderRatios.Of(1920, 2400));
            Assert.Equal("2:1", PriceLadderRatios.Of(4000, 2000));
            Assert.Null(PriceLadderRatios.Of(1000, 1100)); // 9 % de 1:1 : aucune proportion
            Assert.Equal(79m, PriceLadderPricing.PriceFor(l, "4:5", "toile", "aucun", "25x20", 0m, () => 1m));
            Assert.Equal(139m, PriceLadderPricing.PriceFor(l, "4:5", "toile", "chene", "25x20", 0m, () => 1m));
            Assert.Equal(229m, PriceLadderPricing.PriceFor(l, "4:5", "papier", "noir", "50x40", 0m, () => 1m));
            Assert.Equal(42m, PriceLadderPricing.PriceFor(l, "4:5", "papier", "aucun", "50x40", 0m, () => 42m)); // papier roulé : hors grille
            Assert.Equal(42m, PriceLadderPricing.PriceFor(l, "4:5", "toile", "aucun", "999x1", 0m, () => 42m));  // format nouveau
            Assert.Equal(42m, PriceLadderPricing.PriceFor(l, null, "toile", "aucun", "25x20", 0m, () => 42m));    // proportion hors règle
            Assert.Equal(42m, PriceLadderPricing.PriceFor(new List<PriceLadderEntry>(), "4:5", "toile", "aucun", "25x20", 0m, () => 42m));
            Assert.Equal(269m, PriceLadderPricing.PriceFor(l, "1:1", "papier", "noir", "50x50", 10m, () => 1m)); // passe-partout ajouté
        }

        [Fact]
        public void Quote_order_and_stripe_never_fall_back_when_the_ladder_is_unreadable()
        {
            var ok = PriceLadderSnapshot.Of(Seed());
            // Affichage seulement : grille illisible → calcul actuel.
            Assert.Equal(209m, PriceLadderPricing.DisplayPriceFor(PriceLadderSnapshot.Unreadable, "1:1", "toile", "aucun", "70x70", 0m, () => 209m));
            // Devis / commande / Stripe : 70 × 70 affiché 329 €, jamais 209 € recalculé.
            Assert.Equal(329m, PriceLadderPricing.OrderPriceFor(ok, "1:1", "toile", "aucun", "70x70", 0m, () => 209m));
            Assert.Throws<PriceLadderUnavailableException>(() => PriceLadderPricing.OrderPriceFor(PriceLadderSnapshot.Unreadable, "1:1", "toile", "aucun", "70x70", 0m, () => 209m));
            var empty = PriceLadderSnapshot.Of(new List<PriceLadderEntry>());   // table vide = anomalie
            Assert.False(empty.Readable);
            Assert.Throws<PriceLadderUnavailableException>(() => PriceLadderPricing.RequireForOrder(empty));
            var computed = false;
            Assert.Throws<PriceLadderUnavailableException>(() => PriceLadderPricing.OrderPriceFor(empty, "1:1", "toile", "aucun", "70x70", 0m, () => { computed = true; return 1m; }));
            Assert.False(computed);                                                // aucun calcul de repli
            Assert.Equal(42m, PriceLadderPricing.OrderPriceFor(ok, "4:5", "papier", "aucun", "50x40", 0m, () => 42m)); // hors grille lisible : comme l'affichage
        }

        // ---------- Import Printumo du lundi ----------

        [Fact]
        public void A_cost_increase_raises_to_the_floor_keeps_the_order_and_never_lowers()
        {
            var l = Seed();
            // toile nue 1:1 80 x 80 (grande toile, R065 35 %) : coût payé 162,36 → 330 € : plancher 649 €, au-dessus du 100 x 100 (349 €) et de l'encadrée (419 €)
            var raises = PriceLadderCostUpdate.Plan(l, Costs(new() { [("1:1", PriceLadderFinishes.CanvasBare, "80x80")] = 330m }), Fees);
            var byKey = raises.ToDictionary(r => (r.Entry.Finish, r.Entry.Size), r => r);
            Assert.Equal(649, byKey[(PriceLadderFinishes.CanvasBare, "80x80")].NewPrice);
            Assert.Equal(PriceLadderChangeReasons.CostFloor, byKey[(PriceLadderFinishes.CanvasBare, "80x80")].Reason);
            Assert.True(byKey[(PriceLadderFinishes.CanvasBare, "100x100")].NewPrice > byKey[(PriceLadderFinishes.CanvasBare, "80x80")].NewPrice);
            Assert.Equal(PriceLadderChangeReasons.CostOrder, byKey[(PriceLadderFinishes.CanvasBare, "100x100")].Reason);
            Assert.True(byKey[(PriceLadderFinishes.CanvasFramed, "80x80")].NewPrice > byKey[(PriceLadderFinishes.CanvasBare, "80x80")].NewPrice);
            Assert.All(raises, r => Assert.True(r.NewPrice > r.OldPrice && PriceRounding.EndsInNine(r.NewPrice)));
            foreach (var r in raises) r.Entry.Price = r.NewPrice;
            Assert.Empty(PriceLadderRules.ValidateAll(l, Costs(new() { [("1:1", PriceLadderFinishes.CanvasBare, "80x80")] = 330m }), Fees));
            Assert.Empty(PriceLadderCostUpdate.Plan(l, Costs(new() { [("1:1", PriceLadderFinishes.CanvasBare, "80x80")] = 330m }), Fees)); // rejouable
            Assert.Contains("80x80", PriceLadderCostUpdate.AlertText(raises));
        }

        [Fact]
        public void A_cost_decrease_or_an_unknown_cost_changes_nothing()
        {
            var l = Seed();
            Assert.Empty(PriceLadderCostUpdate.Plan(l, Costs(new() { [("1:1", PriceLadderFinishes.CanvasBare, "80x80")] = 1m }), Fees));
            Assert.Empty(PriceLadderCostUpdate.Plan(l, _ => null, Fees));
            Assert.Null(PriceLadderCostUpdate.AlertText(new List<PriceLadderRaise>()));
        }

        // ---------- CSV ----------

        [Fact]
        public void Csv_round_trip_and_refusals()
        {
            var (rows, errors) = PriceLadderCsv.Parse(PriceLadderCsv.Format(Seed()));
            Assert.Empty(errors);
            Assert.Equal(Seed().Select(e => (e.Ratio, e.Finish, e.Size, e.Price)), rows.Select(e => (e.Ratio, e.Finish, e.Size, e.Price)));
            Assert.Equal(133, PriceLadderCsv.Parse(Fixture("echelle-premium.csv")).Rows.Count); // le CSV du lot s'importe tel quel
            Assert.NotEmpty(PriceLadderCsv.Parse("ratio,finition\n").Errors);
            Assert.NotEmpty(PriceLadderCsv.Parse(PriceLadderCsv.Header + "\n1:1,toile,toile-nue,20x20,20.3,20.3,79.5\n").Errors);
            Assert.NotEmpty(PriceLadderCsv.Parse(PriceLadderCsv.Header + "\n7:3,toile,toile-nue,20x20,20.3,20.3,79\n").Errors);
        }
    }

    public class PriceLadderServiceTests
    {
        private sealed class Repo : IPriceLadderRepository
        {
            public List<PriceLadderEntry> Rows = PriceLadderSeed.Entries(new DateTime(2026, 12, 24));
            public List<PriceLadderChange> History = new();
            public int Saves;
            public Task<List<PriceLadderEntry>> AllAsync(CancellationToken ct = default) => Task.FromResult(Rows);
            public Task SaveAsync(IReadOnlyList<PriceLadderEntry> changed, IReadOnlyList<PriceLadderEntry> added, IReadOnlyList<PriceLadderChange> history, CancellationToken ct = default)
            {
                Saves++;
                foreach (var c in changed) Rows[Rows.FindIndex(r => r.Id == c.Id)] = c;
                Rows.AddRange(added); History.AddRange(history);
                return Task.CompletedTask;
            }
            public Task<List<PriceLadderChange>> HistoryAsync(int take, CancellationToken ct = default) => Task.FromResult(History.TakeLast(take).ToList());
        }

        private sealed class CostsFake : IPriceLadderCosts
        {
            public decimal Factor = 1m;
            public Task<Func<PriceLadderEntry, decimal?>> PaidCostsAsync(CancellationToken ct = default)
            {
                var csv = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pricing", "Fixtures", "echelle-premium.csv"))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.Split(','))
                    .ToDictionary(c => (c[0], c[2], c[3]), c => decimal.Parse(c[8], CultureInfo.InvariantCulture));
                return Task.FromResult<Func<PriceLadderEntry, decimal?>>(e => csv.TryGetValue((e.Ratio, e.Finish, e.Size), out var v) ? v * Factor : null);
            }
        }

        private sealed class Alerts : IPriceLadderAlerts
        {
            public List<string> Sent = new();
            public Task SendAsync(string text, CancellationToken ct = default) { Sent.Add(text); return Task.CompletedTask; }
        }

        private static (PriceLadderService S, Repo R, CostsFake C, Alerts A) Make()
        {
            var r = new Repo(); var c = new CostsFake(); var a = new Alerts();
            return (new PriceLadderService(r, c, a, MarginFees.Standard, () => new DateTime(2026, 12, 28, 4, 0, 0, DateTimeKind.Utc)), r, c, a);
        }

        [Fact]
        public void The_service_refuses_bad_settings_at_construction()
            => Assert.Throws<ArgumentException>(() => new PriceLadderService(new Repo(), new CostsFake(), new Alerts(), MarginFees.Standard with { MinMarginRate = 0.40m }));

        private static int IdOf(Repo r, string ratio, string finish, string size) => r.Rows.Single(e => e.Ratio == ratio && e.Finish == finish && e.Size == size).Id;

        [Fact]
        public async Task Refused_update_writes_nothing_and_accepted_update_keeps_history()
        {
            var (s, r, _, _) = Make();
            var id = IdOf(r, "1:1", PriceLadderFinishes.CanvasBare, "50x50");
            var refused = await s.UpdatePriceAsync(id, 210, "min");
            Assert.False(refused.Ok);
            Assert.Equal(0, r.Saves);
            var ok = await s.UpdatePriceAsync(id, 219, "min");
            Assert.True(ok.Ok);
            Assert.Equal(219, r.Rows.Single(e => e.Id == id).Price);
            var h = Assert.Single(r.History);
            Assert.Equal((209, 219, PriceLadderChangeReasons.Admin, "min"), (h.OldPrice!.Value, h.NewPrice, h.Reason, h.Actor));
        }

        [Fact]
        public async Task Import_dry_run_writes_nothing_and_a_bad_grid_is_refused_whole()
        {
            var (s, r, _, _) = Make();
            var csv = PriceLadderCsv.Format(r.Rows.Select(e => new PriceLadderEntry { Ratio = e.Ratio, Support = e.Support, Finish = e.Finish, Size = e.Size, WidthCm = e.WidthCm, HeightCm = e.HeightCm, Price = e.Size == "50x50" && e.Finish == PriceLadderFinishes.CanvasBare ? 219 : e.Price }));
            var dry = await s.ImportAsync(csv, dryRun: true, "min");
            Assert.True(dry.Ok); Assert.Equal(1, dry.Changed); Assert.Equal(0, r.Saves);
            Assert.Equal(209, r.Rows.Single(e => e.Ratio == "1:1" && e.Finish == PriceLadderFinishes.CanvasBare && e.Size == "50x50").Price);
            var bad = await s.ImportAsync(PriceLadderCsv.Header + "\n1:1,toile,toile-nue,80x80,81.3,81.3,439\n", dryRun: false, "min");
            Assert.False(bad.Ok); Assert.Equal(0, r.Saves);
            var real = await s.ImportAsync(csv, dryRun: false, "min");
            Assert.True(real.Ok); Assert.Equal(1, r.Saves); Assert.Single(r.History);
        }

        [Fact]
        public async Task Monday_import_raises_alerts_once_and_is_replayable()
        {
            var (s, r, c, a) = Make();
            Assert.Empty(await s.ApplyCostChangesAsync("import-printumo"));
            Assert.Empty(a.Sent);
            c.Factor = 1.25m; // tous les coûts +25 %
            var raises = await s.ApplyCostChangesAsync("import-printumo");
            Assert.NotEmpty(raises);
            Assert.Single(a.Sent);
            Assert.Equal(raises.Count, r.History.Count);
            Assert.Empty(PriceLadderRules.ValidateAll(r.Rows, (await c.PaidCostsAsync())!, MarginFees.Standard));
            Assert.Empty(await s.ApplyCostChangesAsync("import-printumo"));
            Assert.Single(a.Sent);
        }
    }
}
