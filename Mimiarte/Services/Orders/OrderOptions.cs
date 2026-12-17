namespace Mimiarte.Api.Services.Orders
{
    /// <summary>
    /// Section « Orders » (facultative : toutes les valeurs ont un défaut).
    /// SiteUrl : adresse publique du site React (liens des e-mails, retour de Stripe). Vide : en développement
    /// http://localhost:3000, en production l'adresse de la requête (front et API sur la même origine).
    /// </summary>
    public class OrderOptions
    {
        public const string Section = "Orders";

        public string? SiteUrl { get; set; }

        /// <summary>Pays de livraison acceptés (ISO 2 lettres). Les coûts sont calculés pour la France : rester prudent.</summary>
        public List<string> ShippingCountries { get; set; } = new() { "FR", "BE", "LU", "MC" };

        /// <summary>Relecture des statuts chez le fabricant (rattrape les notifications perdues).</summary>
        public int SyncIntervalMinutes { get; set; } = 60;   // Printumo conseille une relecture par heure (fabrication en quelques jours)

        public int MaxQuantityPerLine { get; set; } = 10;

        public int MaxLines { get; set; } = 20;

        /// <summary>Durée de validité du lien vers le fichier HD transmis au fabricant.</summary>
        public int PrintFileLinkDays { get; set; } = 14;
    }

    /// <summary>
    /// Section « Stripe » : clés du mode test (sk_test_…, pk_test_…) et secret de signature des notifications (whsec_…).
    /// Jamais dans un fichier versionné : user-secrets en développement, variables d'environnement sur le serveur
    /// (Stripe__SecretKey, Stripe__WebhookSecret).
    /// </summary>
    public class StripeOptions
    {
        public const string Section = "Stripe";

        public string? PublishableKey { get; set; }
        public string? SecretKey { get; set; }
        public string? WebhookSecret { get; set; }
    }
}
