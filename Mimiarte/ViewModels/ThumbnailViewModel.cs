namespace Mimiarte.Api.ViewModels
{
    /// <summary>Vignette WebP d'une image d'œuvre (pour srcset) : largeur réelle en px et adresse publique (/media/…).</summary>
    public class ThumbnailViewModel
    {
        public int Width { get; set; }
        public string Url { get; set; } = string.Empty;
    }
}
