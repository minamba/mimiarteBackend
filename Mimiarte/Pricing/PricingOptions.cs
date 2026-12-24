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

    public static class PricingOptionsSetup
    {
        /// <summary>
        /// Section « Pricing » avec contrôle au DÉMARRAGE : marge générale sous 50 %, grandes toiles sous 35 % (ou au-dessus de
        /// la générale), seuil sous 4 600 cm² = l'API ne démarre pas (R064 / R065).
        /// </summary>
        public static IServiceCollection AddPricingOptions(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddOptions<PricingOptions>()
                .Bind(configuration.GetSection(PricingOptions.Section))
                .Validate(Services.Pricing.PriceLadderFees.IsValid, "Pricing : marge hors règle R064/R065")
                .ValidateOnStart();
            return services;
        }
    }
}
