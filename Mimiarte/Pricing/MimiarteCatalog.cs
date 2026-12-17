using Mimiarte.Domain.Pricing;

namespace Mimiarte.Api.Pricing
{
    /// <summary>
    /// Ce que Mimiarte vend (positionnement galerie) : deux produits finis, prêts à accrocher.
    /// Le premier support est la version de base (il porte le prix saisi dans l'admin) ; dans chaque support,
    /// le premier cadre est celui de la version de base. Les codes doivent exister dans la correspondance
    /// du fournisseur (Fulfillment:Printumo:Supports) : sinon l'option n'est simplement pas proposée.
    /// </summary>
    public static class MimiarteCatalog
    {
        public static readonly IReadOnlyList<CatalogSupport> Supports = new[]
        {
            new CatalogSupport(
                "papier",
                "Tirage d’art encadré",
                "Papier fine art mat 230 g, cadre en bois et plexiglas de protection. Livré prêt à accrocher.",
                new[]
                {
                    new CatalogFrame("noir", "Noir"),
                    new CatalogFrame("chene", "Chêne naturel"),
                    new CatalogFrame("blanc", "Blanc"),
                    new CatalogFrame("chene-fonce", "Chêne foncé"),
                },
                new[] { new CatalogFrame("blanc", "Passe-partout blanc") },
                AlwaysFramed: true),
            new CatalogSupport(
                "toile",
                "Toile",
                "Toile 340 g tendue sur châssis en bois : rendu peinture, sans reflet. Avec ou sans cadre flottant.",
                new[]
                {
                    new CatalogFrame("aucun", "Sans cadre"),
                    new CatalogFrame("noir", "Cadre flottant noir"),
                    new CatalogFrame("chene", "Cadre flottant chêne"),
                    new CatalogFrame("blanc", "Cadre flottant blanc"),
                    new CatalogFrame("chene-fonce", "Cadre flottant chêne foncé"),
                },
                Array.Empty<CatalogFrame>(),
                AlwaysFramed: false),
        };
    }
}
