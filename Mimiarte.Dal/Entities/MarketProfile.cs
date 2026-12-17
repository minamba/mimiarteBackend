namespace Mimiarte.Dal.Entities
{
    public partial class MarketProfile
    {
        public int Id { get; set; }
        public decimal PaperAnchor { get; set; }
        public decimal CanvasAnchor { get; set; }
        public DateTime ChangedAt { get; set; }
        public string? ChangedBy { get; set; }
    }
}
