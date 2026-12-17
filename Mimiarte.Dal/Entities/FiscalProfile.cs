namespace Mimiarte.Dal.Entities
{
    /// <summary>Journal des statuts fiscaux (le plus récent s'applique).</summary>
    public partial class FiscalProfile
    {
        public int Id { get; set; }
        public string Status { get; set; } = string.Empty;
        public bool VatFranchise { get; set; }
        public decimal SocialContributionRate { get; set; }
        public DateTime ChangedAt { get; set; }
        public string? ChangedBy { get; set; }
    }
}
