namespace Mimiarte.Domain.Exhibitions
{
    /// <summary>Exposition retenue pour une collection, ou la raison de son absence.</summary>
    public sealed record ExhibitionResolution(ExhibitionRecord? Exhibition, bool IsDedicated, string Reason)
    {
        public bool Found => Exhibition != null;
    }

    /// <summary>
    /// Règle unique « quelle exposition pour cette collection ? » (pure : aucune base, aucun réseau).
    /// 1. Moins de <see cref="MinimumPublishedArtworks"/> œuvres publiées : aucune (règle « minimum » du JSON :
    ///    « 1 seule œuvre : pas d'exposition 3D, la fiche suffit ») ;
    /// 2. une exposition dédiée PUBLIÉE de la collection : elle ;
    /// 3. sinon l'exposition par défaut PUBLIÉE : elle ;
    /// 4. sinon aucune. Un brouillon ou une exposition retirée n'est jamais montré.
    /// </summary>
    public static class ExhibitionResolver
    {
        /// <summary>« Collection publiée » = au moins 2 œuvres publiées (décision à confirmer par Min's).</summary>
        public const int MinimumPublishedArtworks = 2;

        public static ExhibitionResolution Resolve(int collectionId, int publishedArtworkCount, IEnumerable<ExhibitionRecord> exhibitions)
        {
            if (publishedArtworkCount < MinimumPublishedArtworks)
                return new(null, false, $"moins de {MinimumPublishedArtworks} œuvres publiées ({publishedArtworkCount})");

            var all = exhibitions as IReadOnlyCollection<ExhibitionRecord> ?? exhibitions.ToList();

            var dedicated = all
                .Where(e => !e.IsDefault && e.CollectionId == collectionId && e.Status == ExhibitionStatuses.Published)
                .OrderBy(e => e.Id)
                .FirstOrDefault();
            if (dedicated != null) return new(dedicated, true, "exposition dédiée publiée");

            var byDefault = all.FirstOrDefault(e => e.IsDefault && e.Status == ExhibitionStatuses.Published);
            if (byDefault != null) return new(byDefault, false, "exposition par défaut");

            return new(null, false, all.Any(e => e.IsDefault)
                ? "exposition par défaut non publiée (brouillon ou retirée)"
                : "aucune exposition publiée");
        }
    }
}
