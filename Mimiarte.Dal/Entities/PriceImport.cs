namespace Mimiarte.Dal.Entities
{
    /// <summary>Journal des imports de la grille de coûts fournisseur.</summary>
    public partial class PriceImport
    {
        public int Id { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string Trigger { get; set; } = string.Empty;
        public DateTime StartedAt { get; set; }
        public DateTime FinishedAt { get; set; }
        public bool Success { get; set; }
        public int Added { get; set; }
        public int Updated { get; set; }
        public string? Message { get; set; }
    }
}
