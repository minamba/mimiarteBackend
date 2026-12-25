using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Ai;
using Mimiarte.Domain.Translations;

namespace Mimiarte.Api.Services.Translations
{
    /// <summary>
    /// Traduit les champs français d'une œuvre ou d'une collection dans les 6 langues du site, en UN appel à Claude
    /// (réponse JSON au schéma imposé). Ton d'une galerie d'art : titres traduits avec soin (ils restent poétiques),
    /// noms propres conservés, texte alternatif descriptif et simple.
    /// </summary>
    public class ContentTranslator
    {
        private const string SystemPrompt = """
            Tu es le traducteur d'une galerie d'art contemporain en ligne haut de gamme (Mimiarte).
            Tu traduis depuis le français des titres d'œuvres, descriptions, techniques et textes alternatifs d'images.
            Règles :
            - Fidèle au sens ET au ton : élégant, sensible, jamais publicitaire ni littéral mot à mot.
            - Titres : une traduction naturelle et évocatrice dans chaque langue (comme le ferait un musée), sans guillemets.
            - Garde les noms propres et lieux tels qu'on les écrit dans la langue cible (Fuji, Provence…), et la marque « Mimiarte » telle quelle.
            - Techniques et matériaux : termes usuels du métier dans la langue cible (papier fine art, toile, feuille d'or…).
            - Texte alternatif : description concrète et simple de l'image, pour les lecteurs d'écran.
            - Conserve les retours à la ligne. N'ajoute rien, ne résume rien.
            - Anglais britannique ; espagnol d'Espagne ; arabe standard moderne ; chinois simplifié (Chine continentale).
            Réponds uniquement avec le JSON demandé.
            """;

        private readonly AiOptions _options;
        private readonly ILogger<ContentTranslator> _logger;

        public ContentTranslator(IOptions<AiOptions> options, ILogger<ContentTranslator> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.AnthropicApiKey);

        /// <summary>langue → (champ → texte traduit).</summary>
        public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> TranslateAsync(
            TranslationSource source, IReadOnlyCollection<string> languages, CancellationToken ct)
        {
            if (!IsConfigured) throw new InvalidOperationException("Clé Anthropic absente (Ai:AnthropicApiKey) : traduction impossible.");
            var fields = source.Fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToDictionary(f => f.Key, f => f.Value.Trim());
            if (fields.Count == 0 || languages.Count == 0) return new Dictionary<string, IReadOnlyDictionary<string, string>>();

            var fieldSchema = new
            {
                type = "object",
                additionalProperties = false,
                required = fields.Keys.ToArray(),
                properties = fields.Keys.ToDictionary(k => k, _ => new { type = "string" }),
            };
            var schema = new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement("object"),
                ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
                ["required"] = JsonSerializer.SerializeToElement(languages.ToArray()),
                ["properties"] = JsonSerializer.SerializeToElement(languages.ToDictionary(l => l, _ => fieldSchema)),
            };

            var prompt = new StringBuilder();
            prompt.AppendLine($"Traduis ce contenu ({(source.Kind == ContentKinds.Artwork ? "une œuvre" : source.Kind == "promotion" ? "un badge promotionnel très court affiché près du prix, 60 caractères au plus" : "une collection d'œuvres")}) du français vers : "
                + string.Join(", ", languages.Select(l => $"{l} ({SiteLanguages.Names[l]})")) + ".");
            prompt.AppendLine("Renvoie, pour chaque code de langue, les mêmes champs traduits.");
            prompt.AppendLine();
            foreach (var (k, v) in fields) prompt.AppendLine($"[{k}]\n{v}\n");

            AnthropicClient client = new() { ApiKey = _options.AnthropicApiKey };
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = _options.ClaudeModel,
                MaxTokens = 16000,
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig { Effort = Effort.Medium, Format = new BetaJsonOutputFormat { Schema = schema } },
                System = SystemPrompt,
                Messages = [new BetaUserMessageParam { Content = prompt.ToString() }],
            }, cancellationToken: ct);

            if (response.StopReason == "refusal") throw new InvalidOperationException("Claude a refusé de traduire ce contenu.");
            if (response.StopReason == "max_tokens") throw new InvalidOperationException("Traduction incomplète (texte trop long).");

            var json = string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : string.Empty));
            using var doc = JsonDocument.Parse(json);
            var result = new Dictionary<string, IReadOnlyDictionary<string, string>>();
            foreach (var lang in languages)
            {
                if (!doc.RootElement.TryGetProperty(lang, out var obj) || obj.ValueKind != JsonValueKind.Object) continue;
                var values = new Dictionary<string, string>();
                foreach (var k in fields.Keys)
                    if (obj.TryGetProperty(k, out var v) && v.GetString() is { Length: > 0 } text) values[k] = text.Trim();
                result[lang] = values;
            }
            _logger.LogInformation("Traduction {Kind} {Id} : {Langs} langue(s) ({In} jetons lus, {Out} écrits).",
                source.Kind, source.EntityId, result.Count, response.Usage.InputTokens, response.Usage.OutputTokens);
            return result;
        }
    }
}
