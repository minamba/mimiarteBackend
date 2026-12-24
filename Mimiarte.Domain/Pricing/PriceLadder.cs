using System.Globalization;
using System.Text;

namespace Mimiarte.Domain.Pricing
{
    /// <summary>
    /// Grille de prix par format (échelle premium R064 validée par Min's le 24/12/2026 04:51, grandes toiles R065) : un prix TTC en euros
    /// pour (proportion, finition, format), commun à toutes les œuvres de cette proportion. Quand une ligne existe,
    /// son prix remplace le calcul du moteur pour cette combinaison (offre, panier, devis, Stripe, conseiller) ;
    /// sinon, le calcul actuel s'applique (avec le plancher de marge de la tranche : 50 %, grandes toiles 35 %).
    /// </summary>
    public class PriceLadderEntry
    {
        public int Id { get; set; }
        /// <summary>« 2:3 », « 3:2 »… : proportion NOMINALE de l'œuvre (portrait et paysage sont deux lignes).</summary>
        public string Ratio { get; set; } = "";
        /// <summary>Code support du site : « papier » ou « toile ».</summary>
        public string Support { get; set; } = "";
        /// <summary>« papier-encadre », « toile-nue » ou « toile-cadre » (voir <see cref="PriceLadderFinishes"/>).</summary>
        public string Finish { get; set; } = "";
        /// <summary>Code de format du site, celui de l'offre publique (« 75x60 »).</summary>
        public string Size { get; set; } = "";
        public decimal WidthCm { get; set; }
        public decimal HeightCm { get; set; }
        /// <summary>Prix TTC en euros entiers, finissant par 9.</summary>
        public int Price { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string UpdatedBy { get; set; } = "";

        /// <summary>Surface réelle (largeur × hauteur réelles), la même que celle du moteur : <see cref="FormatArea"/>.</summary>
        public decimal AreaCm2 => FormatArea.Cm2(WidthCm, HeightCm);
    }

    /// <summary>Historique : une ligne par changement de prix (jamais modifiée ni supprimée).</summary>
    public class PriceLadderChange
    {
        public long Id { get; set; }
        public int EntryId { get; set; }
        public string Ratio { get; set; } = "";
        public string Finish { get; set; } = "";
        public string Size { get; set; } = "";
        public int? OldPrice { get; set; }
        public int NewPrice { get; set; }
        /// <summary>Voir <see cref="PriceLadderChangeReasons"/>.</summary>
        public string Reason { get; set; } = "";
        public string Detail { get; set; } = "";
        public DateTime At { get; set; }
        public string Actor { get; set; } = "";
    }

    public static class PriceLadderChangeReasons
    {
        public const string Seed = "echelle-initiale";
        public const string Admin = "admin";
        public const string Import = "import-csv";
        public const string CostFloor = "cout-plancher";
        public const string CostOrder = "cout-ordre";
    }

    public static class PriceLadderFinishes
    {
        public const string PaperFramed = "papier-encadre";
        public const string CanvasBare = "toile-nue";
        public const string CanvasFramed = "toile-cadre";
        public static readonly IReadOnlyList<string> All = new[] { PaperFramed, CanvasBare, CanvasFramed };

        public static string Label(string finish) => finish switch
        {
            PaperFramed => "Papier encadré",
            CanvasBare => "Toile sans cadre",
            CanvasFramed => "Toile cadre flottant",
            _ => finish,
        };

        /// <summary>Finition d'une combinaison de l'offre ; null si l'échelle ne la couvre pas (papier non encadré).</summary>
        public static string? Of(string support, string? frame)
        {
            var framed = !string.IsNullOrWhiteSpace(frame) && !string.Equals(frame, "aucun", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(support, "toile", StringComparison.OrdinalIgnoreCase)) return framed ? CanvasFramed : CanvasBare;
            if (string.Equals(support, "papier", StringComparison.OrdinalIgnoreCase)) return framed ? PaperFramed : null;
            return null;
        }

        public static string SupportOf(string finish) => finish == PaperFramed ? "papier" : "toile";
    }

