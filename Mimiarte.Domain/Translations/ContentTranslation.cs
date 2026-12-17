using System.Security.Cryptography;
using System.Text;

namespace Mimiarte.Domain.Translations
{
    /// <summary>
    /// Traductions des contenus saisis en français (œuvres, collections), une ligne par contenu, langue et champ.
    /// Choix de l'utilisateur (2026-12-16) : site en fr, en, de, es, it, ar, zh ; traduction AUTOMATIQUE à chaque
    /// enregistrement (titre compris), corrigeable à la main dans l'admin.
    /// </summary>
    public class ContentTranslation
    {
        public int Id { get; set; }
        public string Kind { get; set; } = string.Empty;      // ContentKinds
        public int EntityId { get; set; }
        public string Lang { get; set; } = string.Empty;      // en, de, es, it, ar, zh
        public string Field { get; set; } = string.Empty;     // TranslatedFields
        public string Value { get; set; } = string.Empty;
        /// <summary>Corrigée à la main dans l'admin : gardée tant que le texte français ne change pas.</summary>
        public bool IsManual { get; set; }
        /// <summary>Empreinte du texte français traduit : s'il change, la traduction est refaite.</summary>
        public string SourceHash { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
    }

    public static class ContentKinds
    {
        public const string Artwork = "artwork";
        public const string Collection = "collection";
        public static bool IsValid(string? k) => k is Artwork or Collection;
    }

    public static class TranslatedFields
    {
        public const string Title = "title";
        public const string Name = "name";
        public const string Description = "description";
        public const string Alt = "alt";
        public const string Technique = "technique";
    }

    public static class SiteLanguages
    {
        public const string Source = "fr";
        /// <summary>Langues cibles (le français est la langue source).</summary>
        public static readonly string[] Targets = { "en", "de", "es", "it", "ar", "zh" };
        public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
        {
            ["fr"] = "français", ["en"] = "anglais (britannique)", ["de"] = "allemand", ["es"] = "espagnol",
            ["it"] = "italien", ["ar"] = "arabe (standard moderne)", ["zh"] = "chinois simplifié",
        };

        /// <summary>« de-DE,de;q=0.9 » ou « zh-Hans » → « de » / « zh » ; inconnu → « fr ».</summary>
        public static string FromHeader(string? acceptLanguage)
        {
            var first = (acceptLanguage ?? string.Empty).Split(',').FirstOrDefault()?.Split(';')[0].Trim().ToLowerInvariant() ?? string.Empty;
            var code = first.Length >= 2 ? first[..2] : first;
            return Targets.Contains(code) ? code : Source;
        }

        /// <summary>Code de langue du site, sinon le français.</summary>
        public static string Normalize(string? lang)
        {
            var l = (lang ?? string.Empty).Trim().ToLowerInvariant();
            return l == Source || Targets.Contains(l) ? l : Source;
        }

        public static string Hash(string? text)
            => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((text ?? string.Empty).Trim()))).ToLowerInvariant()[..32];
    }

    /// <summary>Un contenu à traduire : ses champs français.</summary>
    public sealed record TranslationSource(string Kind, int EntityId, IReadOnlyDictionary<string, string> Fields);

    public interface IContentTranslationRepository
    {
        /// <summary>Traductions d'une langue pour plusieurs contenus : (id, champ) → texte.</summary>
        Task<IReadOnlyDictionary<(int EntityId, string Field), string>> GetAsync(string kind, IEnumerable<int> ids, string lang, CancellationToken ct = default);
        Task<IReadOnlyList<ContentTranslation>> GetAllAsync(string kind, int entityId, CancellationToken ct = default);
        /// <summary>Enregistre (ajoute ou remplace) des traductions.</summary>
        Task SaveAsync(IEnumerable<ContentTranslation> items, CancellationToken ct = default);
        Task DeleteAsync(string kind, int entityId, CancellationToken ct = default);
    }
}
