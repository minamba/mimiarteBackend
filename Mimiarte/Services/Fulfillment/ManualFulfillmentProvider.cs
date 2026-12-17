using Mimiarte.Domain.Fulfillment;

namespace Mimiarte.Api.Services.Fulfillment
{
    /// <summary>
    /// Fabrication « à la main » : aucune API. La commande est enregistrée et l'équipe la traite elle-même
    /// (statuts avancés depuis l'admin). Sert de repli si le fournisseur configuré n'est pas prêt,
    /// et pendant un changement de fournisseur.
    /// </summary>
    public class ManualFulfillmentProvider : IFulfillmentProvider
    {
        public const string ProviderName = "manual";

        public string Name => ProviderName;
        public string DisplayName => "Fabrication manuelle";
        public bool IsConfigured => true;

        public bool Supports(PrintSpec spec) => true;

        public Task<FulfillmentSubmitResult> SubmitAsync(FulfillmentOrderRequest request, CancellationToken ct = default)
            => Task.FromResult(new FulfillmentSubmitResult(
                Name,
                $"manuel-{request.Reference}",
                FulfillmentStatus.Accepted,
                new[] { "Commande à fabriquer et expédier manuellement." }));

        // Pas d'état distant : les statuts sont tenus dans l'admin.
        public Task<FulfillmentOrderState?> GetOrderAsync(string providerOrderId, CancellationToken ct = default)
            => Task.FromResult<FulfillmentOrderState?>(null);

        public FulfillmentWebhook? ReadWebhook(string rawBody, IReadOnlyDictionary<string, string> headers) => null;
    }
}