    /// <summary>Proportions nominales (règle de Min's : 2 % au plus entre l'image et sa proportion).</summary>
    public static class PriceLadderRatios
    {
        public static readonly IReadOnlyList<(int A, int B)> Allowed = new[] { (1, 1), (2, 3), (3, 2), (3, 4), (4, 3), (4, 5), (5, 4), (2, 1), (1, 2) };
        public const double MaxGap = 0.02;

        /// <summary>« 3:4 » pour une image de 3000 x 4000 px ; null si aucune proportion autorisée n'est à 2 % ou moins.</summary>
        public static string? Of(int width, int height)
        {
            if (width <= 0 || height <= 0) return null;
            var r = (double)width / height;
            var best = Allowed.OrderBy(p => Gap(r, p)).First();
            return Gap(r, best) <= MaxGap + 1e-9 ? $"{best.A}:{best.B}" : null;
        }

        private static double Gap(double r, (int A, int B) p) => Math.Abs(r - (double)p.A / p.B) / ((double)p.A / p.B);
    }

    /// <summary>
    /// Surface d'un format du site : UNE seule fonction pour le moteur (plancher des combinaisons hors grille) et la grille
    /// (tranche de marge d'une ligne). Toujours les dimensions RÉELLES du format (la toile 3:4 « 80x60 » mesure
    /// 61 × 81,3 cm = 4 959 cm², pas 4 800 cm²) : d'abord la grille en base, puis l'échelle validée (seed), et seulement
    /// pour un format inconnu des deux, le code « LxH ». Un code illisible donne 0 (tranche générale, la plus haute).
    /// </summary>
    public static class FormatArea
    {
        public static decimal Cm2(decimal widthCm, decimal heightCm) => widthCm * heightCm;

        public static decimal Cm2(string support, string size, IReadOnlyList<PriceLadderEntry>? ladder = null)
        {
            var row = ladder?.FirstOrDefault(e => Same(PriceLadderFinishes.SupportOf(e.Finish), support) && Same(e.Size, size));
            if (row != null) return Cm2(row.WidthCm, row.HeightCm);
            foreach (var r in PriceLadderSeedData.Rows)
                if (Same(r.Support, support) && Same(r.Size, size)) return Cm2(r.WidthCm, r.HeightCm);
            return FromCode(size);
        }

