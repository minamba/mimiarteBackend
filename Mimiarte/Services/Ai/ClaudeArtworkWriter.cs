using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Models;

namespace Mimiarte.Api.Services.Ai
{
    /// <summary>Une œuvre imaginée par Claude, prête à être peinte.</summary>
    public record ArtworkIdea(string Title, string Description, string Alt, string AspectRatio, string Prompt, string? Technique = null);

    public record ArtworkBrief(
        Collection Collection,
        Theme? Theme,                   // null : d'après la collection seule
        int Count,
        string? AspectRatio,            // imposée par l'admin, sinon Claude choisit
        string? Instructions,
        IReadOnlyList<string> ExistingTitles);

    public record ArtworkIdeas(IReadOnlyList<ArtworkIdea> Ideas, long InputTokens, long OutputTokens);

    /// <summary>Œuvre existante dont on refait l'image : sa fiche (titre, descriptions) fait foi.</summary>
    public record ImageBrief(
        Collection Collection,
        Theme? Theme,
        string Title,
        string? Description,
        string? Alt,
        string AspectRatio,
        string? OriginalPrompt,
        string? Instructions);

    public record ImagePrompt(string Prompt, long InputTokens, long OutputTokens);

    /// <summary>
    /// Claude imagine les œuvres d'une série : prompts d'image (en anglais, structure du guide d'impression),
    /// titres, descriptions et textes alternatifs (en français). Le bloc « impression » fixe est ajouté par le code.
    /// </summary>
    public class ClaudeArtworkWriter
    {
        /// <summary>Proportions vendables chez le fournisseur (guide d'impression, section 1).</summary>
        public static readonly string[] AllowedRatios = { "4:3", "3:4", "3:2", "2:3", "1:1", "5:4", "4:5" };

        /// <summary>Bloc 6 du guide : contraintes d'impression, ajouté tel quel à chaque prompt.</summary>
        public const string PrintBlock =
            "Composition: the painting fills the entire image edge to edge, flat frontal view of the canvas surface only, " +
            "all important elements kept well inside the frame with generous breathing room near the borders. " +
            "No frame, no wall, no room, no easel, no border, no mat, no text, no signature, no watermark, no logo, no people unless requested.";

        private readonly AiOptions _options;
        private readonly ILogger<ClaudeArtworkWriter> _logger;

        public ClaudeArtworkWriter(IOptionsSnapshot<AiOptions> options, ILogger<ClaudeArtworkWriter> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        public async Task<ArtworkIdeas> WriteAsync(ArtworkBrief brief, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_options.AnthropicApiKey))
                throw new InvalidOperationException("Clé Anthropic absente (Ai:AnthropicApiKey).");

