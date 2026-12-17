namespace Mimiarte.Api.Services.Ai
{
    /// <summary>
    /// Section « Ai » : génération d'œuvres depuis l'admin (Claude écrit, kie.ai peint).
    /// Les deux clés sont des secrets : appsettings non versionnés, user-secrets ou variables d'environnement.
    /// </summary>
    public class AiOptions
    {
        public const string Section = "Ai";

        public string? AnthropicApiKey { get; set; }

        /// <summary>Modèle Claude qui écrit les prompts, titres et descriptions.</summary>
        public string ClaudeModel { get; set; } = "claude-opus-5-5";

        public string? KieApiKey { get; set; }
        public string KieBaseUrl { get; set; } = "https://api.kie.ai";
        public string KieUploadUrl { get; set; } = "https://kieai.redpandaai.co/api/file-stream-upload";

        /// <summary>Modèles d'image proposés dans l'admin (identifiant kie.ai → crédits en 4K).</summary>
        public List<AiImageModel> ImageModels { get; set; } = new()
        {
            new() { Id = "nano-banana-2-1", Label = "Nano Banana 2.1 (recommandé)", Credits4K = 9 },
            new() { Id = "nano-banana-2", Label = "Nano Banana 2 (détails plus riches)", Credits4K = 18 },
        };

        /// <summary>Crédits d'un agrandissement ×2 jusqu'à 67 Mpx (tarif kie « 8K »).</summary>
        public decimal UpscaleCredits { get; set; } = 12;

        /// <summary>Nombre maximal d'œuvres par génération.</summary>
        public int MaxPerJob { get; set; } = 4;

        public bool IsConfigured => !string.IsNullOrWhiteSpace(AnthropicApiKey) && !string.IsNullOrWhiteSpace(KieApiKey);
    }

    public class AiImageModel
    {
        public string Id { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public decimal Credits4K { get; set; }
    }
}
