using System.Globalization;
using Mimiarte.Domain.Fulfillment;

namespace Mimiarte.Domain.Pricing
{
    /// <summary>
    /// Règle de prix de Mimiarte (fonction pure : aucune base de données, aucun réseau).
    ///
    /// - Version de base : premier support du catalogue (tirage d'art encadré), plus petit format compatible
    ///   avec l'œuvre, premier cadre (noir), sans passe-partout. Elle porte le prix saisi dans l'admin.
    /// - Toute autre combinaison : prix de base + (coût de la combinaison − coût de la base) × coefficient × (1 + TVA),
    ///   arrondi à un prix en 9 €. Les coûts incluent la livraison (offerte au client).
    /// - Jamais sous le plancher de marge de la tranche (<see cref="MarginFloor"/>, R064 / R065, Min's 24/12/2026) : 50 % au
    ///   moins, 35 % pour une toile d'au moins 4 600 cm² de surface RÉELLE (<see cref="FormatArea"/>, la même que la grille),
    ///   arrondi au 9 SUPÉRIEUR. Remplace l'ancien « 1,3 × le coût TTC ».
    /// - Grille de prix par format (<see cref="PriceLadderPricing"/>) : appliquée APRÈS ce calcul, par OfferContext ; ce
    ///   moteur ne fixe plus que les combinaisons hors grille.
    /// - Formats : seulement ceux dont les proportions sont à 3 % au plus de celles de l'œuvre
    ///   (règle prioritaire de Min's, 17/12/2026 : |format ÷ image − 1| ≤ RatioTolerance, grand côté ÷ petit côté).
    ///   Aucun repli sur une famille « proche » : sans format à 3 %, le support n'est pas proposé pour cette œuvre,
    ///   et la version de base passe au support suivant (aucun support : offre vide, signalée dans l'admin).
    /// - Passe-partout : seulement sur les formats où il ne déforme pas l'image (série A, carrés, 61 × 45,7).
    /// - Résolution : seulement les formats que le fichier d'impression permet à MinPpi (100 ppp) au moins.
    /// </summary>
    public static class PricingEngine
    {
        private const double ASeriesRatio = 1.41421356;

        public static ArtworkOffer BuildOffer(
            decimal? basePrice,
            double imageRatio,
            IReadOnlyList<CatalogSupport> catalog,
            IReadOnlyList<PrintCost> costs,
            PricingSettings settings,
            Func<PrintSpec, bool> providerSupports,
            (int Width, int Height)? printPixels = null,
            IReadOnlyList<PriceLadderEntry>? ladder = null)   // dimensions réelles des formats (surface du plancher)
        {
            var ratio = imageRatio > 0 && double.IsFinite(imageRatio) ? imageRatio : 4.0 / 3.0;
            var landscape = ratio >= 1;
            var longOverShort = Math.Max(ratio, 1 / ratio);
            var costByKey = costs.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());

            // 1. Formats, cadres et combinaisons réellement fabricables, support par support.
            var supports = new List<OfferSupport>();
            var combos = new List<(string Support, string Size, string Frame, string? Mat, int CostCents)>();
            foreach (var support in catalog)
            {
                var sizes = SizesFor(support.Code, costs, longOverShort, settings.RatioTolerance, landscape, support.Mats.Count > 0)
                    .Select(z => z with { Ppi = PpiFor(z, printPixels) })
                    .Where(z => printPixels == null || z.Ppi >= settings.MinPpi)   // jamais de tirage flou
                    .ToList();
                var usedFrames = new HashSet<string>();
                var usedMats = new HashSet<string>();
                foreach (var size in sizes)
                {
                    foreach (var frame in support.Frames)
                    {
                        var framed = support.AlwaysFramed || frame.Code != "aucun";
                        if (!costByKey.TryGetValue(PrintCost.PrintCostKey(support.Code, size.Code, framed), out var cost)) continue;

                        var mats = new List<string?> { null };
                        if (size.MatAllowed && framed) mats.AddRange(support.Mats.Select(m => m.Code));
                        foreach (var mat in mats)
                        {
                            if (!providerSupports(new PrintSpec(support.Code, size.Code, frame.Code, mat))) continue;
                            var total = cost.CostCents + cost.ShippingCents + (mat != null ? cost.MatCents : 0);
                            combos.Add((support.Code, size.Code, frame.Code, mat, total));
                            usedFrames.Add(frame.Code);
                            if (mat != null) usedMats.Add(mat);
                        }
                    }
                }
                var sellableSizes = sizes.Where(s => combos.Any(c => c.Support == support.Code && c.Size == s.Code)).ToList();
                if (sellableSizes.Count == 0) continue;
                supports.Add(new OfferSupport(
                    support.Code, support.Label, support.Description, sellableSizes,
                    support.Frames.Where(f => usedFrames.Contains(f.Code)).ToList(),
                    support.Mats.Where(m => usedMats.Contains(m.Code)).ToList()));
            }

            if (combos.Count == 0 || basePrice is not { } basis || basis <= 0)
                return new ArtworkOffer(supports, Array.Empty<OfferPrice>(), null, FreeShipping: true);

