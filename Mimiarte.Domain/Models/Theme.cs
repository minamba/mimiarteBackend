namespace Mimiarte.Domain.Models
{
    public class Theme
    {
        public int Id { get; set; }
        public int? CollectionId { get; set; }
        public string? CollectionName { get; set; }   // lecture seule, rempli par le repository
        public string? Name { get; set; }
        public string? Slug { get; set; }
        public string? Description { get; set; }
        public string? StylePrompt { get; set; }
        public string? Palette { get; set; }
        public string? Technique { get; set; }
        public string? AvoidPrompt { get; set; }
        public string? Directives { get; set; }
        public int? ArtworkCount { get; set; }
        public DateTime? CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
}
