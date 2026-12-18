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
        public int ArtworkCount { get; set; }
        /// <summary>Mise en avant dans la grande section de l'accueil (« Vitrine »).</summary>
        public bool IsShowcase { get; set; }
        /// <summary>En ligne sur le site (dépubliée : visible seulement dans l'admin).</summary>
        public bool IsPublished { get; set; } = true;
        /// <summary>« À partir de » : plus petit « À partir de » de ses œuvres publiées ; null = aucune vendable.</summary>
        public decimal? FromPrice { get; set; }
    }
}
