namespace Mimiarte.Domain.Pricing
{
    /// <summary>Repères de prix de marché choisis dans l'admin (prix d'un 30 × 20 cm par support). Le plus récent s'applique.</summary>
    public class MarketProfile
    {
        public int Id { get; set; }
        public decimal PaperAnchor { get; set; }
        public decimal CanvasAnchor { get; set; }
        public DateTime ChangedAt { get; set; }
        public string? ChangedBy { get; set; }
    }
}