            // 2. Version de base : premier support, plus petit format, premier cadre, sans passe-partout.
            var refSupport = supports[0];
            var refCombo = combos
                .Where(c => c.Support == refSupport.Code && c.Mat == null)
                .OrderBy(c => refSupport.Sizes.ToList().FindIndex(s => s.Code == c.Size))
                .ThenBy(c => refSupport.Frames.ToList().FindIndex(f => f.Code == c.Frame))
                .First();

            // 3. Prix de chaque combinaison :
            //    - la taille suit la courbe du marché (prix de départ × marché(format) / marché(version de base)) ;
            //    - les options (cadre flottant, passe-partout…) ajoutent leur surcoût × coefficient, TTC ;
            //    - jamais sous le plancher de marge.
            var refMarket = MarketPrice(refCombo.Support, refCombo.Size, settings);
            var prices = combos.Select(c =>
            {
                var isRef = c == refCombo;
                decimal price;
                if (isRef) price = basis;
                else
                {
                    var support = supports.First(s => s.Code == c.Support);
                    var bare = combos.FirstOrDefault(b => b.Support == c.Support && b.Size == c.Size && b.Frame == support.Frames[0].Code && b.Mat == null);
                    var optionCents = bare == default ? 0 : Math.Max(0, c.CostCents - bare.CostCents);
                    var sized = refMarket > 0 ? basis * MarketPrice(c.Support, c.Size, settings) / refMarket : basis;
                    price = RoundTo9(sized + optionCents / 100m * settings.Coefficient * (1 + settings.VatRate));
                    var floor = FloorPrice(c.Support, c.Size, c.CostCents, settings, ladder);
                    price = Math.Max(price, floor);
                }
                return new OfferPrice(c.Support, c.Size, c.Frame, c.Mat, price, c.CostCents);
            }).ToList();

            var reference = prices.First(p => p.Support == refCombo.Support && p.Size == refCombo.Size && p.Frame == refCombo.Frame && p.Mat == null);
            return new ArtworkOffer(supports, prices, reference, FreeShipping: true);
        }

        /// <summary>Plancher de marge d'un format (coût HT, port compris) : taux de sa tranche, au 9 supérieur.</summary>
        public static decimal FloorPrice(string support, string sizeCode, int costCentsHt, PricingSettings s, IReadOnlyList<PriceLadderEntry>? ladder = null)
        {
            var fees = s.ToMarginFees();
            return MarginFloor.MinPrice(MarginFloor.PaidCost(costCentsHt / 100m, fees), fees, support, sizeCode, ladder);
        }

        /// <summary>
        /// Prix de marché d'un format (niveau « Conseillé ») : repère du support (prix d'un 30 × 20 cm) × (surface / 600 cm²)^exposant.
        /// </summary>
        public static decimal MarketPrice(string support, string sizeCode, PricingSettings s)
        {
            var dims = ParseSize(sizeCode);
            if (dims == null) return 0;
            var anchor = s.MarketAnchors.TryGetValue(support, out var a) ? a : s.MarketAnchors.Values.DefaultIfEmpty(89m).First();
            var area = dims.Value.Long * dims.Value.Short;
            return Math.Round(anchor * (decimal)Math.Pow(area / s.MarketReferenceArea, s.MarketExponent), 2);
        }

        /// <summary>
        /// Prix de départ conseillé pour un niveau (Accessible, Conseillé, Premium) : prix de marché de la version de base × facteur,
        /// arrondi en 9, et jamais sous le coût réel × MinSuggestedOnCost ni sous le plancher de marge de la tranche (R064 / R065).
        /// </summary>
        public static decimal SuggestBasePrice(OfferPrice reference, decimal factor, PricingSettings s)
        {
            var market = MarketPrice(reference.Support, reference.Size, s) * factor;
            var minimum = Math.Max(RoundUpTo9(CostPaid(reference.CostCents, s) * s.MinSuggestedOnCost),
                FloorPrice(reference.Support, reference.Size, reference.CostCents, s));
            return Math.Max(RoundTo9(market), minimum);
        }

