namespace Mimiarte.Dal.Entities
{
    /// <summary>
    /// Image modifiable de la page d'accueil (hero, bannière « collection à la une »…).
    /// Une ligne par emplacement (Key). ImagePath null = image par défaut du site.
    /// </summary>
    public partial class HomeImage
    {
        public int Id { get; set; }
        public string? Key { get; set; }
        public string? ImagePath { get; set; }   // URL publique (/media/home/...)
        public string? AltText { get; set; }
        public string? Framing { get; set; }     // cadrage JSON : { desktop:{x,y,zoom}, mobile:{x,y,zoom} }
        public DateTime? UpdatedAt { get; set; }
    }
}
