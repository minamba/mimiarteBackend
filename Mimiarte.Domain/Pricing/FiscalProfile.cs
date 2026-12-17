namespace Mimiarte.Domain.Pricing
{
    /// <summary>
    /// Statut fiscal de l'entreprise, modifiable dans l'admin : décide du calcul des marges (pas des prix).
    /// Chaque changement est conservé (journal) ; le plus récent s'applique.
    /// </summary>
    public class FiscalProfile
    {
        public int Id { get; set; }

        /// <summary>« micro » (franchise de TVA), « micro-tva » (micro-entreprise assujettie), « societe » (SASU, SARL…).</summary>
        public string Status { get; set; } = FiscalStatuses.Micro;
        public bool VatFranchise { get; set; }
        public decimal SocialContributionRate { get; set; }
        public DateTime ChangedAt { get; set; }
        public string? ChangedBy { get; set; }
    }

    public static class FiscalStatuses
    {
        public const string Micro = "micro";
        public const string MicroVat = "micro-tva";
        public const string Company = "societe";
        public static readonly string[] All = { Micro, MicroVat, Company };
    }
}
