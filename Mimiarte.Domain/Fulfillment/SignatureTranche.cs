using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Fulfillment
{
    /// <summary>
    /// Tranche du fichier signé (« M » de MimiArte) à envoyer pour un tirage (Eddy, PREPRESSE-SIGNATURE §2, validé par
    /// Min's le 20/12/2026). Fonction UNIQUE : l'envoi au fabricant, la carte d'administration et les tests l'appellent.
    ///
    /// Largeur imprimée = dimension HORIZONTALE du tirage réel, en mm (toile : pouces × 25,4). Avec un passe-partout,
    /// c'est le tirage intérieur (Printumo, article 12267968) : 50 × 50 → 40 × 40, 70 × 70 → 50 × 50,
    /// 100 × 100 → 70 × 70, 61 × 45,7 → 40,6 × 30,5.
    /// P si largeur &lt; 280 mm ; M si 280 ≤ largeur &lt; 660 ; G si largeur ≥ 660.
    /// </summary>
    public static class SignatureTranche
    {
        public const string P = "P";
        public const string M = "M";
        public const string G = "G";
        public static readonly IReadOnlyList<string> All = new[] { P, M, G };

        public const int MediumFromMm = 280;
        public const int LargeFromMm = 660;

        /// <summary>Tirage intérieur sous passe-partout (code du format extérieur → code du tirage), une taille en dessous.</summary>
        public static readonly IReadOnlyDictionary<string, string> MatInnerSize =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["50x50"] = "40x40",
                ["70x70"] = "50x50",
                ["100x100"] = "70x70",
                ["61x45.7"] = "40.6x30.5",
            };

        public static bool IsValid(string? tranche) => tranche is P or M or G;

        /// <summary>Tranche d'une largeur imprimée (mm).</summary>
        public static string ForWidthMm(int printedWidthMm)
            => printedWidthMm < MediumFromMm ? P : printedWidthMm < LargeFromMm ? M : G;

        /// <summary>
        /// Largeur horizontale réellement imprimée (mm) d'un format, selon l'orientation de l'œuvre et le passe-partout.
        /// Null si la taille réelle est inconnue (format non vendable) ou si le passe-partout n'a pas de règle connue.
        /// </summary>
        public static int? PrintedWidthMm(string support, string sizeCode, bool landscape, string? mat)
        {
            var code = sizeCode;
            if (!string.IsNullOrWhiteSpace(mat) && !string.Equals(mat, "aucun", StringComparison.OrdinalIgnoreCase))
            {
                if (!MatInnerSize.TryGetValue(sizeCode.Trim(), out var inner)) return null;
                code = inner;
            }
            var mm = RealPrintSizes.Mm(support, code);
            if (mm == null) return null;
            return landscape ? mm.Value.LongMm : mm.Value.ShortMm;
        }

        /// <summary>Tranche d'une ligne de commande ; null si la largeur imprimée est inconnue.</summary>
        public static string? For(string support, string sizeCode, bool landscape, string? mat)
            => PrintedWidthMm(support, sizeCode, landscape, mat) is { } w ? ForWidthMm(w) : null;

        /// <summary>
        /// Tranches requises pour une œuvre : celles de tous les formats PROPOSÉS à la vente dans son offre (même calcul
        /// que la fiche publique), passe-partout compris. Triées P, M, G.
        /// </summary>
        public static IReadOnlyList<string> Required(ArtworkOffer offer, bool landscape)
        {
            var found = new HashSet<string>();
            foreach (var support in offer.Supports)
                foreach (var size in support.Sizes)
                {
                    if (For(support.Code, size.Code, landscape, null) is { } t) found.Add(t);
                    if (size.MatAllowed)
                        foreach (var mat in support.Mats)
                            if (For(support.Code, size.Code, landscape, mat.Code) is { } tm) found.Add(tm);
                }
            return All.Where(found.Contains).ToList();
        }

        /// <summary>Orientation d'une œuvre d'après ses pixels (carré = paysage : même largeur que hauteur).</summary>
        public static bool IsLandscape(int width, int height) => width >= height;
    }
}