        /// <summary>
        /// Formats d'un support dont les proportions sont à « tolerance » (3 %) au plus de celles de l'œuvre,
        /// du plus petit au plus grand. Écart = |(grand côté ÷ petit côté du format) ÷ (même rapport de l'image) − 1|,
        /// borne incluse. Aucun format dans la tolérance : liste vide (jamais de repli avec recadrage).
        /// </summary>
        internal static List<OfferSize> SizesFor(string support, IReadOnlyList<PrintCost> costs, double longOverShort,
            double tolerance, bool landscape, bool supportHasMats)
        {
            // Proportions calculées sur la taille RÉELLEMENT fabriquée (toile : pouces × 25,4), jamais sur le libellé arrondi.
            var chosen = costs.Where(c => c.Support.Equals(support, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Size).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(code => (Code: code, Mm: RealPrintSizes.Mm(support, code)))
                .Where(s => s.Mm != null)
                .Select(s => (s.Code, LongMm: s.Mm!.Value.LongMm, ShortMm: s.Mm.Value.ShortMm))
                .Where(s => RatioGap(s.LongMm / (double)s.ShortMm, longOverShort) <= tolerance)
                .ToList();

            return chosen
                .OrderBy(s => s.LongMm * s.ShortMm)
                .Select(s =>
                {
                    var r = s.LongMm / (double)s.ShortMm;
                    var matAllowed = supportHasMats && (Math.Abs(r / ASeriesRatio - 1) < 0.015 || Math.Abs(r - 1) < 0.01
                        || s.Code.Equals("61x45.7", StringComparison.OrdinalIgnoreCase));
                    return new OfferSize(s.Code, landscape ? s.LongMm : s.ShortMm, landscape ? s.ShortMm : s.LongMm, Exact: true, matAllowed);
                })
                .ToList();
        }

        /// <summary>
        /// Écart de proportions entre un format et l'image (règle des 3 %) : |format ÷ image − 1|,
        /// chaque proportion exprimée en grand côté ÷ petit côté. Arrondi à 1e-9 pour que la borne exacte (3 %) soit incluse.
        /// </summary>
        public static double RatioGap(double formatLongOverShort, double imageLongOverShort)
            => Math.Round(Math.Abs(formatLongOverShort / imageLongOverShort - 1), 9);

        /// <summary>Résolution d'impression d'un format avec un fichier de « pixels » (0 si inconnue).</summary>
        public static int PpiFor(OfferSize size, (int Width, int Height)? pixels)
        {
            if (pixels is not { Width: > 0, Height: > 0 } px) return 0;
            var longPx = Math.Max(px.Width, px.Height);
            var shortPx = Math.Min(px.Width, px.Height);
            var longIn = Math.Max(size.WidthMm, size.HeightMm) / 25.4;
            var shortIn = Math.Min(size.WidthMm, size.HeightMm) / 25.4;
            return (int)Math.Floor(Math.Min(longPx / longIn, shortPx / shortIn));
        }

        /// <summary>Marge HT d'une vente : prix HT − coût fournisseur HT − frais de paiement estimés (sur le TTC).</summary>
        /// <summary>
        /// Chiffre d'affaires d'une vente : le prix payé en franchise de TVA, sinon le prix hors taxes.
        /// </summary>
        public static decimal Revenue(decimal pricePaid, PricingSettings s)
            => s.VatFranchise ? pricePaid : pricePaid / (1 + s.VatRate);

        /// <summary>Coût réellement supporté pour le fournisseur : TTC en franchise (TVA non récupérable), sinon HT.</summary>
        public static decimal CostPaid(int costCentsHt, PricingSettings s)
            => costCentsHt / 100m * (s.VatFranchise ? 1 + s.VatRate : 1);

        /// <summary>
        /// Ce qui reste sur une vente : chiffre d'affaires − coût fournisseur − frais de paiement − cotisations sociales
        /// (calculées sur le chiffre d'affaires). Selon le statut : bénéfice net de micro-entreprise, ou marge brute d'une société.
        /// </summary>
        public static decimal Margin(decimal pricePaid, int costCentsHt, PricingSettings s)
        {
            var revenue = Revenue(pricePaid, s);
            var fees = pricePaid * s.PaymentFeePercent / 100m + s.PaymentFeeFixed;
            return Math.Round(revenue - CostPaid(costCentsHt, s) - fees - revenue * s.SocialContributionRate, 2);
        }

        /// <summary>Marge en % du chiffre d'affaires.</summary>
        public static decimal MarginRate(decimal pricePaid, int costCentsHt, PricingSettings s)
        {
            var revenue = Revenue(pricePaid, s);
            return revenue > 0 ? Math.Round(Margin(pricePaid, costCentsHt, s) / revenue * 100, 1) : 0;
        }

        /// <summary>« 70x50 » ou « 42x29.7 » → (grand côté, petit côté) en cm.</summary>
        public static (double Long, double Short)? ParseSize(string code)
        {
            var parts = code.ToLowerInvariant().Split('x');
            if (parts.Length != 2
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
                || a <= 0 || b <= 0)
                return null;
            return (Math.Max(a, b), Math.Min(a, b));
        }

        /// <summary>Code de format normalisé : grand côté en premier, sans zéros inutiles (« 70x50 », « 42x29.7 »).</summary>
        public static string SizeCode(double a, double b)
        {
            static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
            return $"{N(Math.Max(a, b))}x{N(Math.Min(a, b))}";
        }

        /// <summary>Prix « en 9 » le plus proche : 210 → 209, 192 → 189, 196 → 199.</summary>
        public static decimal RoundTo9(decimal price)
        {
            var whole = Math.Round(price, 0, MidpointRounding.AwayFromZero);
            var rounded = Math.Round((whole + 1) / 10m, 0, MidpointRounding.AwayFromZero) * 10 - 1;
            return Math.Max(9, rounded);
        }

        /// <summary>Prix « en 9 » supérieur ou égal : 61,2 → 69.</summary>
        public static decimal RoundUpTo9(decimal price) => Math.Max(9, Math.Ceiling((price + 1) / 10m) * 10 - 1);
    }
}
