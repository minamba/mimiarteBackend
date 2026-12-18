using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mimiarte.Domain.Exhibitions
{
    public enum ExhibitionParameterKind
    {
        /// <summary>Liste fermée de valeurs (clés de <c>presets</c> ou valeurs de <c>allowed</c>).</summary>
        ClosedList,
        /// <summary>Identifiant d'une œuvre PUBLIÉE de la collection, ou vide (première œuvre du catalogue).</summary>
        Artwork,
        /// <summary>Paramètre sans liste relevée (ex. <c>frame</c> « à relever ») : aucune valeur acceptée, rien d'inventé.</summary>
        Unavailable,
    }

    /// <summary>Un réglage admin lu dans <c>defaultExhibition.adminParameters</c> du JSON de l'exposition.</summary>
    public sealed record ExhibitionParameter(
        string Key, string? Label, ExhibitionParameterKind Kind, IReadOnlyList<JsonNode> Allowed, JsonNode? Default);

    /// <summary>
    /// Réglages d'exposition : listes fermées lues dans le JSON (jamais en dur), validation, fusion.
    /// Fusion : valeurs par défaut du JSON ← réglages de l'exposition ← réglages de la collection (le plus précis gagne).
    /// </summary>
    public static class ExhibitionSettings
    {
        public const int MaxSettingsLength = 4000;

        /// <summary>Lit les paramètres admin du JSON (vide si le JSON n'en a pas).</summary>
        public static IReadOnlyList<ExhibitionParameter> ReadParameters(string? configJson)
        {
            var result = new List<ExhibitionParameter>();
            JsonNode? root;
            try { root = string.IsNullOrWhiteSpace(configJson) ? null : JsonNode.Parse(configJson); }
            catch (JsonException) { return result; }

            if (root?["defaultExhibition"]?["adminParameters"] is not JsonObject parameters) return result;

            foreach (var (key, node) in parameters)
            {
                if (node is not JsonObject p) continue;
                var label = p["label"] is JsonValue l && l.TryGetValue<string>(out var s) ? s : null;

                if (key == "featuredArtwork")
                {
                    result.Add(new(key, label, ExhibitionParameterKind.Artwork, Array.Empty<JsonNode>(), null));
                    continue;
                }

                var allowed = new List<JsonNode>();
                if (p["presets"] is JsonObject presets)
                    allowed.AddRange(presets.Select(kv => (JsonNode)JsonValue.Create(kv.Key)!));
                else if (p["allowed"] is JsonArray list)
                    allowed.AddRange(list.Where(v => v is JsonValue && ValueKey(v) != null).Select(v => v!.DeepClone()));

                if (allowed.Count == 0)
                {
                    result.Add(new(key, label, ExhibitionParameterKind.Unavailable, Array.Empty<JsonNode>(), null));
                    continue;
                }

                // Valeur par défaut : seulement si elle figure dans la liste (sinon rien d'inventé : null).
                var def = p["default"] is { } d && allowed.Any(a => ValueKey(a) == ValueKey(d)) ? d.DeepClone() : null;
                result.Add(new(key, label, ExhibitionParameterKind.ClosedList, allowed, def));
            }
            return result;
        }

        /// <summary>
        /// Valide des réglages (objet JSON). Retourne le message d'erreur, ou null si tout est conforme.
        /// <paramref name="publishedArtworkIds"/> : œuvres publiées de la collection (null : aucune œuvre signature permise).
        /// Une valeur null ou "" efface le réglage (retour à la valeur par défaut).
        /// </summary>
        public static string? Validate(string? settingsJson, IReadOnlyList<ExhibitionParameter> parameters,
            IReadOnlyCollection<int>? publishedArtworkIds, out JsonObject normalized)
        {
            normalized = new JsonObject();
            if (string.IsNullOrWhiteSpace(settingsJson)) return null;
            if (settingsJson.Length > MaxSettingsLength) return $"Réglages trop longs ({MaxSettingsLength} caractères au plus).";

            JsonNode? root;
            try { root = JsonNode.Parse(settingsJson); }
            catch (JsonException) { return "Réglages illisibles : JSON invalide."; }
            if (root is not JsonObject obj) return "Les réglages doivent être un objet JSON.";

            var byKey = parameters.ToDictionary(p => p.Key, StringComparer.Ordinal);
            foreach (var (key, value) in obj)
            {
                if (!byKey.TryGetValue(key, out var p))
                    return $"Réglage inconnu « {key} ». Réglages possibles : {string.Join(", ", byKey.Keys)}.";
                if (value == null || (value is JsonValue v && v.TryGetValue<string>(out var str) && str.Length == 0))
                    continue;   // effacé : valeur par défaut

                switch (p.Kind)
                {
                    case ExhibitionParameterKind.Unavailable:
                        return $"Le réglage « {key} » n'a pas encore de liste de valeurs relevée : il ne peut pas être choisi.";
                    case ExhibitionParameterKind.Artwork:
                        if (!TryArtworkId(value, out var artworkId))
                            return "L'œuvre signature doit être l'identifiant d'une œuvre.";
                        if (publishedArtworkIds == null || !publishedArtworkIds.Contains(artworkId))
                            return $"L'œuvre {artworkId} n'est pas une œuvre publiée de cette collection.";
                        normalized[key] = artworkId;
                        break;
                    default:
                        var k = ValueKey(value);
                        if (k == null || !p.Allowed.Any(a => ValueKey(a) == k))
                            return $"Valeur refusée pour « {key} ». Valeurs possibles : {string.Join(", ", p.Allowed.Select(a => a.ToJsonString()))}.";
                        normalized[key] = p.Allowed.First(a => ValueKey(a) == k).DeepClone();
                        break;
                }
            }
            return null;
        }

        /// <summary>Réglages fusionnés : chaque paramètre du JSON, avec sa valeur par défaut, puis chaque couche dans l'ordre.</summary>
        public static JsonObject Merge(IReadOnlyList<ExhibitionParameter> parameters, params JsonObject?[] layers)
        {
            var merged = new JsonObject();
            foreach (var p in parameters) merged[p.Key] = p.Default?.DeepClone();
            foreach (var layer in layers)
            {
                if (layer == null) continue;
                foreach (var (key, value) in layer)
                    if (value != null && merged.ContainsKey(key)) merged[key] = value.DeepClone();
            }
            return merged;
        }

        /// <summary>Lit un objet de réglages DÉJÀ enregistré (donc validé) ; illisible = aucun réglage.</summary>
        public static JsonObject? ParseStored(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonNode.Parse(json) as JsonObject; }
            catch (JsonException) { return null; }
        }

        // Clé de comparaison : les nombres par leur valeur (3500 = 3500.0), les textes tels quels.
        internal static string? ValueKey(JsonNode? node)
        {
            if (node is not JsonValue) return null;
            using var doc = JsonDocument.Parse(node.ToJsonString());   // marche aussi pour JsonValue.Create(...)
            var el = doc.RootElement;
            return el.ValueKind switch
            {
                // 3500 / 1.000…m retire les zéros après la virgule sans toucher à la partie entière (3500.0 → 3500).
                JsonValueKind.Number when el.TryGetDecimal(out var d) =>
                    "n:" + (d / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture),
                JsonValueKind.String => "s:" + el.GetString(),
                _ => null,
            };
        }

        private static bool TryArtworkId(JsonNode value, out int id)
        {
            id = 0;
            if (value is not JsonValue) return false;
            using var doc = JsonDocument.Parse(value.ToJsonString());
            return doc.RootElement.ValueKind == JsonValueKind.Number && doc.RootElement.TryGetInt32(out id) && id > 0;
        }
    }
}
