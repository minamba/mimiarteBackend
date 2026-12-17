namespace Mimiarte.Domain.Repositories
{
    /// <summary>Ventes d'une œuvre sur la période : exemplaires payés (commandes non annulées ni remboursées).</summary>
    public sealed record ArtworkSales(int ArtworkId, int Quantity, DateTime LastSoldAt);

    public interface IBestSellerRepository
    {
        /// <summary>Œuvres PUBLIÉES vendues depuis <paramref name="since"/>, avec leurs quantités.</summary>
        Task<IReadOnlyList<ArtworkSales>> GetSalesSinceAsync(DateTime since, CancellationToken ct = default);
    }
}

namespace Mimiarte.Domain.Showcase
{
    using Mimiarte.Domain.Repositories;

    /// <summary>
    /// Règles de la page « Best-sellers » (choix de l'utilisateur, 2026-12-16) : classement par VENTES RÉELLES
    /// (exemplaires payés sur 90 jours). Tant que trop peu d'œuvres se sont vendues, la page s'appelle « Nos coups de cœur »
    /// et montre la sélection de l'équipe : on n'affiche jamais « best-seller » sur une œuvre qui ne se vend pas
    /// (pratique commerciale trompeuse, art. L121-2 du Code de la consommation).
    /// </summary>
    public static class BestSellerRules
    {
        public const int PeriodDays = 90;
        /// <summary>Nombre minimal d'œuvres différentes vendues pour afficher un classement.</summary>
        public const int MinRankedArtworks = 4;
        public const int MaxItems = 12;

        /// <summary>Classement : plus d'exemplaires d'abord, puis vente la plus récente. Vide si trop peu de ventes.</summary>
        public static IReadOnlyList<int> Rank(IEnumerable<ArtworkSales> sales)
        {
            var ranked = sales.Where(s => s.Quantity > 0)
                .OrderByDescending(s => s.Quantity).ThenByDescending(s => s.LastSoldAt).ThenBy(s => s.ArtworkId)
                .Select(s => s.ArtworkId).Distinct().ToList();
            return ranked.Count < MinRankedArtworks ? Array.Empty<int>() : ranked.Take(MaxItems).ToList();
        }
    }
}
