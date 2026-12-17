using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;

namespace Mimiarte.Api.Builders
{
    public interface IPricingViewModelBuilder
    {
        /// <summary>Offre d'une œuvre publiée (null si l'œuvre n'existe pas ou n'est pas en ligne).</summary>
        Task<OfferViewModel?> GetOfferAsync(string slug);

        Task<object> GetAdminAsync();

        /// <summary>Prix conseillés et marges pour une œuvre aux proportions données (largeur / hauteur), au prix saisi.</summary>
        Task<object> GetAdviceAsync(double ratio, decimal? price, int? width = null, int? height = null, bool hd = false);
        Task<OperationResult<object>> ImportAsync(CancellationToken ct = default);
        Task<OperationResult<PrintCostViewModel>> UpdateCostAsync(int id, PrintCostRequest request);

        /// <summary>Change le statut fiscal (calcul des marges) ; l'ancien reste dans l'historique.</summary>
        Task<OperationResult<object>> UpdateFiscalAsync(FiscalProfileRequest request, string? user);

        /// <summary>Change les repères de prix de marché (prix d'un 30 × 20 cm par support) : tous les prix suivent.</summary>
        Task<OperationResult<object>> UpdateMarketAsync(MarketProfileRequest request, string? user);
    }
}
