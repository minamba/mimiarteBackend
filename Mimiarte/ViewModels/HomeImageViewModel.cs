namespace Mimiarte.Api.ViewModels
{
    public class HomeImageViewModel
    {
        public string? Key { get; set; }
        public string? ImagePath { get; set; }   // null = image par défaut du site
        public string? AltText { get; set; }
        public FramingViewModel? Framing { get; set; }   // null = jamais recadrée (cadrage par défaut du site)
        public DateTime? UpdatedAt { get; set; }
    }
}
