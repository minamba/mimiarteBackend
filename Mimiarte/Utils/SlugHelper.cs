using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimiarte.Api.Utils
{
    public static class SlugHelper
    {
        /// <summary>« Forêt brumeuse & Lumière » → « foret-brumeuse-lumiere »</summary>
        public static string ToSlug(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            var normalized = value.Trim().ToLowerInvariant()
                .Replace("œ", "oe").Replace("æ", "ae")
                .Normalize(NormalizationForm.FormD);

            var sb = new StringBuilder();
            foreach (var c in normalized)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);

            var slug = Regex.Replace(sb.ToString(), "[^a-z0-9]+", "-").Trim('-');
            return slug.Length > 120 ? slug[..120].Trim('-') : slug;
        }
    }
}
