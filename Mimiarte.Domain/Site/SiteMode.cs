namespace Mimiarte.Domain.Site
{
    /// <summary>
    /// Mode du site, choisi dans l'admin. Chaque changement ajoute une ligne (journal) ; la dernière fait foi.
    /// </summary>
    public class SiteModeSetting
    {
        public int Id { get; set; }
        public string Mode { get; set; } = SiteModes.Open;
        /// <summary>Message affiché aux visiteurs (bandeau ou page de maintenance). Vide : texte par défaut du mode.</summary>
        public string? Message { get; set; }
        /// <summary>Date de réouverture annoncée (facultative).</summary>
        public DateTime? ReopenAt { get; set; }
        public DateTime ChangedAt { get; set; }
        public string? ChangedBy { get; set; }
    }

    public static class SiteModes
    {
        /// <summary>Boutique ouverte : tout fonctionne.</summary>
        public const string Open = "ouvert";
        /// <summary>Site fermé au public (page « Bientôt de retour ») ; l'équipe connectée le voit normalement.</summary>
        public const string Maintenance = "maintenance";
        /// <summary>Site visible, commandes suspendues (bandeau avec la date de reprise).</summary>
        public const string Holiday = "vacances";
        /// <summary>Site visible, achats pas encore ouverts (lancement, avant-première).</summary>
        public const string Preview = "avant-premiere";

        public static readonly string[] All = { Open, Maintenance, Holiday, Preview };

        public static bool IsValid(string? mode) => mode != null && All.Contains(mode);

        /// <summary>Les commandes sont-elles acceptées dans ce mode ? (contrôlé aussi par le serveur au moment de payer)</summary>
        public static bool CanBuy(string mode) => mode == Open;
    }
}