        /// <summary>« 30.5x20.3 » → 619,15 ; illisible → 0.</summary>
        public static decimal FromCode(string? size)
        {
            var parts = (size ?? "").ToLowerInvariant().Split('x');
            return parts.Length == 2
                && decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var a)
                && decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var b) && a > 0 && b > 0
                ? a * b : 0m;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Frais retenus pour la marge (méthode des fiches, grille R064) et marge minimale PAR TRANCHE DE FORMAT, tous
    /// modifiables par les réglages (section « Pricing ») : 50 % au moins (R064) ; toiles (nues ou encadrées) d'au moins
    /// <see cref="LargeCanvasMinAreaCm2"/> cm² de surface RÉELLE : <see cref="LargeCanvasMinMarginRate"/> (35 % au moins, R065).
    /// Seuil : 4 600 cm² (Min's, Telegram 24/12/2026 05:14 « ta reco » : section R065 de Souleymane, 55,9 × 83,8 et
    /// 61 × 76,2 compris). Une seule ligne de config pour le changer : « Pricing:LargeCanvasMinAreaCm2 » (il ne peut que monter).
    /// </summary>
    public record MarginFees(decimal SocialRate = 0.123m, decimal PaymentRate = 0.015m, decimal PaymentFixed = 0.25m,
                             decimal SupplierVatRate = 0.20m, bool VatFranchise = true, decimal MinMarginRate = 0.50m,
                             decimal LargeCanvasMinMarginRate = 0.35m, decimal LargeCanvasMinAreaCm2 = MarginFees.DefaultLargeCanvasMinAreaCm2)
    {
        public static readonly MarginFees Standard = new();

        /// <summary>Taux général le plus bas permis (R064 : « le reste à 50 % minimum »).</summary>
        public const decimal GeneralMinRate = 0.50m;
        /// <summary>Taux des grandes toiles le plus bas permis (R065 : 35 %).</summary>
        public const decimal AbsoluteMinRate = 0.35m;
        /// <summary>Seuil par défaut (Min's, 24/12/2026 05:14).</summary>
        public const decimal DefaultLargeCanvasMinAreaCm2 = 4600m;
        /// <summary>Seuil le plus bas permis : celui validé par Min's. Descendre plus bas demande son oui ET un changement de code.</summary>
        public const decimal MinLargeCanvasAreaCm2 = 4600m;

        /// <summary>Réglage hors règle ; liste vide = conforme. Sert au contrôle du DÉMARRAGE (ValidateOnStart) et à <see cref="Checked"/>.</summary>
        public List<string> Problems()
        {
            var p = new List<string>();
            if (MinMarginRate < GeneralMinRate)
                p.Add($"Pricing:MinMarginRate = {MinMarginRate} : marge générale sous {GeneralMinRate * 100:0} % refusée (R064).");
            if (LargeCanvasMinMarginRate < AbsoluteMinRate)
                p.Add($"Pricing:LargeCanvasMinMarginRate = {LargeCanvasMinMarginRate} : marge des grandes toiles sous {AbsoluteMinRate * 100:0} % refusée (R065).");
            if (LargeCanvasMinMarginRate > MinMarginRate)
                p.Add("Pricing:LargeCanvasMinMarginRate : la marge des grandes toiles ne peut pas dépasser la marge générale.");
            if (LargeCanvasMinAreaCm2 < MinLargeCanvasAreaCm2)
                p.Add($"Pricing:LargeCanvasMinAreaCm2 = {LargeCanvasMinAreaCm2} : seuil des grandes toiles sous {MinLargeCanvasAreaCm2} cm² refusé.");
            return p;
        }

        /// <summary>Refuse un réglage hors règle (voir <see cref="Problems"/>).</summary>
        public MarginFees Checked()
        {
            var p = Problems();
            if (p.Count > 0) throw new ArgumentException(string.Join(" ", p));
            return this;
        }

        /// <summary>Taux minimal pour une surface RÉELLE donnée (préférer <see cref="MinRateForFormat"/>).</summary>
        public decimal MinRateFor(string support, decimal areaCm2)
            => string.Equals(support, "toile", StringComparison.OrdinalIgnoreCase) && areaCm2 >= LargeCanvasMinAreaCm2
                ? LargeCanvasMinMarginRate : MinMarginRate;

        /// <summary>Taux minimal d'un format du site (moteur) : surface par <see cref="FormatArea"/>, comme la grille.</summary>
        public decimal MinRateForFormat(string support, string size, IReadOnlyList<PriceLadderEntry>? ladder = null)
            => MinRateFor(support, FormatArea.Cm2(support, size, ladder));

        /// <summary>Taux minimal d'une ligne de la grille (même surface que le moteur).</summary>
        public decimal MinRateFor(PriceLadderEntry e) => MinRateFor(PriceLadderFinishes.SupportOf(e.Finish), e.AreaCm2);
    }

    /// <summary>Plancher de marge par tranche (R064 50 %, R065 35 % pour les toiles d'au moins 4 600 cm²), arrondi au 9 supérieur.</summary>
    public static class MarginFloor
    {
        /// <summary>Coût payé : (production + transport) HT, TVA du fournisseur à notre charge en franchise.</summary>
        public static decimal PaidCost(decimal costHt, MarginFees fees) => fees.VatFranchise ? costHt * (1 + fees.SupplierVatRate) : costHt;

        /// <summary>Marge en euros d'un prix : prix − cotisations − frais de paiement − coût payé.</summary>
        public static decimal Margin(decimal price, decimal paidCost, MarginFees fees)
            => price - price * fees.SocialRate - price * fees.PaymentRate - fees.PaymentFixed - paidCost;

        public static decimal Rate(decimal price, decimal paidCost, MarginFees fees) => price <= 0 ? 0 : Margin(price, paidCost, fees) / price;

        /// <summary>Plus petit prix finissant par 9 dont la marge atteint le taux général (50 %).</summary>
        public static int MinPrice(decimal paidCost, MarginFees fees) => MinPrice(paidCost, fees, fees.MinMarginRate);

