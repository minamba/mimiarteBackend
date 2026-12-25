namespace Mimiarte.Dal.Entities
{
    /// <summary>Journal des modes du site (ouvert, maintenance, vacances, avant-première) : la dernière ligne fait foi.</summary>
    public partial class SiteMode
    {
        public int Id { get; set; }
        public string Mode { get; set; } = string.Empty;
        public string? Message { get; set; }
        public DateTime? ReopenAt { get; set; }
        public DateTime ChangedAt { get; set; }
        public string? ChangedBy { get; set; }
        public bool WaitingRoomEnabled { get; set; }
        public int WaitingRoomCapacity { get; set; } = 300;
    }
}
