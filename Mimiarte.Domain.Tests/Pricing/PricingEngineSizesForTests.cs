using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Tests.Pricing
{
    /// <summary>
    /// Règle des 3 % (Min's, 17/12/2026) : un format n'est proposé que si |format ÷ image − 1| ≤ 3 %
    /// (grand côté ÷ petit côté). Plus aucun repli « famille la plus proche jusqu'à 8 % de recadrage ».
    /// </summary>
    public class PricingEngineSizesForTests
    {
        private const double Tolerance = 0.03;   // = PricingSettings.RatioTolerance par défaut

        private static PrintCost Cost(string support, string size, bool framed = false, int cents = 1000)
            => new() { Provider = "test", Support = support, Size = size, Framed = framed, CostCents = cents };

        private static List<OfferSize> Sizes(double imageLongOverShort, params string[] sizes)
            => PricingEngine.SizesFor("papier", sizes.Select(s => Cost("papier", s)).ToList(),
                imageLongOverShort, Tolerance, landscape: true, supportHasMats: false);

        private static double Ratio(int width, int height) => Math.Max(width, height) / (double)Math.Min(width, height);

        [Fact]
        public void Default_tolerance_is_3_percent()
            => Assert.Equal(0.03, new PricingSettings().RatioTolerance);

        [Fact]
        public void Format_at_2_9_percent_is_accepted()
        {
            // Image 3:2 (1,5) ; format 154,35 × 100 → 1,5435 = 1,5 × 1,029.
            var sizes = Sizes(1.5, "154.35x100");
            Assert.Single(sizes);
            Assert.True(sizes[0].Exact);
        }

        [Fact]
        public void Format_at_3_1_percent_is_refused()
            => Assert.Empty(Sizes(1.5, "154.65x100"));   // 1,5465 = 1,5 × 1,031

        [Fact]
        public void Format_exactly_at_3_percent_is_accepted()
            => Assert.Single(Sizes(1.5, "154.5x100"));   // 1,545 = 1,5 × 1,03 : borne incluse

        [Theory]
        [InlineData(3000, 1999, true)]    // image 1,50075 → écart 2,95 %
        [InlineData(3000, 2000, true)]    // image 1,5     → écart 3,00 % (borne)
        [InlineData(3000, 2001, false)]   // image 1,49925 → écart 3,05 %
        public void Bound_at_3_percent_to_one_pixel(int width, int height, bool accepted)
        {
            var sizes = Sizes(Ratio(width, height), "154.5x100");
            Assert.Equal(accepted, sizes.Count == 1);
        }

        [Fact]
        public void No_fallback_to_closest_family_anymore()
        {
            // Image 3:2 ; seuls des formats 7:5 (1,4 : écart 6,7 %) et 4:3 (écart 11 %).
            // Avant : repli sur 70 × 50 (recadrage < 8 %, Exact = false). Maintenant : rien.
            Assert.Empty(Sizes(1.5, "70x50", "40x30", "28x21"));
        }

        [Fact]
        public void Only_formats_within_3_percent_are_kept_sorted_by_area()
        {
            var sizes = Sizes(1.5, "90x60", "70x50", "30x20", "45x30", "100x50");
            Assert.Equal(new[] { "30x20", "45x30", "90x60" }, sizes.Select(s => s.Code));
            Assert.All(sizes, s => Assert.True(s.Exact));
        }

        [Fact]
        public void Canvas_2_to_1_gets_only_2_to_1_formats()
        {
            // Toile 2:1 rognée au centre depuis 5504 × 3072 (16:9) → 5504 × 2752.
            // 20/12/2026 : codes de toile réels de Printumo (« 60x30 » et « 90x50 » n'existent pas chez lui : une toile sans
            // taille réelle connue n'est plus vendue) ; mm = pouces × 25,4 (100x50 = 40 × 20″ = 1016 × 508 mm).
            var costs = new[] { "100x50", "120x60", "50x25", "80x45", "80x60" }.Select(s => Cost("toile", s)).ToList();
            var sizes = PricingEngine.SizesFor("toile", costs, Ratio(5504, 2752), Tolerance, landscape: true, supportHasMats: false);
            Assert.Equal(new[] { "50x25", "100x50", "120x60" }, sizes.Select(s => s.Code));
            Assert.Equal((1016, 508), (sizes[1].WidthMm, sizes[1].HeightMm));

            // Le 16:9 non rogné (1,79) n'a aucun format 2:1 (écart 11,6 %) : seul le 80 × 45 (32 × 18″, 1,78) reste.
            var uncropped = PricingEngine.SizesFor("toile", costs, Ratio(5504, 3072), Tolerance, landscape: true, supportHasMats: false);
            Assert.Equal(new[] { "80x45" }, uncropped.Select(s => s.Code));
        }

        [Fact]
        public void Portrait_image_gets_portrait_dimensions()
        {
            var sizes = PricingEngine.SizesFor("papier", new List<PrintCost> { Cost("papier", "60x40") },
                Ratio(2000, 3000), Tolerance, landscape: false, supportHasMats: false);
            Assert.Equal((400, 600), (sizes.Single().WidthMm, sizes.Single().HeightMm));
        }

        [Fact]
        public void Build_offer_is_empty_when_no_format_is_within_3_percent()
        {
            var catalog = new List<CatalogSupport>
            {
                new("papier", "Tirage", "", new List<CatalogFrame> { new("noir", "Noir") }, new List<CatalogFrame>(), AlwaysFramed: true),
                new("toile", "Toile", "", new List<CatalogFrame> { new("aucun", "Aucun") }, new List<CatalogFrame>(), AlwaysFramed: false),
            };
            var costs = new List<PrintCost> { Cost("papier", "70x50", framed: true), Cost("toile", "40x30") };

            var offer = PricingEngine.BuildOffer(100m, 1.5, catalog, costs, new PricingSettings(), _ => true);

            Assert.Empty(offer.Supports);
            Assert.Empty(offer.Prices);
            Assert.Null(offer.Reference);
        }

        [Fact]
        public void Build_offer_skips_support_without_matching_format_and_falls_back_to_next_support()
        {
            var catalog = new List<CatalogSupport>
            {
                new("papier", "Tirage", "", new List<CatalogFrame> { new("noir", "Noir") }, new List<CatalogFrame>(), AlwaysFramed: true),
                new("toile", "Toile", "", new List<CatalogFrame> { new("aucun", "Aucun") }, new List<CatalogFrame>(), AlwaysFramed: false),
            };
            var costs = new List<PrintCost> { Cost("papier", "70x50", framed: true), Cost("toile", "100x50") };

            var offer = PricingEngine.BuildOffer(150m, 2.0, catalog, costs, new PricingSettings(), _ => true);

            Assert.Equal("toile", Assert.Single(offer.Supports).Code);
            Assert.NotNull(offer.Reference);
            Assert.Equal(("toile", "100x50", 150m), (offer.Reference!.Support, offer.Reference.Size, offer.Reference.Price));
        }

        [Theory]
        [InlineData(1.5, 1.5, 0)]
        [InlineData(1.545, 1.5, 0.03)]
        [InlineData(1.4, 1.5, 0.066666667)]
        public void Ratio_gap_matches_rule(double format, double image, double expected)
            => Assert.Equal(expected, PricingEngine.RatioGap(format, image), 9);
    }
}
