using System.Globalization;
using System.Text;

namespace Mimiarte.Domain.Social
{
    /// <summary>Une ligne d'import lue : contenu + état demandé (Idée ou Prévu), ou l'erreur exacte.</summary>
    public sealed record SocialCsvRow(int Line, SocialPostInput? Input, string? Status, string? Error);

    /// <summary>
    /// Import CSV du planning (Min's, 22/12/2026) : colonnes date, heure, réseau, type, titre, légende, hashtags,
    /// URL du média, référence de l'œuvre, étiquette, état (Idée/Prévu seulement). Séparateur « ; » ou « , »
    /// deviné sur l'en-tête ; guillemets doubles à la manière d'Excel.
    /// </summary>
    public static class SocialCsv
    {
        public const int MaxRows = 500;
        public const int MaxBytes = 1024 * 1024;

        private static readonly string[] Columns =
            { "date", "heure", "reseau", "type", "titre", "legende", "hashtags", "url du media", "reference de l'oeuvre", "etiquette", "etat" };

        public static string Normalize(string s)
        {
            var d = s.Trim().ToLowerInvariant().Replace('’', '\'').Replace("œ", "oe").Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        public static SocialPostKind? ParseKind(string? s) => Normalize(s ?? "") switch
        {
            "post" or "image" => SocialPostKind.Post,
            "reel" => SocialPostKind.Reel,
            "story" => SocialPostKind.Story,
            "carrousel" or "carousel" => SocialPostKind.Carousel,
            "video" => SocialPostKind.Video,
            "tweet" => SocialPostKind.Tweet,
            "short" => SocialPostKind.Short,
            _ => null,
        };

        public static string? ParseNetwork(string? s)
        {
            var n = Normalize(s ?? "");
            if (n == "") return SocialNetworks.Instagram;
            foreach (var net in SocialNetworks.All)
                if (n == net.Key || n == Normalize(net.Name) || n == Normalize(net.Short)) return net.Key;
            return n == "twitter" ? SocialNetworks.X : null;
        }

        public static IReadOnlyList<SocialCsvRow> Parse(string text)
        {
            var result = new List<SocialCsvRow>();
            if (string.IsNullOrWhiteSpace(text))
            {
                result.Add(new SocialCsvRow(0, null, null, "Fichier vide."));
                return result;
            }
            text = text.TrimStart('﻿');
            var firstLine = text.Split('\n')[0];
            var sep = firstLine.Count(c => c == ';') >= firstLine.Count(c => c == ',') ? ';' : ',';
            var records = ReadRecords(text, sep);
            if (records.Count == 0) { result.Add(new SocialCsvRow(0, null, null, "Fichier vide.")); return result; }

            var header = records[0].Fields.Select(Normalize).ToList();
            var idx = Columns.ToDictionary(c => c, c => header.IndexOf(c));
            var missing = Columns.Where(c => idx[c] < 0).ToList();
            if (missing.Count > 0)
            {
                result.Add(new SocialCsvRow(1, null, null, "Colonnes manquantes : " + string.Join(", ", missing) + "."));
                return result;
            }
            if (records.Count - 1 > MaxRows)
            {
                result.Add(new SocialCsvRow(0, null, null, $"{records.Count - 1} lignes : {MaxRows} au plus par import."));
                return result;
            }
            foreach (var r in records.Skip(1))
            {
                if (r.Fields.All(string.IsNullOrWhiteSpace)) continue;
                string Get(string c) => idx[c] < r.Fields.Count ? r.Fields[idx[c]].Trim() : "";
                result.Add(ParseRow(r.Line, Get));
            }
            return result;
        }

        private static SocialCsvRow ParseRow(int line, Func<string, string> get)
        {
            SocialCsvRow Bad(string m) => new(line, null, null, m);
            if (!TryDate(get("date"), out var day)) return Bad($"Date illisible « {get("date")} » (attendu AAAA-MM-JJ ou JJ/MM/AAAA).");
            var time = new TimeOnly(12, 0);
            if (get("heure") != "" && !TimeOnly.TryParseExact(get("heure").Replace('h', ':'), new[] { "H:mm", "HH:mm", "H:m" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                return Bad($"Heure illisible « {get("heure")} » (attendu HH:MM).");
            var net = ParseNetwork(get("reseau"));
            if (net is null) return Bad($"Réseau inconnu « {get("reseau")} ».");
            var kind = ParseKind(get("type"));
            if (kind is null) return Bad($"Type inconnu « {get("type")} » (Post, Reel, Carrousel, Story, Vidéo, Tweet, Short).");
            int? artwork = null;
            if (get("reference de l'oeuvre") != "")
            {
                if (!int.TryParse(get("reference de l'oeuvre"), NumberStyles.None, CultureInfo.InvariantCulture, out var a) || a <= 0)
                    return Bad($"Référence de l'œuvre « {get("reference de l'oeuvre")} » : numéro d'œuvre attendu.");
                artwork = a;
            }
            var status = get("etat") == "" ? SocialPostStatus.Draft : SocialPostStatus.Parse(get("etat"));
            if (status is not (SocialPostStatus.Draft or SocialPostStatus.PendingApproval))
                return Bad($"État « {get("etat")} » refusé à l'import : Idée ou Prévu seulement.");
            var media = get("url du media");
            var input = new SocialPostInput(kind.Value, day.ToDateTime(time), artwork,
                media == "" ? Array.Empty<string>() : media.Split(new[] { ' ', '|' }, StringSplitOptions.RemoveEmptyEntries),
                get("legende"), get("hashtags"), net, get("titre"), get("etiquette") == "" ? null : get("etiquette"));
            return new SocialCsvRow(line, input, status, null);
        }

        private static bool TryDate(string s, out DateOnly d) =>
            DateOnly.TryParseExact(s, new[] { "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

        private sealed record Record(int Line, List<string> Fields);

        private static List<Record> ReadRecords(string text, char sep)
        {
            var list = new List<Record>();
            var fields = new List<string>();
            var cur = new StringBuilder();
            bool quoted = false;
            int line = 1, start = 1;
            for (int i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cur.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else { if (c == '\n') line++; cur.Append(c); }
                    continue;
                }
                if (c == '"') quoted = true;
                else if (c == sep) { fields.Add(cur.ToString()); cur.Clear(); }
                else if (c == '\r') { }
                else if (c == '\n')
                {
                    fields.Add(cur.ToString()); cur.Clear();
                    list.Add(new Record(start, fields)); fields = new List<string>();
                    line++; start = line;
                }
                else cur.Append(c);
            }
            if (cur.Length > 0 || fields.Count > 0) { fields.Add(cur.ToString()); list.Add(new Record(start, fields)); }
            return list;
        }
    }
}
