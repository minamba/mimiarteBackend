namespace Mimiarte.Domain.Exhibitions
{
    /// <summary>
    /// Exposition virtuelle : UN SEUL moteur (règle de Min's du 18/12/2026) ; une exposition = scène (procédurale ou GLB)
    /// + JSON de configuration + réglages admin, jamais de code dédié.
    /// Une exposition « par défaut » (L'Hémicycle, EXPO-DEFAUT-01) n'a pas de collection : elle sert toute collection
    /// sans exposition dédiée publiée. Une exposition « dédiée » est rattachée à UNE collection.
    /// </summary>
    public class ExhibitionRecord
    {
        public int Id { get; set; }
        /// <summary>Code stable venu du JSON (<c>exhibitionId</c>, ex. « EXPO-DEFAUT-01 ») : clé de l'import idempotent.</summary>
        public string Code { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        /// <summary>Titre par langue, JSON objet (<c>{"fr":"…","en":"…"}</c>).</summary>
        public string TitleJson { get; set; } = "{}";
        /// <summary>Collection d'une exposition dédiée ; toujours null pour l'exposition par défaut.</summary>
        public int? CollectionId { get; set; }
        public bool IsDefault { get; set; }
        public string Status { get; set; } = ExhibitionStatuses.Draft;
        public string SceneKind { get; set; } = SceneKinds.Procedural;
        public string? SceneUrl { get; set; }
        public string? ThumbnailPath { get; set; }
        /// <summary>JSON complet de l'exposition (celui de Zakariya), tel qu'importé.</summary>
        public string ConfigJson { get; set; } = "{}";
        public string ConfigVersion { get; set; } = string.Empty;
        /// <summary>Réglages propres à l'exposition (mêmes clés et listes fermées que les réglages de collection).</summary>
        public string? SettingsJson { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public DateTime? PublishedAt { get; set; }

        public bool IsPublished => Status == ExhibitionStatuses.Published;

        public ExhibitionRecord Clone() => (ExhibitionRecord)MemberwiseClone();
    }

    /// <summary>Réglages d'exposition choisis pour UNE collection (teinte, bois, sol, lumière, moment, taille, œuvre signature).</summary>
    public class CollectionExhibitionSettingsRecord
    {
        public int CollectionId { get; set; }
        /// <summary>Exposition choisie dans l'admin pour cette collection (null : règle automatique).</summary>
        public int? ExhibitionId { get; set; }
        public string SettingsJson { get; set; } = "{}";
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>États d'une exposition. Transitions contrôlées par <see cref="ExhibitionTransitions"/>.</summary>
    public static class ExhibitionStatuses
    {
        public const string Draft = "Draft";
        public const string Published = "Published";
        public const string Withdrawn = "Withdrawn";

        public static readonly string[] All = { Draft, Published, Withdrawn };
    }

    public static class SceneKinds
    {
        /// <summary>Scène construite par le moteur à partir du JSON (L'Hémicycle aujourd'hui).</summary>
        public const string Procedural = "Procedural";
        /// <summary>Scène livrée en GLB (SceneUrl).</summary>
        public const string Glb = "Glb";

        public static readonly string[] All = { Procedural, Glb };
    }

    /// <summary>Codes d'erreur renvoyés par l'API (stables : le front et les tests s'y fient).</summary>
    public static class ExhibitionErrors
    {
        /// <summary>Scène GLB refusée à l'envoi (400, message exact de GlbSceneValidator).</summary>
        public const string SceneInvalid = "SCENE_INVALIDE";
        /// <summary>Aucune exposition à montrer pour cette collection (404).</summary>
        public const string Absent = "EXPOSITION_ABSENTE";
        /// <summary>Une autre exposition dédiée est déjà publiée pour cette collection (409).</summary>
        public const string AlreadyPublished = "EXPOSITION_DEJA_PUBLIEE";
        /// <summary>Transition refusée (ex. retirer un brouillon jamais publié) (409).</summary>
        public const string ForbiddenTransition = "TRANSITION_INTERDITE";
        /// <summary>Une exposition dédiée doit avoir une collection pour être publiée (400).</summary>
        public const string NoCollection = "EXPOSITION_SANS_COLLECTION";
        /// <summary>L'exposition par défaut ne se rattache à aucune collection (400).</summary>
        public const string DefaultHasNoCollection = "EXPOSITION_DEFAUT_SANS_COLLECTION";
        /// <summary>Une autre exposition par défaut existe déjà (409).</summary>
        public const string DefaultExists = "EXPOSITION_DEFAUT_EXISTE";
        /// <summary>Le JSON importé est refusé (400).</summary>
        public const string InvalidImport = "IMPORT_INVALIDE";
        /// <summary>Réglages hors des listes fermées du JSON (400).</summary>
        public const string InvalidSettings = "REGLAGES_INVALIDES";
        public const string NotFound = "INTROUVABLE";
    }

    /// <summary>Conflit d'unicité détecté par la base (index uniques filtrés) : traduit en 409 par l'API.</summary>
    public class ExhibitionConflictException : Exception
    {
        public ExhibitionConflictException(string code, string message, Exception? inner = null) : base(message, inner) => Code = code;
        public string Code { get; }
    }
}
