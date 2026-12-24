namespace Mimiarte.Api.ViewModels
{
    /// <summary>Options d'achat d'une œuvre et prix TTC de chaque combinaison (calculés par le serveur).</summary>
    public class OfferViewModel
    {
        public List<OfferSupportViewModel> Supports { get; set; } = new();
        public List<OfferPriceViewModel> Prices { get; set; } = new();
        public OfferPriceViewModel? Reference { get; set; }
        public bool FreeShipping { get; set; }
        public string Currency { get; set; } = "EUR";
        /// <summary>Faux seulement si la grille de prix et sa copie en mémoire sont illisibles : le devis répondrait 503, la fiche désactive l'achat.</summary>
        public bool OrderAvailable { get; set; }
    }

    public class OfferSupportViewModel
    {
        public string Code { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<OfferSizeViewModel> Sizes { get; set; } = new();
        public List<OfferChoiceViewModel> Frames { get; set; } = new();
        public List<OfferChoiceViewModel> Mats { get; set; } = new();
    }

    public class OfferSizeViewModel
    {
        public string Code { get; set; } = string.Empty;
        public decimal WidthCm { get; set; }
        public decimal HeightCm { get; set; }
        /// <summary>Toujours vrai depuis la règle des 3 % (17/12/2026) : seuls les formats à 3 % au plus de l'œuvre sont proposés. Gardé pour compatibilité.</summary>
        public bool Exact { get; set; }
        public bool MatAllowed { get; set; }
    }

    public class OfferChoiceViewModel
    {
        public string Code { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
    }

    public class OfferPriceViewModel
    {
        public string Support { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public string Frame { get; set; } = string.Empty;
        public string? Mat { get; set; }
        public decimal Price { get; set; }
    }

    /// <summary>Grille de coûts (admin).</summary>
    public class PrintCostViewModel
    {
        public int Id { get; set; }
        public string Support { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public bool Framed { get; set; }
        public decimal Cost { get; set; }
        public decimal Shipping { get; set; }
        public decimal Mat { get; set; }
        public string Source { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
    }
}
