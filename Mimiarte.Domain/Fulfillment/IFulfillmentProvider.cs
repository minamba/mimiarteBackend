namespace Mimiarte.Domain.Fulfillment
{
    /// <summary>
    /// Un fournisseur de fabrication et de livraison (Printumo, fabrication manuelle…).
    /// Le reste du site ne parle qu'à cette interface : changer de fournisseur = ajouter une implémentation
    /// et changer la configuration, sans toucher aux commandes, au paiement ni au front.
    /// </summary>
    public interface IFulfillmentProvider
    {
        /// <summary>Nom technique, enregistré sur chaque commande (ex. « printumo »).</summary>
        string Name { get; }

        /// <summary>Nom affiché dans l'admin.</summary>
        string DisplayName { get; }

        /// <summary>Prêt à recevoir des commandes (clé API présente, etc.).</summary>
        bool IsConfigured { get; }

        /// <summary>Le fournisseur sait-il fabriquer ce produit ? (sinon il ne doit pas être proposé à la vente)</summary>
        bool Supports(PrintSpec spec);

        /// <summary>Transmet une commande. Lève FulfillmentException avec un message lisible en cas de refus.</summary>
        Task<FulfillmentSubmitResult> SubmitAsync(FulfillmentOrderRequest request, CancellationToken ct = default);

        /// <summary>Relit l'état d'une commande (secours si une notification a été perdue). Null si inconnue.</summary>
        Task<FulfillmentOrderState?> GetOrderAsync(string providerOrderId, CancellationToken ct = default);

        /// <summary>
        /// Vérifie (signature) puis traduit une notification reçue. Null si elle n'est pas authentique :
        /// elle doit alors être ignorée.
        /// </summary>
        FulfillmentWebhook? ReadWebhook(string rawBody, IReadOnlyDictionary<string, string> headers);
    }

    /// <summary>Choisit le fournisseur : celui des nouvelles commandes, ou celui d'une commande existante.</summary>
    public interface IFulfillmentProviderResolver
    {
        /// <summary>Fournisseur des NOUVELLES commandes (configuration « Fulfillment:Provider »).</summary>
        IFulfillmentProvider Current { get; }

        /// <summary>Fournisseur d'une commande existante, d'après le nom enregistré sur la commande.</summary>
        IFulfillmentProvider? Get(string name);

        IReadOnlyList<IFulfillmentProvider> All { get; }
    }
}
