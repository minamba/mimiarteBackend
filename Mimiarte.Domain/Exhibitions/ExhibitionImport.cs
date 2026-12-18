using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace Mimiarte.Domain.Exhibitions
{
    /// <summary>Contenu utile d'un JSON d'exposition accepté à l'import.</summary>
    public sealed record ExhibitionImportData(
        string Code, string Slug, string TitleJson, string ConfigJson, string ConfigVersion, bool IsDefault, int? SiteCollectionId);

    /// <summary>
    /// Lecture et validation du JSON d'exposition (celui de Zakariya) : JSON valide, objet, ≤ 1 Mo,
    /// <c>exhibitionId</c> présent, <c>coordinateSystem.unit = "m"</c>. <c>collectionId.siteCollectionId</c> est repris
    /// seulement s'il est renseigné (jamais d'identifiant inventé) ; <c>isDefault</c> est repris du JSON.
    /// </summary>
    public static class ExhibitionImport
    {
        public const int MaxBytes = 1024 * 1024;
        public const int MaxCodeLength = 60;
        public const int MaxVersionLength = 200;
        /// <summary>
        /// Écriture en base (TitleJson) : lettres accentuées en clair, UTF-8 (« L'Hémicycle », octets C3 A9), au lieu de
        /// « é » ; seuls les caractères sensibles en HTML (&lt; &gt; &amp; ' ") restent échappés.
        /// </summary>
        public static readonly JsonSerializerOptions StorageJson = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

        private static readonly Regex CodePattern = new("^[A-Za-z0-9][A-Za-z0-9_-]*$", RegexOptions.Compiled);

        /// <summary>Retourne le message d'erreur (null si le JSON est accepté) et les données lues.</summary>
        public static string? Parse(string? json, out ExhibitionImportData? data)
        {
            data = null;
            if (string.IsNullOrWhiteSpace(json)) return "Corps vide : envoyez le JSON de l'exposition.";
            if (Encoding.UTF8.GetByteCount(json) > MaxBytes) return "JSON trop lourd (1 Mo au plus).";

            JsonNode? root;
            try { root = JsonNode.Parse(json); }
            catch (JsonException ex) { return $"JSON invalide : {ex.Message}"; }
            if (root is not JsonObject obj) return "Le JSON de l'exposition doit être un objet.";

            var code = Text(obj["exhibitionId"])?.Trim();
            if (string.IsNullOrEmpty(code)) return "« exhibitionId » manquant.";
            if (code.Length > MaxCodeLength || !CodePattern.IsMatch(code))
                return $"« exhibitionId » invalide : lettres, chiffres, « - » ou « _ », {MaxCodeLength} caractères au plus.";

            if (Text(obj["coordinateSystem"]?["unit"]) != "m")
                return "« coordinateSystem.unit » doit valoir « m » (mètres).";

            var version = Text(obj["version"])?.Trim() ?? string.Empty;
            if (version.Length > MaxVersionLength) return $"« version » trop longue ({MaxVersionLength} caractères au plus).";

            var isDefault = obj["isDefault"] is JsonValue d && d.TryGetValue<bool>(out var b) && b;

            int? siteCollectionId = null;
            var site = obj["collectionId"]?["siteCollectionId"];
            if (site != null)
            {
                if (site is not JsonValue sv || !sv.TryGetValue<int>(out var id) || id <= 0)
                    return "« collectionId.siteCollectionId » doit être un identifiant de collection du site, ou null.";
                siteCollectionId = id;
            }
            if (isDefault && siteCollectionId != null)
                return "Une exposition par défaut (isDefault) ne se rattache à aucune collection : « siteCollectionId » doit être null.";

            data = new ExhibitionImportData(code, code.ToLowerInvariant(), TitleOf(obj["title"], code),
                json, version, isDefault, siteCollectionId);
            return null;
        }

        private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        // Titre : objet par langue repris tel quel (textes seulement) ; texte simple = français ; absent = code.
        private static string TitleOf(JsonNode? node, string code)
        {
            var title = new JsonObject();
            if (node is JsonObject langs)
            {
                foreach (var (lang, value) in langs)
                    if (Text(value) is { Length: > 0 } t) title[lang] = t;
            }
            else if (Text(node) is { Length: > 0 } plain)
            {
                title["fr"] = plain;
            }
            if (title.Count == 0) title["fr"] = code;
            return title.ToJsonString(StorageJson);
        }
    }
}
