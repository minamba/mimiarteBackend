namespace Mimiarte.Api.Request
{
    /// <summary>Relance d'une génération avec la même demande.</summary>
    public class RegenerateRequest
    {
        /// <summary>Supprimer d'abord les brouillons de l'ancienne génération (les œuvres publiées sont toujours gardées).</summary>
        public bool DeleteDrafts { get; set; }
    }
}