        /// <summary>Plancher du MOTEUR pour un format du site (combinaisons hors grille) : taux de la tranche, surface réelle
        /// par <see cref="FormatArea"/> (la même que la grille).</summary>
        public static int MinPrice(decimal paidCost, MarginFees fees, string support, string size, IReadOnlyList<PriceLadderEntry>? ladder = null)
            => MinPrice(paidCost, fees, fees.MinRateForFormat(support, size, ladder));

        public static int MinPrice(PriceLadderEntry e, decimal paidCost, MarginFees fees) => MinPrice(paidCost, fees, fees.MinRateFor(e));

        public static int MinPrice(decimal paidCost, MarginFees fees, decimal minRate)
        {
            var divisor = 1 - fees.SocialRate - fees.PaymentRate - minRate;
            if (divisor <= 0) throw new ArgumentException("frais et marge minimale ≥ 100 % du prix");
            var price = PriceRounding.UpToNine((paidCost + fees.PaymentFixed) / divisor);
            while (Rate(price, paidCost, fees) < minRate) price += 10; // garde contre l'arrondi
            return price;
        }
    }

    public static class PriceRounding
    {
        /// <summary>Plus petit entier ≥ x qui finit par 9 (75,94 → 79 ; 79 → 79 ; 79,01 → 89).</summary>
        public static int UpToNine(decimal x)
        {
            var n = (int)Math.Ceiling(x);
            var r = ((n % 10) + 10) % 10;
            return r == 9 ? n : n + 9 - r;
        }

        public static bool EndsInNine(int price) => price > 0 && price % 10 == 9;
    }

