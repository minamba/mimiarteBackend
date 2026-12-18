using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Exhibitions
{
    /// <summary>
    /// Ce que le VISITEUR voit d'une exposition (fonction pure, sans état) : le JSON de configuration et les réglages
    /// fusionnés, débarrassés des données internes de l'équipe. L'admin, lui, garde le JSON complet et la version réelle.
    /// <list type="bullet">
    /// <item>clés de commentaire retirées à toute profondeur : <c>note</c>, <c>notes</c>, <c>…Note</c>, <c>toConfirm</c>,
    /// <c>internalRef</c>, et les sections de suivi interne <c>visualReferences</c>, <c>validationCriteria</c> ;</item>
    /// <item>tout texte qui renvoie à un document interne (« .md », « voir … »), nomme un agent ou Min's, ou dit
    /// « à valider » : la propriété est retirée (dans un tableau, l'élément est retiré) ;</item>
    /// <item><c>version</c> remplacée par la constante neutre <see cref="PublicConfigVersion"/>.</item>
    /// </list>
    /// Aucune clé lue par le moteur n'est touchée (géométrie, matériaux, lumières, caméras, adminParameters…).
    /// </summary>
    public static class ExhibitionPublicFilter
    {
        /// <summary>Version publique, neutre (la version réelle reste dans ConfigVersion, côté admin).</summary>
        public const string PublicConfigVersion = "1.0.0";

        /// <summary>Clés de commentaire ou de suivi interne (comparaison insensible à la casse).</summary>
        public static readonly IReadOnlySet<string> InternalKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "note", "notes", "comment", "comments", "todo", "toConfirm", "internalRef", "visualReferences", "validationCriteria",
        };

        /// <summary>Prénoms de l'équipe (agents) : jamais dans une réponse publique.</summary>
        public static readonly IReadOnlyList<string> TeamNames = new[]
        {
            "Zakariya", "Ismail", "Bilal", "Issa", "Riles", "Eddy", "Steven", "Souleymane", "Slimane", "Karim",
            "Minamba", "Mins", "Minsu", "Adam", "Omar",
        };

        private static readonly Regex InternalText = new(
            @"\.md\b" +                                   // renvoi à un document de l'équipe
            @"|\bvoir\b" +                                // « voir 03-transmission… », « voir placementRules »
            @"|\bmin['’]s\b" +                            // le fondateur
            @"|\bvalider\b" +                             // « a valider », « à valider »
            @"|\b(?:" + string.Join("|", TeamNames.Select(Regex.Escape)) + @")\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Clé de commentaire interne ? (<c>note</c>, <c>notes</c>, <c>northNote</c>, <c>toConfirm</c>…)</summary>
        public static bool IsInternalKey(string key)
            => InternalKeys.Contains(key)
               || key.EndsWith("Note", StringComparison.Ordinal) || key.EndsWith("Notes", StringComparison.Ordinal);

        /// <summary>Texte interne ? (renvoi .md, « voir », nom d'agent, « Min's », « à valider »)</summary>
        public static bool IsInternalText(string? text) => text != null && InternalText.IsMatch(text);

        /// <summary>
        /// Configuration publique : copie filtrée (l'original n'est jamais modifié) ; « version » = <see cref="PublicConfigVersion"/>.
        /// </summary>
        public static JsonNode? PublicConfig(JsonNode? config)
        {
            // Version remplacée AVANT le filtre (sinon « … a valider par Min's » serait retirée), sur une copie, à sa place.
            if (config is JsonObject source && source.ContainsKey("version"))
            {
                var copy = source.DeepClone().AsObject();
                copy["version"] = PublicConfigVersion;
                return Clean(copy);
            }
            return Clean(config);
        }

        /// <summary>Copie profonde filtrée d'un nœud JSON (null si le nœud lui-même est un texte interne).</summary>
        public static JsonNode? Clean(JsonNode? node)
        {
            switch (node)
            {
                case null:
                    return null;
                case JsonObject obj:
                {
                    var result = new JsonObject();
                    foreach (var (key, value) in obj)
                    {
                        if (IsInternalKey(key) || IsInternalValue(value)) continue;
                        result[key] = Clean(value);
                    }
                    return result;
                }
                case JsonArray array:
                {
                    var result = new JsonArray();
                    foreach (var item in array)
                        if (!IsInternalValue(item)) result.Add(Clean(item));
                    return result;
                }
                default:
                    return IsInternalValue(node) ? null : node.DeepClone();
            }
        }

        /// <summary>Réglages fusionnés publics (mêmes règles ; toujours un objet).</summary>
        public static JsonObject PublicSettings(JsonObject settings) => Clean(settings) as JsonObject ?? new JsonObject();

        private static bool IsInternalValue(JsonNode? node)
            => node is JsonValue v && v.TryGetValue<string>(out var s) && IsInternalText(s);
    }
}
