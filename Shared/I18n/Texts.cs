using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace Mimiarte.I18n
{
    /// <summary>
    /// Textes du serveur dans les 7 langues du site (pages de connexion, e-mails aux clients, messages d'erreur).
    /// Même principe que le site : LE TEXTE FRANÇAIS EST LA CLÉ — Texts.T(langue, "Mot de passe oublié ?").
    /// Dictionnaires Shared/Locales/{langue}.json (ressources incorporées), communs à l'Api et au serveur de connexion.
    /// Traduction absente → le français (rien ne casse). Après tout ajout de texte : scripts/server-i18n-extract.js.
    /// </summary>
    public static class Texts
    {
        public const string Default = "fr";
        public static readonly string[] Languages = { "fr", "en", "de", "es", "it", "ar", "zh" };
        private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Dicts = new();

        /// <summary>« de-DE », « DE », « zh-Hans » → « de » / « zh » ; inconnu → français.</summary>
        public static string Normalize(string? lang)
        {
            var l = (lang ?? string.Empty).Trim().ToLowerInvariant();
            if (l.Length > 2) l = l[..2];
            return Languages.Contains(l) ? l : Default;
        }

        /// <summary>Première langue connue d'un en-tête Accept-Language ou d'une liste ui_locales (« de en »).</summary>
        public static string? FirstKnown(string? list)
        {
            foreach (var part in (list ?? string.Empty).Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var code = part.Split(';')[0].Trim().ToLowerInvariant();
                if (code.Length >= 2 && Languages.Contains(code[..2])) return code[..2];
            }
            return null;
        }

        public static bool IsRtl(string lang) => lang == "ar";

        /// <summary>Texte traduit ; {nom} remplacé par les valeurs données (« {count} œuvres », ("count", 3)).</summary>
        public static string T(string? lang, string key, params (string Name, object? Value)[] vars)
        {
            var l = Normalize(lang);
            var text = key;
            if (l != Default && Dict(l).TryGetValue(key, out var translated) && !string.IsNullOrEmpty(translated)) text = translated;
            foreach (var (name, value) in vars) text = text.Replace("{" + name + "}", value?.ToString() ?? string.Empty);
            return text;
        }

        /// <summary>
        /// Libellé composé du catalogue (« Tirage d’art encadré · Cadre noir ») traduit morceau par morceau ;
        /// un morceau inconnu reste en français.
        /// </summary>
        public static string Label(string? lang, string? label)
            => string.IsNullOrEmpty(label) || Normalize(lang) == Default ? label ?? string.Empty
                : string.Join(" · ", label.Split(" · ").Select(part => T(lang, part)));

        // Libellés du catalogue (Mimiarte/Pricing/MimiarteCatalog.cs) repris dans les commandes : listés ici pour que
        // l'outil d'extraction (tools/i18n-extract.js) les ajoute aux dictionnaires. À GARDER IDENTIQUES au catalogue.
        internal static readonly string[] CatalogLabels =
        {
            Tk("Tirage d’art encadré"), Tk("Toile"),
            Tk("Noir"), Tk("Chêne naturel"), Tk("Blanc"), Tk("Chêne foncé"),
            Tk("Passe-partout blanc"), Tk("Sans passe-partout"),
            Tk("Sans cadre"), Tk("Cadre flottant noir"), Tk("Cadre flottant chêne"), Tk("Cadre flottant blanc"), Tk("Cadre flottant chêne foncé"),
            Tk("Cadre noir"), Tk("Cadre chêne naturel"), Tk("Cadre blanc"), Tk("Cadre chêne foncé"),
        };
        private static string Tk(string text) => text;

        /// <summary>Le texte existe-t-il dans ce dictionnaire (traduction de messages venant d'ailleurs) ?</summary>
        public static bool TryTranslate(string? lang, string key, out string text)
        {
            text = key;
            var l = Normalize(lang);
            if (l == Default || !Dict(l).TryGetValue(key, out var t) || string.IsNullOrEmpty(t)) return false;
            text = t;
            return true;
        }

        private static IReadOnlyDictionary<string, string> Dict(string lang) => Dicts.GetOrAdd(lang, l =>
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Mimiarte.Locales.{l}.json");
            if (stream == null) return new Dictionary<string, string>();
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
        });
    }
}
