using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Tests.Pricing
{
    /// <summary>
    /// Lot A (20/12/2026) : les toiles se jugent sur leur taille réelle Printumo (pouces × 25,4), jamais sur le libellé.
    /// Tables écrites EN LITTÉRAL (référence publique des size_id Printumo, lue le 20/12/2026).
    /// </summary>
    public class RealPrintSizesTests
    {
        private const double Tolerance = 0.03;

        // Tous les codes de toile de la configuration d'exemple (sauf 60x45, size_id 67 absent de la référence publique).
        public static readonly string[] CanvasCodes =
        {
            "20x20", "25x20", "30x20", "30x30", "40x30", "50x25", "45x30", "50x40", "55x40", "60x40", "50x50", "65x50",
            "70x50", "80x45", "75x50", "70x55", "75x60", "85x55", "80x60", "70x70", "100x50", "90x60", "90x65", "90x70",
            "80x80", "120x60", "105x70", "100x75", "105x75", "100x80", "125x65", "120x70", "120x80", "100x100", "150x75",
            "125x90", "125x100", "140x100", "120x120", "140x105", "165x90", "150x100", "150x120", "135x135", "160x115",
            "165x120", "180x125",
        };

        // Papier de la configuration d'exemple (tailles métriques exactes).
        public static readonly string[] PaperCodes =
        {
            "14.8x10.5", "21x14.8", "30.5x20.3", "29.7x21", "40x30", "40.6x30.5", "42x29.7", "40x40", "50x40", "59.4x42",
            "50x50", "61x45.7", "70x50", "70x70", "84.1x59.4", "91.4x61", "100x70", "100x100", "140x100",
        };

        [Theory]
        // code, pouces (grand × petit), mm attendus = pouces × 25,4 arrondis
        [InlineData("20x20", 8, 8, 203, 203)]
        [InlineData("25x20", 10, 8, 254, 203)]
        [InlineData("30x20", 12, 8, 305, 203)]
        [InlineData("30x30", 12, 12, 305, 305)]
        [InlineData("40x30", 16, 12, 406, 305)]
        [InlineData("50x25", 20, 10, 508, 254)]
        [InlineData("45x30", 18, 12, 457, 305)]
        [InlineData("50x40", 20, 15, 508, 381)]
        [InlineData("55x40", 21, 15, 533, 381)]
        [InlineData("60x40", 24, 16, 610, 406)]
        [InlineData("50x50", 20, 20, 508, 508)]
        [InlineData("65x50", 25, 20, 635, 508)]
        [InlineData("70x50", 28, 20, 711, 508)]
        [InlineData("80x45", 32, 18, 813, 457)]
        [InlineData("75x50", 30, 20, 762, 508)]
        [InlineData("70x55", 28, 21, 711, 533)]
        [InlineData("75x60", 30, 24, 762, 610)]
        [InlineData("85x55", 33, 22, 838, 559)]
        [InlineData("80x60", 32, 24, 813, 610)]
        [InlineData("70x70", 28, 28, 711, 711)]
        [InlineData("100x50", 40, 20, 1016, 508)]
        [InlineData("90x60", 36, 24, 914, 610)]
        [InlineData("90x65", 35, 25, 889, 635)]
        [InlineData("90x70", 36, 27, 914, 686)]
        [InlineData("80x80", 32, 32, 813, 813)]
        [InlineData("120x60", 48, 24, 1219, 610)]
        [InlineData("105x70", 42, 28, 1067, 711)]
        [InlineData("100x75", 40, 30, 1016, 762)]
        [InlineData("105x75", 42, 30, 1067, 762)]
        [InlineData("100x80", 40, 32, 1016, 813)]
        [InlineData("125x65", 50, 25, 1270, 635)]
        [InlineData("120x70", 48, 27, 1219, 686)]
        [InlineData("120x80", 48, 32, 1219, 813)]
        [InlineData("100x100", 40, 40, 1016, 1016)]
        [InlineData("150x75", 60, 30, 1524, 762)]
        [InlineData("125x90", 49, 35, 1245, 889)]
        [InlineData("125x100", 50, 40, 1270, 1016)]
        [InlineData("140x100", 56, 40, 1422, 1016)]
        [InlineData("120x120", 48, 48, 1219, 1219)]
        [InlineData("140x105", 56, 42, 1422, 1067)]
        [InlineData("165x90", 64, 36, 1626, 914)]
        [InlineData("150x100", 60, 40, 1524, 1016)]
        [InlineData("150x120", 60, 48, 1524, 1219)]
        [InlineData("135x135", 53, 53, 1346, 1346)]
        [InlineData("160x115", 63, 45, 1600, 1143)]
        [InlineData("165x120", 64, 48, 1626, 1219)]
        [InlineData("180x125", 70, 50, 1778, 1270)]
        public void Every_canvas_is_inches_times_25_4(string code, int longIn, int shortIn, int longMm, int shortMm)
        {
            Assert.Equal((longIn, shortIn), RealPrintSizes.CanvasInches[code]);
            Assert.Equal((longMm, shortMm), RealPrintSizes.Mm("toile", code));
        }

        [Fact]
        public void Canvas_table_has_exactly_the_tested_codes()
            => Assert.Equal(CanvasCodes.OrderBy(c => c), RealPrintSizes.CanvasInches.Keys.OrderBy(c => c));

        [Fact]
        public void Unknown_canvas_code_has_no_real_size_and_is_not_sold()
        {
            Assert.Null(RealPrintSizes.Mm("toile", "60x45"));
            Assert.Empty(Sizes("toile", 4.0 / 3, "60x45"));
        }

        [Theory]
        [InlineData("61x45.7", 610, 457)]
        [InlineData("40.6x30.5", 406, 305)]
        [InlineData("50x40", 500, 400)]
        public void Paper_stays_metric(string code, int longMm, int shortMm)
            => Assert.Equal((longMm, shortMm), RealPrintSizes.Mm("papier", code));

        private static List<OfferSize> Sizes(string support, double ratio, params string[] codes)
            => PricingEngine.SizesFor(support, codes.Select(c => new PrintCost { Provider = "t", Support = support, Size = c, CostCents = 1000 }).ToList(),
                ratio, Tolerance, landscape: true, supportHasMats: false);

        private static string[] CanvasFor(int w, int h)
            => Sizes("toile", Math.Max(w, h) / (double)Math.Min(w, h), CanvasCodes).Select(s => s.Code).ToArray();

        [Fact]
        public void Image_4_3_gets_70x55_and_no_longer_65x50()
        {
            var codes = CanvasFor(4000, 3000);
            Assert.Contains("70x55", codes);
            Assert.DoesNotContain("65x50", codes);
        }

        [Fact]
        public void Image_5_4_gets_65x50_and_not_70x55()
        {
            var codes = CanvasFor(5000, 4000);
            Assert.Contains("65x50", codes);
            Assert.DoesNotContain("70x55", codes);
        }

        [Fact]
        public void Labels_50x40_and_90x70_are_4_3_products_never_sold_to_a_5_4_image()
        {
            // size_id 24 = 20 × 15″ et 27 = 36 × 27″ (4:3). Les 20 × 16″ / 35 × 28″ (5:4) n'ont pas de code au site.
            var five4 = CanvasFor(5000, 4000);
            Assert.DoesNotContain("50x40", five4);
            Assert.DoesNotContain("90x70", five4);
            var four3 = CanvasFor(4000, 3000);
            Assert.Contains("50x40", four3);
            Assert.Contains("90x70", four3);
        }

        [Fact]
        public void Canvas_mm_shown_to_the_client_are_the_real_ones()
        {
            var s = Sizes("toile", 1.25, "65x50").Single();
            Assert.Equal((635, 508), (s.WidthMm, s.HeightMm));
        }

        // Liste FIGÉE des toiles par famille, avec la table réelle (relevée le 20/12/2026). Avant la correction, les
        // différences étaient : 4:3 gagne 50x40, 90x70 et perd 65x50 ; 5:4 perd 50x40, 70x55, 90x70 et gagne 65x50 ;
        // 3:2 gagne 85x55 ; 2:1 gagne 125x65 (voir compte rendu).
        [Theory]
        [InlineData(3000, 2000, "30x20,45x30,60x40,75x50,85x55,90x60,105x70,120x80,150x100")]
        [InlineData(3000, 3000, "20x20,30x30,50x50,70x70,80x80,100x100,120x120,135x135")]
        [InlineData(4000, 2000, "50x25,100x50,120x60,125x65,150x75")]
        [InlineData(4000, 3000, "40x30,50x40,70x55,80x60,90x70,100x75,140x105,165x120")]
        [InlineData(5000, 4000, "25x20,65x50,75x60,100x80,125x100,150x120")]
        public void Canvas_families_are_frozen(int w, int h, string expected)
            => Assert.Equal(expected, string.Join(",", CanvasFor(w, h)));
    }

    /// <summary>Lot B : tranche du fichier signé, par largeur horizontale réellement imprimée.</summary>
    public class SignatureTrancheTests
    {
        [Theory]
        [InlineData(279, "P")]
        [InlineData(280, "M")]
        [InlineData(659, "M")]
        [InlineData(660, "G")]
        [InlineData(254, "P")]   // toile 10 × 8″ en paysage
        [InlineData(635, "M")]   // « 65x50 » en paysage
        [InlineData(711, "G")]   // « 70x55 » en paysage
        [InlineData(533, "M")]   // « 70x55 » en portrait
        [InlineData(700, "G")]   // passe-partout 100 × 100 (tirage 70 × 70)
        [InlineData(500, "M")]   // 70 × 70 sous passe-partout (tirage 50 × 50)
        public void Bounds(int widthMm, string tranche) => Assert.Equal(tranche, SignatureTranche.ForWidthMm(widthMm));

        [Theory]
        [InlineData("toile", "25x20", true, null, "P")]
        [InlineData("toile", "65x50", true, null, "M")]
        [InlineData("toile", "70x55", true, null, "G")]
        [InlineData("toile", "70x55", false, null, "M")]
        [InlineData("papier", "100x100", true, "blanc", "G")]
        [InlineData("papier", "70x70", true, "blanc", "M")]
        [InlineData("papier", "61x45.7", true, "blanc", "M")]   // tirage 40,6 × 30,5
        [InlineData("papier", "100x100", true, null, "G")]
        public void Line_tranche_uses_real_size_orientation_and_mat(string support, string size, bool landscape, string? mat, string tranche)
            => Assert.Equal(tranche, SignatureTranche.For(support, size, landscape, mat));

        [Fact]
        public void Unknown_size_or_mat_rule_gives_no_tranche()
        {
            Assert.Null(SignatureTranche.For("toile", "60x45", true, null));
            Assert.Null(SignatureTranche.For("papier", "40x30", true, "blanc"));
        }

        // ---- Lot C : tranches requises = celles des formats proposés à la vente (même calcul que la fiche publique).
        private static readonly CatalogSupport Paper = new("papier", "Papier", "", new[] { new CatalogFrame("noir", "Noir") },
            new[] { new CatalogFrame("blanc", "Passe-partout blanc") }, AlwaysFramed: true);
        private static readonly CatalogSupport Canvas = new("toile", "Toile", "", new[] { new CatalogFrame("aucun", "Sans cadre") },
            Array.Empty<CatalogFrame>(), AlwaysFramed: false);

        private static IReadOnlyList<string> Required(int w, int h)
        {
            var costs = RealPrintSizesTests.CanvasCodes.Select(c => new PrintCost { Provider = "t", Support = "toile", Size = c, Framed = false, CostCents = 1000 })
                .Concat(RealPrintSizesTests.PaperCodes.Select(c => new PrintCost { Provider = "t", Support = "papier", Size = c, Framed = true, CostCents = 1000 }))
                .ToList();
            var offer = PricingEngine.BuildOffer(100m, w / (double)h, new[] { Paper, Canvas }, costs, new PricingSettings(), _ => true);
            return SignatureTranche.Required(offer, SignatureTranche.IsLandscape(w, h));
        }

        [Fact]
        public void Landscape_3_2_requires_M_and_G_only() => Assert.Equal(new[] { "M", "G" }, Required(3000, 2000));

        [Fact]
        public void Square_requires_P_M_and_G() => Assert.Equal(new[] { "P", "M", "G" }, Required(3000, 3000));
    }
}
