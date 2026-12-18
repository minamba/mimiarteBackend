namespace Mimiarte.Domain.Exhibitions
{
    /// <summary>Résultat d'une règle : refus (code + message + statut HTTP conseillé) ou accord (avec ou sans changement).</summary>
    public sealed record ExhibitionDecision(bool Allowed, bool Changes, string? Code, string? Message, int HttpStatus)
    {
        public static ExhibitionDecision Ok(bool changes) => new(true, changes, null, null, 200);
        public static ExhibitionDecision Refuse(string code, string message, int httpStatus) => new(false, false, code, message, httpStatus);
    }

    /// <summary>
    /// Transitions d'état contrôlées côté serveur, idempotentes :
    /// Brouillon → Publiée, Retirée → Publiée, Publiée → Publiée (rien ne change) ;
    /// Publiée → Retirée, Retirée → Retirée (rien ne change) ; Brouillon → Retirée refusé.
    /// Au plus UNE exposition dédiée publiée par collection (doublée en base par un index unique filtré).
    /// </summary>
    public static class ExhibitionTransitions
    {
        public static ExhibitionDecision Publish(ExhibitionRecord target, IEnumerable<ExhibitionRecord> all)
        {
            if (target.Status == ExhibitionStatuses.Published) return ExhibitionDecision.Ok(false);

            if (!target.IsDefault)
            {
                if (target.CollectionId == null)
                    return ExhibitionDecision.Refuse(ExhibitionErrors.NoCollection,
                        "Rattachez d'abord cette exposition à une collection.", 400);
                if (OtherPublishedDedicated(target.Id, target.CollectionId.Value, all) is { } other)
                    return ExhibitionDecision.Refuse(ExhibitionErrors.AlreadyPublished,
                        $"La collection a déjà une exposition dédiée publiée ({other.Code}) : retirez-la d'abord.", 409);
            }
            return ExhibitionDecision.Ok(true);
        }

        public static ExhibitionDecision Withdraw(ExhibitionRecord target) => target.Status switch
        {
            ExhibitionStatuses.Published => ExhibitionDecision.Ok(true),
            ExhibitionStatuses.Withdrawn => ExhibitionDecision.Ok(false),
            _ => ExhibitionDecision.Refuse(ExhibitionErrors.ForbiddenTransition,
                "Un brouillon jamais publié ne peut pas être retiré.", 409),
        };

        /// <summary>Changement de collection (PUT admin). <paramref name="collectionId"/> = nouvelle valeur (null : détacher).</summary>
        public static ExhibitionDecision Attach(ExhibitionRecord target, int? collectionId, IEnumerable<ExhibitionRecord> all)
        {
            if (collectionId == target.CollectionId) return ExhibitionDecision.Ok(false);
            if (target.IsDefault && collectionId != null)
                return ExhibitionDecision.Refuse(ExhibitionErrors.DefaultHasNoCollection,
                    "L'exposition par défaut sert toutes les collections : elle ne se rattache à aucune.", 400);
            if (target.Status == ExhibitionStatuses.Published)
            {
                if (collectionId == null)
                    return ExhibitionDecision.Refuse(ExhibitionErrors.ForbiddenTransition,
                        "Retirez l'exposition avant de la détacher de sa collection.", 409);
                if (OtherPublishedDedicated(target.Id, collectionId.Value, all) is { } other)
                    return ExhibitionDecision.Refuse(ExhibitionErrors.AlreadyPublished,
                        $"La collection a déjà une exposition dédiée publiée ({other.Code}).", 409);
            }
            return ExhibitionDecision.Ok(true);
        }

        private static ExhibitionRecord? OtherPublishedDedicated(int selfId, int collectionId, IEnumerable<ExhibitionRecord> all)
            => all.FirstOrDefault(e => e.Id != selfId && !e.IsDefault && e.CollectionId == collectionId
                                       && e.Status == ExhibitionStatuses.Published);
    }
}
