namespace Mimiarte.Domain.Pricing
{
    /// <summary>
    /// Taille RÉELLEMENT fabriquée pour un code de format du site (Min's, 20/12/2026 : « fait corriger l'incohérence »).
    ///
    /// - Toile : Printumo fabrique en POUCES ; ses centimètres (« 65 x 50 cm ») sont des libellés arrondis à 5 cm près.
    ///   mm réels = pouces × 25,4 (arrondis au mm). Table recopiée de la référence publique des size_id de Printumo
    ///   (https://printumo.com/api-docs, « Size Reference », lue le 20/12/2026), pour le size_id que la configuration
    ///   d'exemple associe à chaque code (Fulfillment:Printumo:Supports:toile:Sizes).
    ///   Attention : « 50x40 » (size_id 24) = 20 × 15″ (4:3) et « 90x70 » (size_id 27) = 36 × 27″ (4:3). Les toiles 5:4
    ///   20 × 16″ (size_id 32) et 35 × 28″ (size_id 35) portent le même libellé chez Printumo : elles n'ont pas de code
    ///   au site (un nouveau code toucherait les coûts en base) et ne sont donc pas vendues.
    ///   Un code de toile absent de la table n'est PAS vendu (taille réelle inconnue = proportions non garanties).
    /// - Papier (et tout autre support) : tailles métriques exactes, mm = cm du code × 10.
    ///
    /// Sert à la règle des 3 % (<see cref="PricingEngine.SizesFor"/>), aux mm affichés, à la résolution et à la tranche
    /// de signature. Jamais au prix de marché (courbe par libellé, inchangée).
    /// </summary>
    public static class RealPrintSizes
    {
        public const string Canvas = "toile";

        /// <summary>Toiles : code du site → (grand côté, petit côté) en pouces.</summary>
        public static readonly IReadOnlyDictionary<string, (int LongIn, int ShortIn)> CanvasInches =
            new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase)
            {
                ["20x20"] = (8, 8),      // size_id 1
                ["25x20"] = (10, 8),     // 31
                ["30x20"] = (12, 8),     // 14
                ["30x30"] = (12, 12),    // 13
                ["40x30"] = (16, 12),    // 23
                ["50x25"] = (20, 10),    // 12
                ["45x30"] = (18, 12),    // 15
                ["50x40"] = (20, 15),    // 24 (4:3, pas 5:4)
                ["55x40"] = (21, 15),    // 39
                ["60x40"] = (24, 16),    // 16
                ["50x50"] = (20, 20),    // 2
                ["65x50"] = (25, 20),    // 33 (5:4, pas 4:3)
                ["70x50"] = (28, 20),    // 40
                ["80x45"] = (32, 18),    // 47
                ["75x50"] = (30, 20),    // 17
                ["70x55"] = (28, 21),    // 25 (4:3, pas 5:4)
                ["75x60"] = (30, 24),    // 34
                ["85x55"] = (33, 22),    // 18
                ["80x60"] = (32, 24),    // 26
                ["70x70"] = (28, 28),    // 3
                ["100x50"] = (40, 20),   // 11
                ["90x60"] = (36, 24),    // 19
                ["90x65"] = (35, 25),    // 41
                ["90x70"] = (36, 27),    // 27 (4:3, pas 5:4)
                ["80x80"] = (32, 32),    // 4
                ["120x60"] = (48, 24),   // 10
                ["105x70"] = (42, 28),   // 20
                ["100x75"] = (40, 30),   // 28
                ["105x75"] = (42, 30),   // 42
                ["100x80"] = (40, 32),   // 36
                ["125x65"] = (50, 25),   // 9
                ["120x70"] = (48, 27),   // 48
                ["120x80"] = (48, 32),   // 21
                ["100x100"] = (40, 40),  // 5
                ["150x75"] = (60, 30),   // 8
                ["125x90"] = (49, 35),   // 43
                ["125x100"] = (50, 40),  // 37
                ["140x100"] = (56, 40),  // 44
                ["120x120"] = (48, 48),  // 6
                ["140x105"] = (56, 42),  // 29
                ["165x90"] = (64, 36),   // 49
                ["150x100"] = (60, 40),  // 22
                ["150x120"] = (60, 48),  // 38
                ["135x135"] = (53, 53),  // 7
                ["160x115"] = (63, 45),  // 45
                ["165x120"] = (64, 48),  // 30
                ["180x125"] = (70, 50),  // 46
            };

        public static int InchesToMm(int inches) => (int)Math.Round(inches * 25.4, MidpointRounding.AwayFromZero);

        /// <summary>
        /// (grand côté, petit côté) réellement imprimés, en mm. Null si le code est illisible, ou si c'est une toile
        /// dont la taille réelle n'est pas connue (elle ne doit alors pas être vendue).
        /// </summary>
        public static (int LongMm, int ShortMm)? Mm(string support, string sizeCode)
        {
            if (string.Equals(support, Canvas, StringComparison.OrdinalIgnoreCase))
                return CanvasInches.TryGetValue(sizeCode.Trim(), out var inch)
                    ? (InchesToMm(inch.LongIn), InchesToMm(inch.ShortIn))
                    : null;

            var dims = PricingEngine.ParseSize(sizeCode);
            if (dims == null) return null;
            return ((int)Math.Round(dims.Value.Long * 10, MidpointRounding.AwayFromZero),
                    (int)Math.Round(dims.Value.Short * 10, MidpointRounding.AwayFromZero));
        }
    }
}
