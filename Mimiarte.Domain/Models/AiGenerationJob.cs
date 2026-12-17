namespace Mimiarte.Domain.Models
{
    /// <summary>
    /// Une génération d'œuvres par IA lancée depuis l'admin : Claude imagine, kie.ai peint,
    /// le serveur crée les brouillons. Chaque œuvre de la série est suivie étape par étape.
    /// </summary>
    public class AiGenerationJob
    {
        public int Id { get; set; }
        public int CollectionId { get; set; }
        public int? ThemeId { get; set; }

        /// <summary>Régénération de l'image d'une œuvre existante (null : création de nouvelles œuvres).</summary>
        public int? TargetArtworkId { get; set; }               // null = sans thème, d'après la collection seule
        public int Count { get; set; }
        public string? AspectRatio { get; set; }        // null = choisie par Claude
        public string ImageModel { get; set; } = string.Empty;
        public bool Upscale { get; set; }
        public string? Instructions { get; set; }
        public string Status { get; set; } = AiJobStatus.Pending;
        public string? Step { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public decimal Credits { get; set; }             // crédits kie.ai réellement consommés
        public decimal ClaudeCostUsd { get; set; }       // estimation d'après les jetons
        public string? Error { get; set; }
        public List<AiGenerationItem> Items { get; set; } = new();
    }

    public class AiGenerationItem
    {
        public int Index { get; set; }
        public string Status { get; set; } = AiJobStatus.Pending;
        public string? Step { get; set; }
        public string? Title { get; set; }
        public string? AspectRatio { get; set; }
        public string? Prompt { get; set; }
        public int? ArtworkId { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public int? PrintWidth { get; set; }
        public int? PrintHeight { get; set; }
        public decimal? Price { get; set; }
        public decimal Credits { get; set; }
        public string? Error { get; set; }

        /// <summary>Œuvre créée mais avec une réserve (ex. fichier HD non agrandi : kie.ai indisponible).</summary>
        public string? Warning { get; set; }

        /// <summary>Adresse de l'image 4K chez kie.ai (conservée ~14 jours) : permet de refaire le fichier HD.</summary>
        public string? SourceUrl { get; set; }
    }

    public static class AiJobStatus
    {
        public const string Pending = "en_attente";
        public const string Running = "en_cours";
        public const string Done = "termine";
        public const string Partial = "partiel";
        public const string Failed = "echec";
    }
}
