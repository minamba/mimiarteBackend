namespace Mimiarte.Dal.Entities
{
    /// <summary>Traduction d'un champ d'une œuvre ou d'une collection (table content_translations).</summary>
    public class ContentTranslation
    {
        public int Id { get; set; }
        public string Kind { get; set; } = string.Empty;
        public int EntityId { get; set; }
        public string Lang { get; set; } = string.Empty;
        public string Field { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public bool IsManual { get; set; }
        public string SourceHash { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
    }
}
