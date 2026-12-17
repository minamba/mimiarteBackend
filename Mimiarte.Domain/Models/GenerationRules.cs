namespace Mimiarte.Domain.Models
{
    /// <summary>
    /// Règles de génération appliquées à TOUTES les séries, quel que soit le thème
    /// et même si l'admin n'écrit aucune directive. Elles seront placées en tête
    /// des instructions envoyées à l'IA texte (rédaction des prompts) et à l'IA image.
    /// Les directives du thème s'ajoutent à ces règles, elles ne les remplacent pas.
    /// </summary>
    public static class GenerationRules
    {
        public static readonly IReadOnlyList<string> Rules = new[]
        {
            "Chaque tableau doit être extrêmement original : une composition, un sujet et un point de vue inédits.",
            "Un tableau ne doit jamais ressembler à un autre tableau de la série, ni aux générations précédentes du thème ou de la collection.",
            "Les tableaux ne doivent pas ressembler à ce qui se vend déjà sur le marché de la décoration murale (posters et toiles déco standardisés, clichés du genre).",
            "Ne jamais imiter ni citer une œuvre existante ou un artiste nommé, vivant ou non.",
            "Aucun texte, logo, signature, filigrane ni marque dans l'image.",
        };
    }
}