            AnthropicClient client = new() { ApiKey = _options.AnthropicApiKey };
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = _options.ClaudeModel,
                MaxTokens = 16000,
                // Si un filtre de sécurité refuse la demande, l'API la relance sur un autre modèle (choix automatique).
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig
                {
                    Effort = Effort.High,
                    Format = new BetaJsonOutputFormat { Schema = Schema() },
                },
                System = SystemPrompt,
                Messages = [new BetaUserMessageParam { Content = UserPrompt(brief) }],
            }, cancellationToken: ct);

            if (response.StopReason == "refusal")
                throw new InvalidOperationException("Claude a refusé cette demande : reformulez la consigne ou le thème.");
            if (response.StopReason == "max_tokens")
                throw new InvalidOperationException("Réponse de Claude incomplète : réduisez le nombre d'œuvres.");

            var json = string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : string.Empty));
            using var doc = JsonDocument.Parse(json);
            var ideas = doc.RootElement.GetProperty("artworks").EnumerateArray().Select(a =>
            {
                var ratio = brief.AspectRatio ?? a.GetProperty("aspect_ratio").GetString() ?? "4:3";
                if (!AllowedRatios.Contains(ratio)) ratio = "4:3";
                var prompt = a.GetProperty("prompt").GetString()!.Trim().TrimEnd('.');
                return new ArtworkIdea(
                    Clip(a.GetProperty("title").GetString(), 120),
                    Clip(a.GetProperty("description").GetString(), 1500),
                    Clip(a.GetProperty("alt").GetString(), 280),
                    ratio,
                    $"{prompt}. {PrintBlock}",
                    a.TryGetProperty("technique", out var tech) ? Clip(tech.GetString(), 120) : null);
            }).Take(brief.Count).ToList();

            if (ideas.Count == 0) throw new InvalidOperationException("Claude n'a proposé aucune œuvre.");
            _logger.LogInformation("Claude a imaginé {Count} œuvre(s) ({In} jetons lus, {Out} écrits).",
                ideas.Count, response.Usage.InputTokens, response.Usage.OutputTokens);
            return new ArtworkIdeas(ideas, response.Usage.InputTokens, response.Usage.OutputTokens);
        }

        /// <summary>Réécrit le prompt d'image d'une œuvre existante d'après sa fiche (même sujet, nouvelle peinture).</summary>
        public async Task<ImagePrompt> WriteImagePromptAsync(ImageBrief brief, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_options.AnthropicApiKey))
                throw new InvalidOperationException("Clé Anthropic absente (Ai:AnthropicApiKey).");

            var schema = new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement("object"),
                ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
                ["required"] = JsonSerializer.SerializeToElement(new[] { "prompt" }),
                ["properties"] = JsonSerializer.SerializeToElement(new
                {
                    prompt = new { type = "string", description = "Prompt d'image en anglais, blocs 1 à 5 du guide, sans le bloc impression." },
                }),
            };
            AnthropicClient client = new() { ApiKey = _options.AnthropicApiKey };
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = _options.ClaudeModel,
                MaxTokens = 4000,
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig { Effort = Effort.High, Format = new BetaJsonOutputFormat { Schema = schema } },
                System = SystemPrompt,
                Messages = [new BetaUserMessageParam { Content = ImageUserPrompt(brief) }],
            }, cancellationToken: ct);

            if (response.StopReason == "refusal")
                throw new InvalidOperationException("Claude a refusé cette demande : reformulez la description de l'œuvre.");
            var json = string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : string.Empty));
            using var doc = JsonDocument.Parse(json);
            var prompt = doc.RootElement.GetProperty("prompt").GetString()!.Trim().TrimEnd('.');
            return new ImagePrompt($"{prompt}. {PrintBlock}", response.Usage.InputTokens, response.Usage.OutputTokens);
        }

        private static string ImageUserPrompt(ImageBrief b)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Écris le prompt d'image (un seul) pour REPEINDRE une œuvre existante de la galerie. La fiche ci-dessous fait foi :");
            sb.AppendLine("l'image doit représenter fidèlement ce que disent le titre et les descriptions (sujet, lieu, moment, lumière, technique).");
            sb.AppendLine("Ne renvoie que le prompt (blocs 1 à 5), le bloc impression est ajouté automatiquement.");
            sb.AppendLine();
            sb.AppendLine($"Collection : « {b.Collection.Name} »" + (string.IsNullOrWhiteSpace(b.Collection.Description) ? "" : $" — {b.Collection.Description}"));
            if (b.Theme is { } t)
            {
                sb.AppendLine($"Thème : {t.Name}");
                if (!string.IsNullOrWhiteSpace(t.StylePrompt)) sb.AppendLine($"- Direction artistique : {t.StylePrompt.Trim()}");
                if (!string.IsNullOrWhiteSpace(t.Palette)) sb.AppendLine($"- Palette : {t.Palette.Trim()}");
                if (!string.IsNullOrWhiteSpace(t.Technique)) sb.AppendLine($"- Technique imitée : {t.Technique.Trim()}");
                if (!string.IsNullOrWhiteSpace(t.AvoidPrompt)) sb.AppendLine($"- À éviter : {t.AvoidPrompt.Trim()}");
            }
            sb.AppendLine();
            sb.AppendLine($"Titre : {b.Title}");
            if (!string.IsNullOrWhiteSpace(b.Description)) sb.AppendLine($"Description : {b.Description.Trim()}");
            if (!string.IsNullOrWhiteSpace(b.Alt)) sb.AppendLine($"Ce que montre l'image : {b.Alt.Trim()}");
            if (!string.IsNullOrWhiteSpace(b.Instructions)) sb.AppendLine($"Consigne d'origine de l'administrateur : {b.Instructions.Trim()}");
            if (!string.IsNullOrWhiteSpace(b.OriginalPrompt))
            {
                sb.AppendLine();
                sb.AppendLine("Prompt utilisé pour la version précédente (garde le style s'il convient, corrige ce qui ne correspond pas à la fiche) :");
                sb.AppendLine(b.OriginalPrompt.Replace(PrintBlock, string.Empty).Trim());
            }
            sb.AppendLine();
            sb.AppendLine($"Proportions imposées : {b.AspectRatio} (elles ne changent pas, les formats vendus en dépendent).");
            sb.AppendLine();
            sb.AppendLine("Règles de la galerie :");
            foreach (var rule in GenerationRules.Rules) sb.AppendLine($"- {rule}");
            return sb.ToString();
        }

        private static string Clip(string? value, int max)
        {
            var v = (value ?? string.Empty).Trim();
            return v.Length > max ? v[..max].TrimEnd() : v;
        }

        private static Dictionary<string, JsonElement> Schema()
        {
            var item = new
            {
                type = "object",
                additionalProperties = false,
                required = new[] { "title", "description", "alt", "technique", "aspect_ratio", "prompt" },
                properties = new
                {
                    title = new { type = "string", description = "Titre français, court et évocateur (2 à 5 mots)." },
                    description = new { type = "string", description = "2 à 4 phrases en français ; la première, autonome et de moins de 140 caractères, sert de cartel." },
                    alt = new { type = "string", description = "Description factuelle de l'image en français pour l'accessibilité (une phrase)." },
                    technique = new { type = "string", description = "Rendu pictural, en français, formulé comme un style et terminé par « · tirage d'art » (ex. « Style huile au couteau, rehauts dorés · tirage d'art »), 70 caractères au plus." },
                    aspect_ratio = new { type = "string", @enum = AllowedRatios },
                    prompt = new { type = "string", description = "Prompt d'image en anglais, blocs 1 à 5 du guide, sans le bloc impression." },
                },
            };
            return new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement("object"),
                ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
                ["required"] = JsonSerializer.SerializeToElement(new[] { "artworks" }),
                ["properties"] = JsonSerializer.SerializeToElement(new { artworks = new { type = "array", items = item } }),
            };
        }

        private const string SystemPrompt = """
            Tu es directeur artistique de Mimiarte, une galerie d'art contemporain en ligne qui vend des tirages d'art
            encadrés et des toiles imprimés à la demande. Tu imagines des œuvres originales et tu rédiges, pour chacune,
            le prompt qui servira à la peindre avec un modèle de génération d'images, ainsi que sa fiche en français.

            Règles d'impression (impératives, la vente en dépend) :
            - Proportions : uniquement 4:3, 3:4, 3:2, 2:3, 1:1, 5:4 ou 4:5. Choisis celle qui sert le mieux la composition ;
              privilégie 4:3, 3:2 et 1:1 (et leurs versions portrait), qui offrent le plus de formats à la vente.
            - L'image est la peinture seule, bord à bord : jamais de cadre, de mur, de pièce, de chevalet, de bordure ni de passe-partout.
            - Aucun texte : ni lettres, ni chiffres, ni signature, ni logo.
            - Aucun élément important dans les 6 % extérieurs de chaque bord.
            - Aucune personne réelle identifiable, aucun personnage, aucune marque, aucun nom d'artiste.
            - N'écris jamais « 4K », « 8K », « ultra HD » ou « high resolution » dans le prompt : la résolution est un paramètre.

            Structure du prompt (en anglais, une seule phrase longue ou quelques phrases, dans cet ordre) :
            1. le médium (technique picturale réelle) ; 2. le sujet, précis et concret ; 3. la composition (point de vue,
            lignes, place du sujet, respiration) ; 4. la lumière et l'ambiance ; 5. la matière et la palette (empâtements,
            coups de pinceau visibles, texture, rehauts éventuels, couleurs nommées). Ne rédige PAS le bloc de contraintes
            d'impression : il est ajouté automatiquement après ton prompt.

            Fiche (en français, ton élégant et sobre de galerie, sans superlatifs creux) :
            - titre : 2 à 5 mots, unique, jamais déjà utilisé dans la collection ;
            - description : 2 à 4 phrases ; la première se suffit à elle-même (moins de 140 caractères) ;
            - texte alternatif : ce que montre l'image, factuellement, en une phrase ;
            - technique : le rendu pictural, formulé comme un STYLE (« Style aquarelle », « Style huile au couteau, rehauts dorés »)
              et terminé par « · tirage d'art ». Jamais « peinture à l'huile » seul : l'œuvre est une création numérique imprimée,
              le client ne doit pas croire à une toile peinte à la main.

            Chaque œuvre d'une même demande doit être nettement différente des autres (sujet, cadrage, lumière),
            tout en restant fidèle au thème et à la collection.
            """;

        private static string UserPrompt(ArtworkBrief b)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Imagine {b.Count} œuvre(s) pour la collection « {b.Collection.Name} ».");
            if (!string.IsNullOrWhiteSpace(b.Collection.Description)) sb.AppendLine($"Esprit de la collection : {b.Collection.Description}");
            sb.AppendLine();
            void Line(string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) sb.AppendLine($"- {label} : {value.Trim()}"); }
            if (b.Theme is { } t)
            {
                sb.AppendLine($"Thème : {t.Name}");
                Line("Univers", t.Description);
                Line("Direction artistique", t.StylePrompt);
                Line("Palette", t.Palette);
                Line("Technique imitée", t.Technique);
                Line("À éviter", t.AvoidPrompt);
                Line("Consignes du thème", t.Directives);
            }
            else
            {
                sb.AppendLine("Pas de thème imposé : choisis toi-même des sujets, une technique picturale et une palette qui "
                    + "incarnent l'esprit de la collection, avec une direction artistique cohérente pour toute la série.");
            }
            sb.AppendLine();
            sb.AppendLine("Règles de la galerie, valables pour toutes les séries :");
            foreach (var rule in GenerationRules.Rules) sb.AppendLine($"- {rule}");
            if (b.ExistingTitles.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Titres déjà utilisés dans la collection (ne pas les reprendre, ne pas s'en approcher) :");
                sb.AppendLine(string.Join(" · ", b.ExistingTitles));
            }
            if (b.AspectRatio != null) { sb.AppendLine(); sb.AppendLine($"Proportions imposées pour toutes les œuvres : {b.AspectRatio}."); }
            if (!string.IsNullOrWhiteSpace(b.Instructions)) { sb.AppendLine(); sb.AppendLine($"Consigne de l'administrateur : {b.Instructions.Trim()}"); }
            return sb.ToString();
        }
    }
}
