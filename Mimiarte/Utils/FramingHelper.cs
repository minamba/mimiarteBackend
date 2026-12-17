using System.Text.Json;
using Mimiarte.Api.ViewModels;

namespace Mimiarte.Api.Utils
{
    /// <summary>Lecture, validation et sérialisation du cadrage (stocké en JSON en base).</summary>
    public static class FramingHelper
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        /// <summary>Borne les valeurs : position 0–100 %, zoom 1–4. Null ⇒ cadrage par défaut (centré, sans zoom).</summary>
        public static FramingViewModel Normalize(FramingViewModel? framing) => new()
        {
            Desktop = Clamp(framing?.Desktop),
            Mobile = Clamp(framing?.Mobile),
        };

        public static string Serialize(FramingViewModel? framing) => JsonSerializer.Serialize(Normalize(framing), Json);

        /// <summary>Lit le JSON stocké ; une valeur absente ou illisible donne le cadrage par défaut.</summary>
        public static FramingViewModel Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return Normalize(null);
            try
            {
                return Normalize(JsonSerializer.Deserialize<FramingViewModel>(json, Json));
            }
            catch (JsonException)
            {
                return Normalize(null);
            }
        }

        /// <summary>Cadrage envoyé en champ texte (formulaire multipart) ; invalide ⇒ null.</summary>
        public static FramingViewModel? TryParseRequest(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonSerializer.Deserialize<FramingViewModel>(json, Json); }
            catch (JsonException) { return null; }
        }

        private static FrameViewModel Clamp(FrameViewModel? f) => new()
        {
            X = Math.Round(Math.Clamp(Finite(f?.X, 50), 0, 100), 2),
            Y = Math.Round(Math.Clamp(Finite(f?.Y, 50), 0, 100), 2),
            Zoom = Math.Round(Math.Clamp(Finite(f?.Zoom, 1), 1, 4), 3),
        };

        private static double Finite(double? value, double fallback) =>
            value.HasValue && double.IsFinite(value.Value) ? value.Value : fallback;
    }
}
