namespace Mimiarte.Domain.Models
{
    public class HomeImage
    {
        public int Id { get; set; }
        public string? Key { get; set; }
        public string? ImagePath { get; set; }
        public string? AltText { get; set; }
        public string? Framing { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
}
