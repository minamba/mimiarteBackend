namespace Mimiarte.Dal.Entities
{
    /// <summary>
    /// Brief de génération interne à l'admin, rattaché à une collection.
    /// Sert à produire une série de tableaux cohérents (prompts, titres, descriptions).
    /// </summary>
    public partial class Theme
    {
        public int Id { get; set; }
        public int? CollectionId { get; set; }
        public string? Name { get; set; }
        public string? Slug { get; set; }
        public string? Description { get; set; }      // l'univers, en langage naturel
        public string? StylePrompt { get; set; }      // direction artistique (composition, ambiance, lumière)
        public string? Palette { get; set; }          // couleurs dominantes
        public string? Technique { get; set; }        // rendu imité : huile, aquarelle, encre...
        public string? AvoidPrompt { get; set; }      // ce qu'il faut éviter
        public string? Directives { get; set; }       // consignes libres de l'admin pour la génération
        public int? ArtworkCount { get; set; }        // nombre de tableaux à générer par série
        public DateTime? CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        public virtual Collection? Collection { get; set; }
    }
}
