namespace Mimiarte.Domain.Fulfillment
{
    // Modèles NEUTRES de la fabrication / livraison : ils ne connaissent aucun fournisseur.
    // Chaque fournisseur (Printumo, ou un autre demain) traduit ces modèles vers son propre catalogue et son API.

    /// <summary>
    /// Un produit tel que Mimiarte le vend, avec NOS codes (jamais les identifiants d'un fournisseur).
    /// Ex. : Support « papier », Size « 50x70 », Frame « noir », Mat « blanc ».
    /// </summary>
    public record PrintSpec(string Support, string Size, string Frame, string? Mat = null)
    {
        public override string ToString() => $"{Support} {Size} cadre:{Frame} passe-partout:{Mat ?? "aucun"}";
    }

    /// <summary>Adresse de livraison du client.</summary>
    public record FulfillmentAddress(
        string FirstName,
        string LastName,
        string Email,
        string Line1,
        string? Line2,
        string PostalCode,
        string City,
        string CountryCode,     // ISO à 2 lettres (FR, BE…)
        string? Phone = null,
        string? Company = null);

    /// <summary>Une ligne à fabriquer : le produit, le fichier d'impression HD (URL publique temporaire) et la quantité.</summary>
    public record FulfillmentItem(PrintSpec Spec, string ImageUrl, int Quantity, string? Reference = null);

    /// <summary>Commande transmise au fournisseur. Reference = notre numéro de commande (ex. MA-2026-0042).</summary>
    public record FulfillmentOrderRequest(
        string Reference,
        FulfillmentAddress Address,
        IReadOnlyList<FulfillmentItem> Items,
        string? WebhookUrl = null);

    /// <summary>Étapes communes à tous les fournisseurs (elles alimentent la frise de suivi du client).</summary>
    public enum FulfillmentStatus
    {
        Submitted,      // transmise, pas encore acceptée par le fournisseur
        Accepted,       // acceptée, en attente de fabrication
        InProduction,   // impression / encadrement
        Shipped,        // expédiée (suivi disponible)
        Delivered,      // livrée
        Failed,         // refusée ou en erreur : intervention nécessaire
        Cancelled,
    }

    public record FulfillmentShipment(string? Carrier, string? TrackingNumber, string? TrackingUrl);

    /// <summary>Montant en centimes (évite les arrondis), avec sa devise.</summary>
    public record FulfillmentMoney(long AmountCents, string Currency);

    /// <summary>État d'une commande chez le fournisseur, traduit dans nos termes.</summary>
    public record FulfillmentOrderState(
        string Provider,
        string ProviderOrderId,
        FulfillmentStatus Status,
        IReadOnlyList<FulfillmentShipment> Shipments,
        string? Error = null,
        FulfillmentMoney? Cost = null,
        string? RawStatus = null);   // statut d'origine du fournisseur (diagnostic, admin)

    /// <summary>Réponse à l'envoi d'une commande : l'identifiant à conserver pour la suivre.</summary>
    public record FulfillmentSubmitResult(
        string Provider,
        string ProviderOrderId,
        FulfillmentStatus Status,
        IReadOnlyList<string> Warnings);

    /// <summary>Notification reçue d'un fournisseur, vérifiée et traduite.</summary>
    public record FulfillmentWebhook(string Provider, string ProviderOrderId, string Event, FulfillmentOrderState? State);

    /// <summary>Erreur côté fournisseur, avec un message lisible (affiché dans l'admin).</summary>
    public class FulfillmentException : Exception
    {
        public FulfillmentException(string message, Exception? inner = null) : base(message, inner) { }
    }
}
