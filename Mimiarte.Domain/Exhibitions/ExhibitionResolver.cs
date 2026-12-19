namespace Mimiarte.Domain.Exhibitions
{
    /// <summary>Exposition retenue pour une collection, ou la raison de son absence.</summary>
    public sealed record ExhibitionResolution(ExhibitionRecord? Exhibition, bool IsDedicated, string Reason, bool IsChosen = false)
    {
        public bool Found => Exhibition != null;
    }

    /// <summary>
    /// Règle unique « quelle exposition pour cette collection ? » (pure : aucune base, aucun réseau).
    /// 1. Moins de <see cref="MinimumPublishedArtworks"/> œuvres publiées : aucune (règle « minimum » du JSON :
    ///    « 1 seule œuvre : pas d'exposition 3D, la fiche suffit ») ;
    /// 2. l'exposition CHOISIE dans l'admin pour la collection (n'importe quel espace, partageable entre collections),
    ///    si elle est PUBLIÉE ;
    /// 3. sinon une exposition dédiée PUBLIÉE de la collection : elle ;
    /// 4. sinon l'exposition par défaut PUBLIÉE : elle ;
    /// 5. sinon aucune. Un brouillon ou une exposition retirée n'est jamais montré (choisie ou non).
    /// </summary>
    public static class ExhibitionResolver
    {
        /// <summary>« Collection publiée » = au moins 2 œuvres publiées (décision à confirmer par Min's).</summary>
        public const int MinimumPublishedArtworks = 2;

        public static ExhibitionResolution Resolve(int collectionId, int publishedArtworkCount, IEnumerable<ExhibitionRecord> exhibitions,
            int? chosenExhibitionId = null)
        {
            if (publishedArtworkCount < MinimumPublishedArtworks)
                return new(null, false, $"moins de {MinimumPublishedArtworks} œuvres publiées ({publishedArtworkCount})");

            var all = exhibitions as IReadOnlyCollection<ExhibitionRecord> ?? exhibitions.ToList();

            if (chosenExhibitionId is { } chosenId)
            {
                var chosen = all.FirstOrDefault(e => e.Id == chosenId);
                if (chosen?.Status == ExhibitionStatuses.Published) return new(chosen, false, "exposition choisie", IsChosen: true);
                var fallback = Automatic(collectionId, all);
                var why = chosen == null ? "exposition choisie introuvable" : $"exposition choisie {chosen.Code} non publiée";
                return fallback with { Reason = $"{why}, à la place : {fallback.Reason}" };
            }

            return Automatic(collectionId, all);
        }

        // Règle automatique (sans choix de l'admin) : dédiée publiée, sinon défaut publiée.
        private static ExhibitionResolution Automatic(int collectionId, IReadOnlyCollection<ExhibitionRecord> all)
        {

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
