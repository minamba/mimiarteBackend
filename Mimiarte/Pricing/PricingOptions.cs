using Mimiarte.Domain.Pricing;

namespace Mimiarte.Api.Pricing
{
    /// <summary>Section « Pricing » : règle de prix + pays de livraison dont on importe les coûts.</summary>
    public class PricingOptions : PricingSettings
    {
        public const string Section = "Pricing";

        public string Country { get; set; } = "FR";

        /// <summary>Jour de la mise à jour automatique hebdomadaire des coûts fournisseur.</summary>
        public DayOfWeek ImportDay { get; set; } = DayOfWeek.Monday;

        /// <summary>Heure (0-23) de la mise à jour automatique, dans le fuseau « TimeZone ».</summary>
        public int ImportHour { get; set; } = 4;

        public string TimeZone { get; set; } = "Europe/Paris";
    }
}
