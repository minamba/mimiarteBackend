namespace Mimiarte.Dal.Entities
{
    /// <summary>Grille de coûts d'un fournisseur (HT, centimes) : fabrication, livraison vers la France, passe-partout.</summary>
    public partial class PrintCost
    {
        public int Id { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string Support { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public bool Framed { get; set; }
        public int CostCents { get; set; }
        public int ShippingCents { get; set; }
        public int MatCents { get; set; }
        public string Source { get; set; } = "import";
        public DateTime UpdatedAt { get; set; }
    }
}
