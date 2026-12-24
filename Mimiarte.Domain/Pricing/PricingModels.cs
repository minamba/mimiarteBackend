namespace Mimiarte.Domain.Pricing
{
    /// <summary>
    /// Coût d'un produit chez un fournisseur (HT, en centimes) : fabrication + livraison vers la France,
    /// et supplément passe-partout éventuel. Une ligne par fournisseur × support × format × encadré ou non.
    /// </summary>
    public class PrintCost
    {
        public int Id { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string Support { get; set; } = string.Empty;   // nos codes : « papier », « toile »
        public string Size { get; set; } = string.Empty;      // « 70x50 » (grand côté en premier, cm)
        public bool Framed { get; set; }
        public int CostCents { get; set; }
        public int ShippingCents { get; set; }
        public int MatCents { get; set; }                      // supplément passe-partout (saisi à la main)
        public string Source { get; set; } = "import";         // « import » ou « manuel »
        public DateTime UpdatedAt { get; set; }

        public string Key => PrintCostKey(Support, Size, Framed);

        public static string PrintCostKey(string support, string size, bool framed)
            => $"{support.ToLowerInvariant()}|{size.ToLowerInvariant()}|{(framed ? "encadre" : "nu")}";
    }

    /// <summary>Réglages de la règle de prix (section « Pricing »).</summary>
    public class PricingSettings
    {
        /// <summary>Multiplicateur appliqué à l'écart de coût entre une option et la version de base.</summary>
        public decimal Coefficient { get; set; } = 2.5m;

        /// <summary>TVA appliquée aux suppléments (les coûts fournisseur sont HT ; les prix affichés sont TTC).</summary>
        public decimal VatRate { get; set; } = 0.20m;

        /// <summary>
        /// Franchise en base de TVA (micro-entreprise, art. 293 B du CGI) : aucune TVA collectée sur les ventes
        /// (le prix payé est entièrement du chiffre d'affaires) et aucune TVA récupérée sur les achats
        /// (le coût réel du fournisseur est TTC). Ne change pas les prix, seulement le calcul des marges.
        /// À désactiver en cas de passage à la TVA (dépassement du plafond, SASU, SARL…).
        /// </summary>
        public bool VatFranchise { get; set; }

        /// <summary>
        /// Cotisations sociales calculées sur le chiffre d'affaires (micro-entreprise, vente de marchandises : 0,123).
        /// 0 pour une société (SASU, SARL…), dont la marge brute est alors affichée avant impôt et rémunération.
        /// </summary>
        public decimal SocialContributionRate { get; set; }

        /// <summary>
        /// Tolérance d'écart de proportions (3 %, règle prioritaire de Min's) : un format n'est proposé que si
        /// |format ÷ image − 1| ≤ 3 % (grand côté ÷ petit côté). Aucun repli au-delà : pas de format, pas de vente.
        /// </summary>
        public double RatioTolerance { get; set; } = 0.03;

        /// <summary>
        /// Résolution minimale d'impression (pixels par pouce) : un format n'est proposé que si le fichier
        /// d'impression (HD, ou à défaut l'image du site) l'atteint. 100 ppp convient aux tableaux regardés à distance.
        /// </summary>
        public int MinPpi { get; set; } = 100;

        /// <summary>
        /// Prix de marché d'un 30 × 20 cm (600 cm²) par support, au niveau « Conseillé » : 89 € encadré, 69 € en toile.
        /// Sert de repère à la courbe des prix par taille (modifiable dans l'admin, page Tarifs).
        /// </summary>
        public Dictionary<string, decimal> MarketAnchors { get; set; } = new() { ["papier"] = 89m, ["toile"] = 69m };

        /// <summary>Surface de référence des repères de marché (cm²) : 30 × 20 cm.</summary>
        public double MarketReferenceArea { get; set; } = 600;

        /// <summary>
        /// Exposant de la courbe prix / surface : 0,6 = une œuvre 4 fois plus grande se vend ≈ 2,3 fois plus cher
        /// (pratique des galeries et éditeurs d'art : le prix au cm² baisse avec la taille).
        /// </summary>
        public double MarketExponent { get; set; } = 0.6;

        /// <summary>Niveaux de prix conseillés : prix de marché de la version de base × facteur, arrondi en 9.</summary>
        public List<SuggestedLevel> SuggestedLevels { get; set; } = new()
        {
            new() { Label = "Accessible", Factor = 0.85m },
            new() { Label = "Conseillé", Factor = 1m },
            new() { Label = "Premium", Factor = 1.25m },
        };

        /// <summary>Prix conseillé minimal : coût réel de la version de base × ce facteur (marge saine même sur un petit format).</summary>
        public decimal MinSuggestedOnCost { get; set; } = 1.8m;

        /// <summary>Frais de paiement estimés (Stripe, cartes européennes) : pourcentage du prix TTC + montant fixe.</summary>
        public decimal PaymentFeePercent { get; set; } = 1.5m;
        public decimal PaymentFeeFixed { get; set; } = 0.25m;

        // Marges minimales (R064 / R065, Min's 24/12/2026 05:14). Bornes contrôlées au démarrage de l'API
        // (MarginFees.Problems) : 50 % et 35 % au moins, seuil jamais sous 4 600 cm².

        /// <summary>Marge minimale générale (R064).</summary>
        public decimal MinMarginRate { get; set; } = 0.50m;

        /// <summary>Marge minimale des grandes toiles (R065).</summary>
        public decimal LargeCanvasMinMarginRate { get; set; } = 0.35m;

        /// <summary>Surface RÉELLE (cm²) à partir de laquelle une toile est « grande » (R065) ; il ne peut que monter.</summary>
        public decimal LargeCanvasMinAreaCm2 { get; set; } = MarginFees.DefaultLargeCanvasMinAreaCm2;

        /// <summary>Frais et marges minimales de ces réglages, pour le plancher de prix (moteur et grille : les mêmes).</summary>
        public MarginFees ToMarginFees() => new(
            SocialRate: SocialContributionRate, PaymentRate: PaymentFeePercent / 100m, PaymentFixed: PaymentFeeFixed,
            SupplierVatRate: VatRate, VatFranchise: VatFranchise, MinMarginRate: MinMarginRate,
            LargeCanvasMinMarginRate: LargeCanvasMinMarginRate, LargeCanvasMinAreaCm2: LargeCanvasMinAreaCm2);
    }

    public class SuggestedLevel
    {
        public string Label { get; set; } = string.Empty;
        public decimal Factor { get; set; }
    }

    // ------------------------------------------------------------------ catalogue vendu par Mimiarte

    public record CatalogFrame(string Code, string Label);

    /// <summary>Un support vendu (« Tirage d'art encadré », « Toile ») avec ses cadres et passe-partout proposés.</summary>
    public record CatalogSupport(
        string Code,
        string Label,
        string Description,
        IReadOnlyList<CatalogFrame> Frames,
        IReadOnlyList<CatalogFrame> Mats,
        bool AlwaysFramed);   // papier : toujours encadré (pas de roulé) ; toile : « aucun » = toile tendue

    // ------------------------------------------------------------------ offre calculée pour une œuvre

    /// <summary>Un format proposé. Ppi : résolution d'impression obtenue avec le fichier disponible (0 si inconnue).</summary>
    public record OfferSize(string Code, int WidthMm, int HeightMm, bool Exact, bool MatAllowed, int Ppi = 0);

    public record OfferSupport(
        string Code,
        string Label,
        string Description,
        IReadOnlyList<OfferSize> Sizes,
        IReadOnlyList<CatalogFrame> Frames,
        IReadOnlyList<CatalogFrame> Mats);

    /// <summary>Une combinaison vendable, son prix TTC et son coût fournisseur HT (livraison comprise, usage interne).</summary>
    public record OfferPrice(string Support, string Size, string Frame, string? Mat, decimal Price, int CostCents = 0);

    /// <summary>
    /// Tout ce que le client peut choisir pour une œuvre, avec le prix de chaque combinaison.
    /// Reference = la version de base (celle qui porte le prix saisi dans l'admin).
    /// </summary>
    public record ArtworkOffer(
        IReadOnlyList<OfferSupport> Supports,
        IReadOnlyList<OfferPrice> Prices,
        OfferPrice? Reference,
        bool FreeShipping)
    {
        /// <summary>
        /// « À partir de » : le plus petit prix réellement proposé (toutes combinaisons de l'offre), null si rien
        /// n'est vendable. Peut être inférieur au prix de base (ex. toile sans cadre moins chère que le papier encadré).
        /// </summary>
        public decimal? FromPrice => Prices.Count == 0 ? null : Prices.Min(p => p.Price);
    }
}

namespace Mimiarte.Domain.Pricing
{
    /// <summary>Journal d'un import de la grille de coûts (automatique chaque semaine, ou lancé depuis l'admin).</summary>
    public class PriceImport
    {
        public int Id { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string Trigger { get; set; } = PriceImportTriggers.Manual;
        public DateTime StartedAt { get; set; }
        public DateTime FinishedAt { get; set; }
        public bool Success { get; set; }
        public int Added { get; set; }
        public int Updated { get; set; }
        public string? Message { get; set; }
    }

    public static class PriceImportTriggers
    {
        public const string Scheduled = "planifie";   // tâche hebdomadaire
        public const string Startup = "demarrage";    // grille vide au démarrage
        public const string Manual = "manuel";        // bouton de l'admin
    }
}
