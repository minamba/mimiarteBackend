namespace Mimiarte.Domain.Models
{
    /// <summary>Emplacements d'images gérés depuis l'admin (accueil, page de connexion), hors couvertures de collections.</summary>
    public static class HomeImageKeys
    {
        public const string Hero = "hero";           // fond du hero
        public const string Featured = "featured";   // bannière « Nouvelle collection »
        public const string Login = "login";         // fond de la page de connexion (serveur d'identité)

        public static readonly IReadOnlyList<string> All = new[] { Hero, Featured, Login };

        public static bool IsValid(string? key) => key != null && All.Contains(key);
    }
}
