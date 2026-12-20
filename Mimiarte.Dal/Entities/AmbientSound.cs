namespace Mimiarte.Dal.Entities
{
    /// <summary>Son d'ambiance importé dans l'admin. Voir Mimiarte.Domain.Ambience.AmbientSoundRecord.</summary>
    public partial class AmbientSound
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long Bytes { get; set; }
        public string Sha256 { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Son d'ambiance attribué à une collection (une ligne au plus par collection ; aucune = ambiance par défaut).</summary>
    public partial class CollectionAmbientSound
    {
        public int CollectionId { get; set; }
        public int SoundId { get; set; }
        public DateTime UpdatedAt { get; set; }

        public virtual Collection? Collection { get; set; }
        public virtual AmbientSound? Sound { get; set; }
    }
}
