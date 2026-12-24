using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Orders
{
    /// <summary>Un fichier de port Printumo téléchargé (un support, encadré ou non).</summary>
    public record PrintumoShippingFile(string Support, bool Framed, string Csv);

    /// <summary>Résultat de la lecture des grilles : coûts par pays et palier, ou erreur claire (rien ne doit être modifié).</summary>
    public record PrintumoShippingParse(IReadOnlyList<ShippingCost> Costs, string? Error, IReadOnlyList<string> IgnoredDestinations)
    {
        /// <summary>Remarques pour l'aperçu (taille vendue absente de la grille et coût repris d'une taille plus grande…).</summary>
        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// Lecture des grilles CSV publiques de port Printumo (https://printumo.com/shipping/download?currency=EUR&amp;framed=…&amp;id=…&amp;market=…),
    /// relevées le 23/12/2026 : « Aspect ratio,Size,Destination,Area,First item (EUR),Each additional item (EUR),Note », montants
    /// « €8.00 » HT. Une destination peut avoir plusieurs zones (Canada, Australie) : on garde la plus chère. « European Union »
    /// vaut pour chaque pays de l'UE. Format inattendu = erreur, aucun coût renvoyé.
    /// </summary>
    public static class PrintumoShippingCsv
    {
        public const string ExpectedHeader = "Aspect ratio,Size,Destination,Area,First item (EUR),Each additional item (EUR),Note";

        /// <summary>
        /// Pays du groupe « European Union » de Printumo : 26 pays, SANS Malte. Relevé le 24/12/2026 sur la page publique
        /// https://printumo.com/shipping (JSON data-shipping-rates-shipping-data-value, toile : group_name « European Union »,
        /// countries = 26 codes, MT absent ; papier : « Malta » est une destination à part). Avant ce lot, le groupe était
        /// développé en 27 pays : Malte aurait reçu un tarif de toile que Printumo ne propose pas (B013).
        /// </summary>
        public static readonly IReadOnlyList<string> EuropeanUnion = new[]
        {
            "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IE", "IT", "LT", "LU", "LV",
            "NL", "PL", "PT", "RO", "SE", "SI", "SK",
        };

        private static readonly Dictionary<string, string> Countries = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Andorra"] = "AD", ["Australia"] = "AU", ["Austria"] = "AT", ["Bahrain"] = "BH", ["Belgium"] = "BE", ["Bulgaria"] = "BG",
            ["Canada"] = "CA", ["Croatia"] = "HR", ["Cyprus"] = "CY", ["Czech Republic"] = "CZ", ["Czechia"] = "CZ", ["Denmark"] = "DK",
            ["Estonia"] = "EE", ["Finland"] = "FI", ["France"] = "FR", ["Germany"] = "DE", ["Gibraltar"] = "GI", ["Greece"] = "GR",
            ["Hong Kong"] = "HK", ["Hungary"] = "HU", ["Iceland"] = "IS", ["Ireland"] = "IE", ["Isle Of Man"] = "IM", ["Israel"] = "IL",
            ["Italy"] = "IT", ["Kuwait"] = "KW", ["Latvia"] = "LV", ["Liechtenstein"] = "LI", ["Lithuania"] = "LT", ["Luxembourg"] = "LU",
            ["Malaysia"] = "MY", ["Malta"] = "MT", ["Monaco"] = "MC", ["Montenegro"] = "ME", ["Netherlands"] = "NL", ["New Zealand"] = "NZ",
            ["Norway"] = "NO", ["Oman"] = "OM", ["Poland"] = "PL", ["Portugal"] = "PT", ["Qatar"] = "QA", ["Romania"] = "RO",
            ["San Marino"] = "SM", ["Saudi Arabia"] = "SA", ["Singapore"] = "SG", ["Slovakia"] = "SK", ["Slovenia"] = "SI",
            ["South Korea"] = "KR", ["Spain"] = "ES", ["Sweden"] = "SE", ["Switzerland"] = "CH", ["Thailand"] = "TH", ["Turkey"] = "TR",
            ["United Arab Emirates"] = "AE", ["United Kingdom"] = "GB", ["United States"] = "US",
        };

        private static readonly Regex Money = new(@"^\D*?(\d+(?:\.\d{1,2})?)$", RegexOptions.Compiled);

        /// <summary>
        /// Lit les fichiers et donne UN coût par pays et par taille vendue (clé <see cref="ShippingTiers.Key"/>), toile nue,
        /// toile encadrée, papier roulé et papier encadré séparément : c'est exactement le tarif de Printumo, y compris ses
        /// paliers propres aux États-Unis et au Canada. Une destination à plusieurs zones (Canada, Australie) : la plus chère
        /// (l'adresse exacte n'est pas connue au panier ; on ne vend jamais sous le coût). Deux formes de même taille : la plus chère.
        /// <paramref name="allowedCountries"/> : pays que le site sait livrer ; les autres destinations sont ignorées et listées.
        /// <paramref name="soldSizes"/> (facultatif) : tailles vendues par support (« 70x50 ») ; les autres tailles sont ignorées.
        /// Une taille vendue absente d'une grille reste SANS tarif : aucun coût n'est inventé (décision de Min's du 23/12/2026
        /// 16:54, cas du A6 papier) ; elle est signalée dans <see cref="PrintumoShippingParse.Notes"/>. Au panier, elle est
        /// non livrable hors UE et offerte dans l'UE et à Monaco (<see cref="ShippingRateQuote.Quote"/>).
        /// </summary>
        public static PrintumoShippingParse Parse(IReadOnlyList<PrintumoShippingFile> files, IReadOnlyCollection<string> allowedCountries,
            IReadOnlyDictionary<string, IReadOnlySet<string>>? soldSizes = null)
        {
            var allowed = new HashSet<string>(allowedCountries.Select(c => c.ToUpperInvariant()));
            var best = new Dictionary<(string, string), (int First, int Add)>();
            var ignored = new SortedSet<string>(StringComparer.Ordinal);
            var notes = new List<string>();
            if (files.Count == 0) return Fail("Aucune grille téléchargée.");

            foreach (var file in files)
            {
                var text = (file.Csv ?? string.Empty).TrimStart('\uFEFF');
                var rows = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList();
                if (rows.Count < 2) return Fail($"Grille {file.Support}{(file.Framed ? " encadrée" : "")} vide.");
                if (!string.Equals(rows[0].Trim(), ExpectedHeader, StringComparison.Ordinal))
                    return Fail($"Format inattendu de la grille {file.Support}{(file.Framed ? " encadrée" : "")} : en-tête « {Short(rows[0])} ».");
                HashSet<string>? sizes = null;
                if (soldSizes != null && soldSizes.TryGetValue(file.Support, out var s)) sizes = new HashSet<string>(s.Select(ShippingTiers.SizeCode));
                // Coûts de TOUTES les tailles de la grille, par pays (pour reprendre une taille vendue absente).
                var all = new Dictionary<(string Country, string Size), (int First, int Add)>();

                for (var i = 1; i < rows.Count; i++)
                {
                    var cells = SplitCsv(rows[i]);
                    if (cells.Count != 7) return Fail($"Format inattendu (ligne {i + 1} de la grille {file.Support} : {cells.Count} colonnes au lieu de 7).");
                    var longest = ShippingTiers.LongestCm(cells[1]);
                    if (longest == null) return Fail($"Format inattendu (ligne {i + 1} : taille « {Short(cells[1])} » illisible).");
                    if (!TryCents(cells[4], out var first) || !TryCents(cells[5], out var add))
                        return Fail($"Format inattendu (ligne {i + 1} : montant « {Short(cells[4])} » / « {Short(cells[5])} » illisible).");

                    var destination = cells[2].Trim();
                    IEnumerable<string> codes;
                    if (string.Equals(destination, "European Union", StringComparison.OrdinalIgnoreCase)) codes = EuropeanUnion;
                    else if (Countries.TryGetValue(destination, out var code)) codes = new[] { code };
                    else { ignored.Add(destination); continue; }

                    var size = ShippingTiers.SizeCode(cells[1]);
                    var expanded = codes.Count() > 1;   // « European Union » : les pays de l'UE non livrés par le site ne sont pas listés
                    foreach (var cc in codes)
                    {
                        if (!allowed.Contains(cc)) { if (!expanded) ignored.Add(cc); continue; }
                        var key = (cc, size);
                        all[key] = all.TryGetValue(key, out var b) ? (Math.Max(b.First, first), Math.Max(b.Add, add)) : (first, add);
                    }
                }

                foreach (var cc in all.Keys.Select(k => k.Country).Distinct())
                {
                    var listed = all.Where(kv => kv.Key.Country == cc).ToDictionary(kv => kv.Key.Size, kv => kv.Value);
                    foreach (var size in sizes ?? listed.Keys.ToHashSet())
                    {
                        if (listed.TryGetValue(size, out var c)) { best[(cc, ShippingTiers.Key(file.Support, file.Framed, size))] = c; continue; }
                        var note = $"{ShippingTiers.FamilyLabel(ShippingTiers.Family(ShippingTiers.Key(file.Support, file.Framed, size)))} {size} absent de la grille Printumo : aucun tarif (non livrable hors UE, offert dans l'UE et à Monaco)";
                        if (!notes.Contains(note)) notes.Add(note);
                    }
                }
            }
            if (best.Count == 0) return Fail("Aucun tarif lisible pour les pays livrés par le site.");
            var costs = best.Select(kv => new ShippingCost(kv.Key.Item1, kv.Key.Item2, kv.Value.First, kv.Value.Add))
                .OrderBy(c => c.Country).ThenBy(c => ShippingTiers.SortKey(c.Tier)).ToList();
            return new PrintumoShippingParse(costs, null, ignored.ToList()) { Notes = notes };
        }

        private static PrintumoShippingParse Fail(string message) => new(Array.Empty<ShippingCost>(), message, Array.Empty<string>());

        private static string Short(string s) => s.Length > 80 ? s[..80] + "…" : s;

        /// <summary>« 50 x 70 cm / 20 x 28″ » → « 70x50 » (même forme que PricingEngine.SizeCode).</summary>
        public static string SizeCode(string label) => ShippingTiers.SizeCode(label);

        private static bool TryCents(string cell, out int cents)
        {
            cents = 0;
            var m = Money.Match(WebUtility.HtmlDecode(cell).Trim());
            if (!m.Success || !decimal.TryParse(m.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return false;
            cents = (int)Math.Round(v * 100m, MidpointRounding.AwayFromZero);
            return true;
        }

        /// <summary>Découpe une ligne CSV (guillemets doubles, "" = guillemet).</summary>
        public static List<string> SplitCsv(string line)
        {
            var cells = new List<string>();
            var sb = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (quoted)
                {
                    if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (ch == '"') quoted = false;
                    else sb.Append(ch);
                }
                else if (ch == '"') quoted = true;
                else if (ch == ',') { cells.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(ch);
            }
            cells.Add(sb.ToString());
            return cells;
        }
    }

    /// <summary>Message du canal Telegram « Alerts » après un chargement (null = rien à dire).</summary>
    public static class ShippingAlertText
    {
        public static string? Build(IReadOnlyList<ShippingPlanLine> plan, string? error, string whenLabel, string adminUrl)
        {
            if (error != null)
                return $"⚠️ Chargement des tarifs Printumo échoué ({whenLabel}) : aucun prix modifié.\n{error}\n{adminUrl}";
            var applied = plan.Where(l => l.Kind != ShippingChangeKind.Unchanged && !l.Held).ToList();
            var held = plan.Where(l => l.Held).ToList();
            if (applied.Count == 0 && held.Count == 0) return null;
            var sb = new StringBuilder($"📦 Tarifs Printumo mis à jour ({whenLabel}) : {applied.Count} ligne{(applied.Count > 1 ? "s" : "")} appliquée{(applied.Count > 1 ? "s" : "")}");
            if (applied.Count > 0) sb.Append($" (ex. {Describe(applied[0])})");
            sb.Append($", {held.Count} à valider");
            if (held.Count > 0) sb.Append($" ({held[0].Country} {ShippingTiers.Label(held[0].Tier)} : {held[0].HoldReason})");
            sb.Append('.').Append('\n').Append(adminUrl);
            return sb.ToString();
        }

        private static string Describe(ShippingPlanLine l) => l.Kind switch
        {
            ShippingChangeKind.New => $"{l.Country} {ShippingTiers.Label(l.Tier)} nouveau, {ShippingImportPlanner.Euros(l.NewPrice ?? 0)}",
            ShippingChangeKind.Removed => $"{l.Country} {ShippingTiers.Label(l.Tier)} retiré",
            _ => $"{l.Country} {ShippingTiers.Label(l.Tier)} {ShippingImportPlanner.Euros(l.OldPrice ?? 0)} → {ShippingImportPlanner.Euros(l.NewPrice ?? 0)}",
        };
    }
}
