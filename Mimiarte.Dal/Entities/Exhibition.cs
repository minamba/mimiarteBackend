namespace Mimiarte.Dal.Entities
{
    /// <summary>Exposition virtuelle (scène + JSON + réglages). Voir Mimiarte.Domain.Exhibitions.ExhibitionRecord.</summary>
    public partial class Exhibition
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string TitleJson { get; set; } = "{}";
        public int? CollectionId { get; set; }
        public bool IsDefault { get; set; }
        public string Status { get; set; } = "Draft";
        public string SceneKind { get; set; } = "Procedural";
        public string? SceneUrl { get; set; }
        public string? ThumbnailPath { get; set; }
        public string ConfigJson { get; set; } = "{}";
        public string ConfigVersion { get; set; } = string.Empty;
        public string? SettingsJson { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public DateTime? PublishedAt { get; set; }

        public virtual Collection? Collection { get; set; }
    }

    /// <summary>Réglages d'exposition propres à une collection (une ligne au plus par collection).</summary>
    public partial class CollectionExhibitionSettings
    {
        public int CollectionId { get; set; }
        /// <summary>Exposition choisie dans l'admin (null : règle automatique). Exposition supprimée : remise à null.</summary>
        public int? ExhibitionId { get; set; }
        public string SettingsJson { get; set; } = "{}";
        public DateTime UpdatedAt { get; set; }

        public virtual Collection Collection { get; set; } = null!;
        public virtual Exhibition? Exhibition { get; set; }
    }
}
