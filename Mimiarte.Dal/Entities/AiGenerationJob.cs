namespace Mimiarte.Dal.Entities
{
    /// <summary>Journal des générations d'œuvres par IA (le détail de chaque œuvre est stocké en JSON).</summary>
    public partial class AiGenerationJob
    {
        public int Id { get; set; }
        public int CollectionId { get; set; }
        public int? ThemeId { get; set; }
        public int? TargetArtworkId { get; set; }
        public int Count { get; set; }
        public string? AspectRatio { get; set; }
        public string ImageModel { get; set; } = string.Empty;
        public bool Upscale { get; set; }
        public string? Instructions { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? Step { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public decimal Credits { get; set; }
        public decimal ClaudeCostUsd { get; set; }
        public string? Error { get; set; }
        public string ItemsJson { get; set; } = "[]";
    }
}
