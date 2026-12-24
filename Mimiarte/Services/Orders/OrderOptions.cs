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

        /// <summary>
        /// ANCIEN réglage (liste de pays), ignoré depuis les zones de livraison (23/12/2026) : les pays livrés sont ceux de
        /// <see cref="ShippingZones"/>. Gardé pour qu'une ancienne configuration se lise sans erreur.
        /// </summary>
        [Obsolete("Remplacé par ShippingZones (pays, frais et délais par zone).")]
        public List<string>? ShippingCountries { get; set; }

        /// <summary>
        /// Zones de livraison (pays, frais, délai, mention douane). Vide : grille par défaut
        /// <see cref="Mimiarte.Domain.Orders.ShippingRules.DefaultZones"/>. Pas de valeur par défaut ici : la liaison de
        /// configuration .NET AJOUTE aux listes initialisées au lieu de les remplacer.
        /// </summary>
        public List<Mimiarte.Domain.Orders.ShippingZone> ShippingZones { get; set; } = new();

        /// <summary>Zones retenues (configuration nettoyée, sinon grille par défaut).</summary>
        public IReadOnlyList<Mimiarte.Domain.Orders.ShippingZone> Zones() => Mimiarte.Domain.Orders.ShippingRules.Effective(ShippingZones);

        /// <summary>Pays des zones (UE et Monaco) : ceux ouverts tant que la table des tarifs de l'admin est vide.</summary>
        public IReadOnlyList<string> ZoneCountries() => Mimiarte.Domain.Orders.ShippingRules.Countries(Zones());

        /// <summary>
        /// Pays acceptés pour une adresse et lus dans les grilles Printumo : zones + pays hors UE livrés par Printumo. Un pays
        /// hors UE sans tarif chargé est refusé par le calcul des frais (panier et commande), jamais facturé au forfait.
        /// </summary>
        public IReadOnlyList<string> Countries() => Mimiarte.Domain.Orders.ShippingRules.AcceptedCountries(Zones());   // + toute l'UE (B013) et les 21 pays du 24/12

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
