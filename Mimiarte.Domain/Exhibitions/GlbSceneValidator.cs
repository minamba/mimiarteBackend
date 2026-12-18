using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mimiarte.Domain.Exhibitions
{
    /// <summary>Options de la validation d'une scène GLB (plafond en constante, défaut sûr).</summary>
    public sealed record GlbValidationOptions
    {
        /// <summary>Plafond dur : 10 Mo (conventions du GLB d'exposition v1).</summary>
        public const long DefaultMaxBytes = 10L * 1024 * 1024;

        public long MaxBytes { get; init; } = DefaultMaxBytes;
    }

    /// <summary>Résultat structuré : erreurs (refus, message exact) et avertissements (acceptée quand même).</summary>
    public sealed record GlbValidationResult(bool Ok, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings,
        string? Sha256, long Bytes, IReadOnlyList<string> Slots, bool HasNavFloor);

    /// <summary>
    /// Validation PURE d'une scène GLB envoyée par l'admin (aucun accès disque, aucune base) :
    /// type déclaré <c>model/gltf-binary</c> ET octets vérifiés (le nom du fichier ne compte pas) ; en-tête « glTF »
    /// version 2 ; longueur annoncée = longueur réelle ; chunk JSON lisible ; aucune <c>uri</c> externe (tout embarqué) ;
    /// extensions requises dans la liste de la fiche ; au moins un emplacement <c>ART_*</c> et un sol (<c>NAV_FLOOR</c>,
    /// à défaut <c>FLOOR_*</c> avec avertissement) ; taille ≤ plafond. Emplacements attendus par le JSON de l'exposition
    /// mais absents du GLB : avertissement.
    /// </summary>
    public static class GlbSceneValidator
    {
        public const string ContentType = "model/gltf-binary";

        /// <summary>Extensions requises acceptées (fiche « Conventions du GLB d'exposition » v1). Draco : non.</summary>
        public static readonly IReadOnlyList<string> AllowedRequiredExtensions = new[]
        {
            "EXT_meshopt_compression", "KHR_texture_basisu", "KHR_mesh_quantization",
            "KHR_texture_transform", "KHR_materials_emissive_strength",
        };

        private const uint Magic = 0x46546C67;      // « glTF »
        private const uint ChunkJson = 0x4E4F534A;  // « JSON »
        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public const string InvalidUtf8Message = "JSON du GLB : UTF-8 invalide.";
        public const string ConfigRootMessage = "Configuration de l'exposition : objet attendu à la racine.";

        public static GlbValidationResult Validate(byte[]? bytes, string? contentType, IEnumerable<string>? expectedSlots = null,
            GlbValidationOptions? options = null)
        {
            var max = (options ?? new GlbValidationOptions()).MaxBytes;
            var errors = new List<string>();
            var warnings = new List<string>();
            var slots = new List<string>();
            var hasNav = false;
            var length = bytes?.LongLength ?? 0;
            GlbValidationResult Done() => new(errors.Count == 0, errors, warnings,
                errors.Count == 0 ? Sha256Hex(bytes!) : null, length, slots, hasNav);

            var type = (contentType ?? string.Empty).Split(';')[0].Trim();
            if (!string.Equals(type, ContentType, StringComparison.OrdinalIgnoreCase))
                errors.Add($"Type « {(type.Length == 0 ? "(aucun)" : type)} » refusé : {ContentType} attendu.");
            if (bytes == null || bytes.Length == 0) { errors.Add("Fichier vide."); return Done(); }
            if (length > max) { errors.Add($"Scène de {length} octets : plafond {max} octets."); return Done(); }
            if (bytes.Length < 20) { errors.Add("Fichier trop court pour un GLB."); return Done(); }

            var span = bytes.AsSpan();
            if (BinaryPrimitives.ReadUInt32LittleEndian(span) != Magic) { errors.Add("En-tête « glTF » absent : ce n'est pas un GLB."); return Done(); }
            var version = BinaryPrimitives.ReadUInt32LittleEndian(span[4..]);
            if (version != 2) { errors.Add($"GLB version {version} : version 2 attendue."); return Done(); }
            var declared = BinaryPrimitives.ReadUInt32LittleEndian(span[8..]);
            if (declared != bytes.Length) { errors.Add($"Longueur annoncée {declared} ≠ longueur réelle {bytes.Length} (fichier tronqué ?)."); return Done(); }
            var jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(span[12..]);
            var jsonType = BinaryPrimitives.ReadUInt32LittleEndian(span[16..]);
            if (jsonType != ChunkJson || jsonLength == 0 || 20L + jsonLength > bytes.Length)
            {
                errors.Add("Premier bloc JSON absent ou hors du fichier.");
                return Done();
            }

            JsonDocument doc;
            // UTF-8 STRICT (2e contrôle d'Omar) : un octet invalide est refusé, jamais remplacé en silence par « � ».
            try { doc = JsonDocument.Parse(StrictUtf8.GetString(bytes, 20, (int)jsonLength)); }
            catch (DecoderFallbackException) { errors.Add(InvalidUtf8Message); return Done(); }
            catch (JsonException e) { errors.Add($"Bloc JSON illisible : {e.Message}"); return Done(); }

            using (doc)
            {
                // Filet : une lecture mal typée oubliée ne doit jamais devenir une 500 (Omar, 18/12) ; chaque lecture
                // vérifie d'abord son ValueKind (message exact ci-dessous), le filet ne sert qu'en dernier recours.
                try { InspectJson(doc.RootElement, expectedSlots, errors, warnings, slots, ref hasNav); }
                catch (InvalidOperationException e) { errors.Add($"Bloc JSON mal typé : {e.Message}"); }
            }
            return Done();
        }

        private static void InspectJson(JsonElement root, IEnumerable<string>? expectedSlots, List<string> errors,
            List<string> warnings, List<string> slots, ref bool hasNav)
        {
            if (root.ValueKind != JsonValueKind.Object) { errors.Add("Bloc JSON : objet attendu."); return; }

            if (!root.TryGetProperty("asset", out var asset)) errors.Add("asset absent : objet attendu.");
            else if (asset.ValueKind != JsonValueKind.Object) errors.Add("asset : objet attendu.");
            else if (!asset.TryGetProperty("version", out var av)) errors.Add("asset.version « (absente) » : 2.0 attendue.");
            else if (av.ValueKind != JsonValueKind.String) errors.Add("asset.version : texte attendu.");
            else if (av.GetString() != "2.0") errors.Add($"asset.version « {av.GetString()} » : 2.0 attendue.");

            foreach (var section in new[] { "buffers", "images" })
            {
                if (!root.TryGetProperty(section, out var list)) continue;
                if (list.ValueKind != JsonValueKind.Array) { errors.Add($"{section} : tableau attendu."); continue; }
                var i = 0;
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) errors.Add($"{section}[{i}] : objet attendu.");
                    else if (item.TryGetProperty("uri", out _))
                        errors.Add($"{section}[{i}] : uri externe interdite (tout doit être embarqué dans le GLB).");
                    i++;
                }
            }

            foreach (var key in new[] { "extensionsUsed", "extensionsRequired" })
            {
                if (!root.TryGetProperty(key, out var list)) continue;
                if (list.ValueKind != JsonValueKind.Array) { errors.Add($"{key} : tableau attendu."); continue; }
                var i = 0;
                foreach (var e in list.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.String) errors.Add($"{key}[{i}] : texte attendu.");
                    else if (key == "extensionsRequired" && !AllowedRequiredExtensions.Contains(e.GetString()!))
                        errors.Add($"Extension requise non prise en charge : {e.GetString()}.");
                    i++;
                }
            }

            var names = new List<string>();
            if (root.TryGetProperty("nodes", out var nodes))
            {
                if (nodes.ValueKind != JsonValueKind.Array) errors.Add("nodes : tableau attendu.");
                else
                    foreach (var n in nodes.EnumerateArray())
                        if (n.ValueKind == JsonValueKind.Object && n.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String)
                            names.Add(nm.GetString()!);
            }

            slots.AddRange(names.Where(n => n.StartsWith("ART_", StringComparison.Ordinal) && n.Length > 4).Distinct());
            hasNav = names.Contains("NAV_FLOOR");
            var floors = names.Any(n => n.StartsWith("FLOOR_", StringComparison.Ordinal));
            if (slots.Count == 0) errors.Add("Aucun emplacement ART_* dans la scène.");
            if (!hasNav && !floors) errors.Add("Aucun sol NAV_FLOOR (ni FLOOR_*) dans la scène.");
            else if (!hasNav) warnings.Add("NAV_FLOOR absent : le moteur marchera sur FLOOR_*.");
            if (!names.Any(n => n.StartsWith("COL_", StringComparison.Ordinal))) warnings.Add("COL_* absent : collisions sur WALL_*.");

            foreach (var expected in (expectedSlots ?? Enumerable.Empty<string>()).Select(SlotName).Distinct())
                if (!slots.Contains(expected)) warnings.Add($"Emplacement {expected} du JSON absent du GLB.");
        }

        /// <summary>Nom du nœud d'un emplacement : « ART_ » + id du JSON sans son préfixe « ART_ ».</summary>
        public static string SlotName(string id) => "ART_" + (id ?? string.Empty).Trim().Replace("ART_", string.Empty, StringComparison.Ordinal);

        /// <summary>
        /// Configuration de l'exposition inutilisable pour l'envoi d'une scène : racine JSON qui n'est pas un objet
        /// (« [] », nombre, texte) → <see cref="ConfigRootMessage"/> ; sinon null (absente ou illisible : aucun emplacement attendu).
        /// </summary>
        public static string? ConfigError(string? configJson)
        {
            if (string.IsNullOrWhiteSpace(configJson)) return null;
            try
            {
                using var doc = JsonDocument.Parse(configJson);
                return doc.RootElement.ValueKind == JsonValueKind.Object ? null : ConfigRootMessage;
            }
            catch (JsonException) { return null; }
        }

        /// <summary>Identifiants artworks[].id du JSON de l'exposition (pour les avertissements). Jamais d'exception.</summary>
        public static IReadOnlyList<string> ExpectedSlots(string? configJson)
        {
            if (string.IsNullOrWhiteSpace(configJson)) return Array.Empty<string>();
            try
            {
                using var doc = JsonDocument.Parse(configJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return Array.Empty<string>();   // « [] » : pas d'exception
                if (!doc.RootElement.TryGetProperty("artworks", out var arts) || arts.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
                return arts.EnumerateArray()
                    .Where(a => a.ValueKind == JsonValueKind.Object && a.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                    .Select(a => a.GetProperty("id").GetString()!).ToList();
            }
            catch (JsonException) { return Array.Empty<string>(); }
        }

        public static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        /// <summary>Nom du fichier stocké : le contenu fait le nom (même contenu = même fichier, aucun doublon).</summary>
        public static string FileName(string sha256) => $"scene-{sha256[..12]}.glb";
    }
}
