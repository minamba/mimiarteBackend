namespace Mimiarte.Api.ViewModels
{
    public class CollectionViewModel
    {
        public int Id { get; set; }
        public string? Slug { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public int? SortOrder { get; set; }
        public string? CoverImagePath { get; set; }
        public string? CoverAlt { get; set; }
        public FramingViewModel? CoverFraming { get; set; }   // null = jamais recadrée
        public int ThemeCount { get; set; }
        public int ArtworkCount { get; set; }   // œuvres publiées
    }
}