    /// <summary>Recherche d'un prix de la grille pour une combinaison de l'offre.</summary>
    public static class PriceLadderLookup
    {
        public static PriceLadderEntry? Find(IReadOnlyList<PriceLadderEntry> ladder, string? ratio, string support, string? frame, string size)
        {
            if (ratio == null || ladder.Count == 0) return null;
            var finish = PriceLadderFinishes.Of(support, frame);
            if (finish == null) return null;
            return ladder.FirstOrDefault(e => e.Ratio == ratio && e.Finish == finish && string.Equals(e.Size, size, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Famille d'une ligne : même proportion et même finition, rangée par surface croissante.</summary>
        public static List<PriceLadderEntry> Family(IEnumerable<PriceLadderEntry> ladder, string ratio, string finish)
            => ladder.Where(e => e.Ratio == ratio && e.Finish == finish).OrderBy(e => e.AreaCm2).ThenBy(e => e.Size, StringComparer.Ordinal).ToList();
    }

    public record PriceLadderError(string Code, string Message);

    public static class PriceLadderErrorCodes
    {
        public const string NotNine = "fin-9";
        public const string BelowFloor = "sous-plancher";
        public const string NoCost = "cout-inconnu";
        public const string NotIncreasing = "taille";
        public const string FrameNotAbove = "cadre";
        public const string Unknown = "ligne-inconnue";
        public const string Dimensions = "dimensions";
    }

    /// <summary>Garde-fous de la saisie (admin et import) : refus avec message, rien d'enregistré si une erreur.</summary>
    public static class PriceLadderRules
    {
        /// <param name="ladder">grille actuelle (la ligne modifiée y figure avec son ANCIEN prix)</param>
        /// <param name="paidCost">coût payé du jour (production + transport, TVA fournisseur comprise) ; null = inconnu</param>
        public static List<PriceLadderError> Validate(PriceLadderEntry entry, int newPrice, IReadOnlyList<PriceLadderEntry> ladder,
                                                      decimal? paidCost, MarginFees fees)
        {
            var errors = new List<PriceLadderError>();
            var label = $"{PriceLadderFinishes.Label(entry.Finish)} {entry.Size} ({entry.Ratio})";
            if (!PriceRounding.EndsInNine(newPrice))
                errors.Add(new(PriceLadderErrorCodes.NotNine, $"{label} : {newPrice} € ne finit pas par 9."));
            if (paidCost == null)
                errors.Add(new(PriceLadderErrorCodes.NoCost, $"{label} : coût Printumo introuvable, la marge minimale ({Pct(fees.MinRateFor(entry))}) ne peut pas être vérifiée."));
            else
            {
                var rate = fees.MinRateFor(entry);
                var floor = MarginFloor.MinPrice(paidCost.Value, fees, rate);
                if (newPrice < floor)
                    errors.Add(new(PriceLadderErrorCodes.BelowFloor,
                        $"{label} : {newPrice} € donne {Pct(MarginFloor.Rate(newPrice, paidCost.Value, fees))} de marge, sous {Pct(rate)} (plancher {floor} €)."));
            }
            var others = ladder.Where(e => !SameKey(e, entry)).ToList();
            var family = PriceLadderLookup.Family(others, entry.Ratio, entry.Finish);
            var smaller = family.LastOrDefault(e => e.AreaCm2 < entry.AreaCm2);
            var larger = family.FirstOrDefault(e => e.AreaCm2 > entry.AreaCm2);
            var same = family.FirstOrDefault(e => e.AreaCm2 == entry.AreaCm2);
            if (smaller != null && newPrice <= smaller.Price)
                errors.Add(new(PriceLadderErrorCodes.NotIncreasing, $"{label} : {newPrice} € n'est pas plus cher que le format plus petit {smaller.Size} ({smaller.Price} €)."));
            if (larger != null && newPrice >= larger.Price)
                errors.Add(new(PriceLadderErrorCodes.NotIncreasing, $"{label} : {newPrice} € n'est pas moins cher que le format plus grand {larger.Size} ({larger.Price} €)."));
            if (same != null)
                errors.Add(new(PriceLadderErrorCodes.NotIncreasing, $"{label} : même surface que {same.Size} ; deux formats de même famille doivent différer."));
            if (entry.Finish == PriceLadderFinishes.CanvasFramed)
            {
                var bare = others.FirstOrDefault(e => e.Ratio == entry.Ratio && e.Finish == PriceLadderFinishes.CanvasBare && e.Size == entry.Size);
                if (bare != null && newPrice <= bare.Price)
                    errors.Add(new(PriceLadderErrorCodes.FrameNotAbove, $"{label} : {newPrice} € n'est pas plus cher que la toile sans cadre ({bare.Price} €)."));
            }
            if (entry.Finish == PriceLadderFinishes.CanvasBare)
            {
                var framed = others.FirstOrDefault(e => e.Ratio == entry.Ratio && e.Finish == PriceLadderFinishes.CanvasFramed && e.Size == entry.Size);
                if (framed != null && newPrice >= framed.Price)
                    errors.Add(new(PriceLadderErrorCodes.FrameNotAbove, $"{label} : {newPrice} € n'est pas moins cher que la toile encadrée ({framed.Price} €)."));
            }
            return errors;
        }

        /// <summary>Contrôle d'une grille complète (import CSV, échelle initiale) : chaque ligne contre les autres.</summary>
        public static List<PriceLadderError> ValidateAll(IReadOnlyList<PriceLadderEntry> ladder, Func<PriceLadderEntry, decimal?> paidCost, MarginFees fees)
        {
            var errors = new List<PriceLadderError>();
            foreach (var g in ladder.GroupBy(e => (e.Ratio, e.Finish, e.Size.ToLowerInvariant())).Where(g => g.Count() > 1))
                errors.Add(new(PriceLadderErrorCodes.NotIncreasing, $"{g.Key.Ratio} {g.Key.Finish} {g.Key.Item3} : ligne en double."));
            foreach (var g in ladder.GroupBy(e => (Support: PriceLadderFinishes.SupportOf(e.Finish), Size: e.Size.ToLowerInvariant()))
                                    .Where(g => g.Select(e => e.AreaCm2).Distinct().Count() > 1))
                errors.Add(new(PriceLadderErrorCodes.Dimensions, $"{g.Key.Support} {g.Key.Size} : dimensions différentes selon les lignes (une seule surface par format)."));
            foreach (var e in ladder)
                errors.AddRange(Validate(e, e.Price, ladder, paidCost(e), fees));
            return errors.DistinctBy(x => x.Message).ToList();
        }

        private static bool SameKey(PriceLadderEntry a, PriceLadderEntry b)
            => a.Ratio == b.Ratio && a.Finish == b.Finish && string.Equals(a.Size, b.Size, StringComparison.OrdinalIgnoreCase);

        internal static string Pct(decimal rate) => (rate * 100).ToString("0.0", CultureInfo.GetCultureInfo("fr-FR")) + " %";
    }

    public record PriceLadderRaise(PriceLadderEntry Entry, int OldPrice, int NewPrice, string Reason, string Detail, decimal MinRate);

    /// <summary>
    /// Import Printumo du lundi : un coût qui monte relève le prix au plancher de sa tranche (50 %, ou 35 % pour les toiles
    /// d'au moins 4 600 cm², R065), au 9 supérieur, jamais de baisse.
    /// Les relèvements se propagent vers le haut pour garder l'ordre (taille croissante, toile encadrée &gt; toile nue).
    /// Le résultat sert à écrire l'historique et à prévenir Min's (Telegram et admin).
    /// </summary>
    public static class PriceLadderCostUpdate
    {
        public static List<PriceLadderRaise> Plan(IReadOnlyList<PriceLadderEntry> ladder, Func<PriceLadderEntry, decimal?> paidCost, MarginFees fees)
        {
            var price = ladder.ToDictionary(e => e, e => e.Price);
            var raises = new Dictionary<PriceLadderEntry, (string Reason, string Detail)>();
            foreach (var e in ladder)
            {
                var cost = paidCost(e);
                if (cost == null) continue;
                var floor = MarginFloor.MinPrice(e, cost.Value, fees);
                if (floor > price[e])
                {
                    raises[e] = (PriceLadderChangeReasons.CostFloor,
                        $"coût payé {cost.Value.ToString("0.00", CultureInfo.GetCultureInfo("fr-FR"))} € : {e.Price} € donnait {PriceLadderRules.Pct(MarginFloor.Rate(e.Price, cost.Value, fees))} de marge");
                    price[e] = floor;
                }
            }
            if (raises.Count == 0) return new();
            for (var changed = true; changed;)
            {
                changed = false;
                foreach (var g in ladder.GroupBy(e => (e.Ratio, e.Finish)))
                {
                    var fam = PriceLadderLookup.Family(g, g.Key.Ratio, g.Key.Finish);
                    for (var i = 1; i < fam.Count; i++)
                        if (price[fam[i]] <= price[fam[i - 1]]) Bump(fam[i], price[fam[i - 1]], $"ordre des tailles : {fam[i - 1].Size} passe à {price[fam[i - 1]]} €");
                }
                foreach (var framed in ladder.Where(e => e.Finish == PriceLadderFinishes.CanvasFramed))
                {
                    var bare = ladder.FirstOrDefault(e => e.Ratio == framed.Ratio && e.Finish == PriceLadderFinishes.CanvasBare && e.Size == framed.Size);
                    if (bare != null && price[framed] <= price[bare]) Bump(framed, price[bare], $"toile sans cadre {bare.Size} passe à {price[bare]} €");
                }

                void Bump(PriceLadderEntry e, int above, string why)
                {
                    price[e] = PriceRounding.UpToNine(above + 1);
                    if (!raises.ContainsKey(e)) raises[e] = (PriceLadderChangeReasons.CostOrder, why);
                    changed = true;
                }
            }
            return ladder.Where(raises.ContainsKey)
                         .Select(e => new PriceLadderRaise(e, e.Price, price[e], raises[e].Reason, raises[e].Detail, fees.MinRateFor(e))).ToList();
        }

        /// <summary>Message pour Min's (Telegram et admin) ; null si rien n'a changé.</summary>
        public static string? AlertText(IReadOnlyList<PriceLadderRaise> raises)
        {
            if (raises.Count == 0) return null;
            var sb = new StringBuilder($"Coûts Printumo en hausse : {raises.Count} prix de la grille relevés pour garder la marge minimale de leur tranche (aucune baisse).\n");
            foreach (var r in raises)
                sb.Append($"- {r.Entry.Ratio} {PriceLadderFinishes.Label(r.Entry.Finish)} {r.Entry.Size} : {r.OldPrice} € → {r.NewPrice} € ({r.Detail} ; minimum {PriceLadderRules.Pct(r.MinRate)})\n");
            sb.Append("À revoir si besoin dans l'admin, Tarifs > Échelle.");
            return sb.ToString();
        }
    }

    /// <summary>Import et export CSV de l'admin (même forme que donnees/echelle-premium.csv : séparateur virgule, point décimal).</summary>
    public static class PriceLadderCsv
    {
        public const string Header = "ratio,support,finition,code,largeur_cm,hauteur_cm,prix";

        public static (List<PriceLadderEntry> Rows, List<string> Errors) Parse(string text)
        {
            var rows = new List<PriceLadderEntry>();
            var errors = new List<string>();
            var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList();
            if (lines.Count == 0) return (rows, new() { "fichier vide" });
            var head = lines[0].Trim().TrimStart('\uFEFF').Split(',');
            int Col(string n) => Array.IndexOf(head, n);
            var need = new[] { "ratio", "finition", "code", "largeur_cm", "hauteur_cm", "prix" };
            var missing = need.Where(n => Col(n) < 0).ToList();
            if (missing.Count > 0) return (rows, new() { "colonnes absentes : " + string.Join(", ", missing) });
            for (var i = 1; i < lines.Count; i++)
            {
                var c = lines[i].Split(',');
                string V(string n) => Col(n) < c.Length ? c[Col(n)].Trim() : "";
                var finish = V("finition");
                if (!PriceLadderFinishes.All.Contains(finish)) { errors.Add($"ligne {i + 1} : finition « {finish} » inconnue"); continue; }
                if (!PriceLadderRatios.Allowed.Any(p => $"{p.A}:{p.B}" == V("ratio"))) { errors.Add($"ligne {i + 1} : proportion « {V("ratio")} » inconnue"); continue; }
                if (!decimal.TryParse(V("largeur_cm"), NumberStyles.Number, CultureInfo.InvariantCulture, out var w) ||
                    !decimal.TryParse(V("hauteur_cm"), NumberStyles.Number, CultureInfo.InvariantCulture, out var h) || w <= 0 || h <= 0)
                { errors.Add($"ligne {i + 1} : dimensions illisibles"); continue; }
                if (!int.TryParse(V("prix"), NumberStyles.None, CultureInfo.InvariantCulture, out var p)) { errors.Add($"ligne {i + 1} : prix « {V("prix")} » illisible (euros entiers)"); continue; }
                if (V("code").Length == 0) { errors.Add($"ligne {i + 1} : code de format vide"); continue; }
                rows.Add(new PriceLadderEntry { Ratio = V("ratio"), Support = PriceLadderFinishes.SupportOf(finish), Finish = finish, Size = V("code"), WidthCm = w, HeightCm = h, Price = p });
            }
            return (rows, errors);
        }

        public static string Format(IEnumerable<PriceLadderEntry> ladder)
        {
            var sb = new StringBuilder(Header + "\n");
            foreach (var e in ladder)
                sb.Append(string.Join(",", e.Ratio, e.Support, e.Finish, e.Size, e.WidthCm.ToString(CultureInfo.InvariantCulture),
                                      e.HeightCm.ToString(CultureInfo.InvariantCulture), e.Price.ToString(CultureInfo.InvariantCulture))).Append('\n');
            return sb.ToString();
        }
    }

    public static class PriceLadderSeed
    {
        /// <summary>Les 133 lignes de l'échelle validée, prêtes à insérer (migration InsertData ou import).</summary>
        public static List<PriceLadderEntry> Entries(DateTime at, string actor = "echelle-premium") =>
            PriceLadderSeedData.Rows.Select((r, i) => new PriceLadderEntry
            {
                Id = i + 1, Ratio = r.Ratio, Support = r.Support, Finish = r.Finish, Size = r.Size,
                WidthCm = r.WidthCm, HeightCm = r.HeightCm, Price = r.Price, UpdatedAt = at, UpdatedBy = actor,
            }).ToList();
    }
}
