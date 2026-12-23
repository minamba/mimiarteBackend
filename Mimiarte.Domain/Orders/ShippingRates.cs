using System.Globalization;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Orders
{
    /// <summary>
    /// Paliers de livraison : les frais Printumo dépendent du support et de la taille. Un palier regroupe les tailles
    /// vendues dont le grand côté est proche ; le coût d'un palier = le plus cher de ses tailles (on ne perd jamais d'argent).
    /// </summary>
    public static class ShippingTiers
    {
        public const string ToileS = "toile-s", ToileM = "toile-m", ToileL = "toile-l";
        public const string Papier = "papier";
        public const string CadreT1 = "cadre-t1", CadreT2 = "cadre-t2", CadreT3 = "cadre-t3", CadreT4 = "cadre-t4";

        public static readonly IReadOnlyList<string> All = new[] { ToileS, ToileM, ToileL, Papier, CadreT1, CadreT2, CadreT3, CadreT4 };

        public static string Label(string tier) => tier switch
        {
            ToileS => "Toile S (≤ 50 cm)",
            ToileM => "Toile M (≤ 80 cm)",
            ToileL => "Toile L (> 80 cm)",
            Papier => "Papier roulé",
            CadreT1 => "Papier encadré T1 (≤ 40 cm)",
            CadreT2 => "Papier encadré T2 (≤ 60 cm)",
            CadreT3 => "Papier encadré T3 (≤ 90 cm)",
            CadreT4 => "Papier encadré T4 (> 90 cm)",
            _ => tier,
        };

        public static bool IsCanvas(string tier) => tier.StartsWith("toile", StringComparison.Ordinal);

        /// <summary>Palier d'un article : support « toile » ou « papier », grand côté en cm, encadré ou non.</summary>
        public static string For(string support, double longestCm, bool framed)
        {
            if (string.Equals(support, "toile", StringComparison.OrdinalIgnoreCase))
                return longestCm <= 50 ? ToileS : longestCm <= 80 ? ToileM : ToileL;
            if (!framed) return Papier;
            return longestCm <= 40 ? CadreT1 : longestCm <= 60 ? CadreT2 : longestCm <= 90 ? CadreT3 : CadreT4;
        }

        private static readonly Regex SizePattern = new(@"^\s*([\d.]+)\s*x\s*([\d.]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Grand côté (cm) d'un code de taille « 70x50 » ou d'un libellé « 50 x 70 cm » ; null si illisible.</summary>
        public static double? LongestCm(string? size)
        {
            var m = SizePattern.Match(size ?? string.Empty);
            if (!m.Success) return null;
            if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)) return null;
            if (!double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)) return null;
            return Math.Max(a, b);
        }

        /// <summary>Palier d'une ligne de commande (frame « aucun » ou vide = non encadré) ; null si la taille est illisible.</summary>
        public static string? ForLine(string support, string size, string? frame)
        {
            var longest = LongestCm(size);
            if (longest == null) return null;
            var framed = !string.IsNullOrWhiteSpace(frame) && !string.Equals(frame, "aucun", StringComparison.OrdinalIgnoreCase);
            return For(support, longest.Value, framed);
        }
    }

    /// <summary>Règle d'ajustement de Min's : prix client = coût Printumo + règle.</summary>
    public static class ShippingRuleKinds
    {
        public const string Offerte = "offerte";
        public const string MargeEuros = "marge-euros";
        public const string MargePourcent = "marge-pourcent";
        public static readonly IReadOnlyList<string> All = new[] { Offerte, MargeEuros, MargePourcent };
    }

    /// <summary>Tarif de livraison d'un pays pour un palier (table shipping_rates).</summary>
    public class ShippingRate
    {
        public string Country { get; set; } = string.Empty;
        public string Tier { get; set; } = string.Empty;
        /// <summary>Coût Printumo HT du premier exemplaire et de chaque exemplaire en plus (centimes EUR).</summary>
        public int CostCents { get; set; }
        public int CostAdditionalCents { get; set; }
        public string RuleKind { get; set; } = ShippingRuleKinds.MargeEuros;
        /// <summary>Marge en euros (marge-euros) ou en pourcentage (marge-pourcent).</summary>
        public decimal RuleValue { get; set; }
        /// <summary>Arrondi au supérieur, en centimes (100 = à l'euro ; 0 = aucun).</summary>
        public int RoundCents { get; set; }
        /// <summary>Prix demandé au client (calculé par <see cref="ShippingPricing.Reprice"/>).</summary>
        public int PriceCents { get; set; }
        public int AdditionalPriceCents { get; set; }
        public int MinDays { get; set; }
        public int MaxDays { get; set; }
        public bool DutiesNotice { get; set; }
        public bool Enabled { get; set; } = true;
        /// <summary>Changement retenu par la mise à jour automatique, en attente du clic de Min's.</summary>
        public int? PendingCostCents { get; set; }
        public int? PendingCostAdditionalCents { get; set; }
        public string? PendingReason { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        public bool Free => RuleKind == ShippingRuleKinds.Offerte;
        public ShippingRate Clone() => (ShippingRate)MemberwiseClone();
    }

    /// <summary>Ligne de l'historique : qui, quand, quoi (ancien → nouveau).</summary>
    public class ShippingRateChange
    {
        public long Id { get; set; }
        public DateTime At { get; set; }
        public string Actor { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;   // admin, bouton, auto
        public string Country { get; set; } = string.Empty;
        public string Tier { get; set; } = string.Empty;
        public string Field { get; set; } = string.Empty;
        public string? OldValue { get; set; }
        public string? NewValue { get; set; }
    }

    /// <summary>Un chargement des tarifs Printumo (aperçu, appliqué, automatique, échec).</summary>
    public class ShippingImportRun
    {
        public int Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Trigger { get; set; } = string.Empty;     // bouton, auto
        public string Status { get; set; } = string.Empty;      // apercu, applique, echec, abandonne
        public string? Actor { get; set; }
        public int Applied { get; set; }
        public int Held { get; set; }
        public int Unchanged { get; set; }
        public string? Message { get; set; }
        /// <summary>Coûts relevés (JSON) : ce qui sera appliqué au clic « Appliquer ».</summary>
        public string? CostsJson { get; set; }
        /// <summary>Lignes du plan (JSON) pour l'aperçu et le résumé.</summary>
        public string? PlanJson { get; set; }
    }

    public static class ShippingImportStatuses
    {
        public const string Preview = "apercu", Applied = "applique", Failed = "echec", Superseded = "abandonne";
    }

    /// <summary>Calcul du prix client à partir du coût et de la règle (pur).</summary>
    public static class ShippingPricing
    {
        public static int ClientCents(int costCents, string kind, decimal value, int roundCents)
        {
            if (kind == ShippingRuleKinds.Offerte) return 0;
            decimal raw = kind == ShippingRuleKinds.MargePourcent ? costCents * (1 + value / 100m) : costCents + value * 100m;
            if (raw < 0) raw = 0;
            if (roundCents > 0) raw = Math.Ceiling(raw / roundCents) * roundCents;
            return (int)Math.Round(raw, MidpointRounding.AwayFromZero);
        }

        /// <summary>Recalcule les deux prix client d'une ligne (exemplaire en plus : même règle, sans la marge fixe).</summary>
        public static void Reprice(ShippingRate r)
        {
            r.PriceCents = ClientCents(r.CostCents, r.RuleKind, r.RuleValue, r.RoundCents);
            r.AdditionalPriceCents = r.RuleKind == ShippingRuleKinds.MargeEuros
                ? ClientCents(r.CostAdditionalCents, r.RuleKind, 0, r.RoundCents)
                : ClientCents(r.CostAdditionalCents, r.RuleKind, r.RuleValue, r.RoundCents);
        }

        /// <summary>Saisie manuelle d'un prix : elle devient la règle de la ligne (marge en euros = prix − coût, sans arrondi).</summary>
        public static void SetManualPrice(ShippingRate r, int priceCents)
        {
            r.RuleKind = ShippingRuleKinds.MargeEuros;
            r.RuleValue = (priceCents - r.CostCents) / 100m;
            r.RoundCents = 0;
            Reprice(r);
            r.PriceCents = priceCents;   // exact, même si le coût est plus haut que le prix (marge négative bornée à 0 sinon)
        }

        /// <summary>Contrôle des saisies de l'admin ; null si tout va bien.</summary>
        public static string? Validate(string kind, decimal value, int roundCents, int minDays, int maxDays, int? priceCents)
        {
            if (!ShippingRuleKinds.All.Contains(kind)) return "Règle inconnue.";
            if (kind == ShippingRuleKinds.MargePourcent && (value < -100 || value > 500)) return "Marge en % entre -100 et 500.";
            if (kind == ShippingRuleKinds.MargeEuros && (value < -1000 || value > 1000)) return "Marge en € entre -1000 et 1000.";
            if (roundCents < 0 || roundCents > 1000) return "Arrondi entre 0 et 10 €.";
            if (minDays < 0 || maxDays < minDays || maxDays > 90) return "Délai invalide (0 ≤ min ≤ max ≤ 90 jours).";
            if (priceCents is < 0) return "Le prix doit être positif ou nul (en €).";
            if (priceCents is > 100_000) return "Prix trop élevé (1 000 € au plus).";
            return null;
        }
    }

    public enum ShippingChangeKind { Unchanged, Updated, New, Removed }

    /// <summary>Une ligne de l'aperçu ou du passage automatique.</summary>
    public record ShippingPlanLine(string Country, string Tier, ShippingChangeKind Kind,
        int? OldCost, int? NewCost, int? OldAdditional, int? NewAdditional, int? OldPrice, int? NewPrice,
        bool Held, string? HoldReason)
    {
        public decimal? IncreasePercent => OldCost is > 0 && NewCost != null ? Math.Round((NewCost.Value - OldCost.Value) * 100m / OldCost.Value, 1) : null;
    }

    /// <summary>Coût relevé chez Printumo pour un pays et un palier.</summary>
    public record ShippingCost(string Country, string Tier, int FirstCents, int AdditionalCents);

    /// <summary>Plan d'import et application (pur, testé).</summary>
    public static class ShippingImportPlanner
    {
        /// <summary>Au-delà de cette hausse, la mise à jour automatique n'applique pas la ligne.</summary>
        public const decimal MaxAutoIncreasePercent = 20m;

        public static readonly IReadOnlySet<string> EuAndMonaco = new HashSet<string>
        {
            "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT",
            "NL", "PL", "PT", "RO", "SE", "SI", "SK", "MC",
        };

        public static List<ShippingPlanLine> Plan(IReadOnlyList<ShippingRate> current, IReadOnlyList<ShippingCost> imported, bool automatic)
        {
            var now = current.ToDictionary(r => (r.Country, r.Tier));
            var next = imported.GroupBy(c => (c.Country, c.Tier)).ToDictionary(g => g.Key, g => g.First());
            var lines = new List<ShippingPlanLine>();
            foreach (var (key, cost) in next.OrderBy(k => k.Key.Country).ThenBy(k => k.Key.Tier))
            {
                if (!now.TryGetValue(key, out var rate))
                {
                    var fresh = NewRate(cost, DateTime.MinValue, "");
                    lines.Add(new ShippingPlanLine(key.Country, key.Tier, ShippingChangeKind.New, null, cost.FirstCents, null, cost.AdditionalCents,
                        null, fresh.PriceCents, automatic, automatic ? "nouveau pays ou palier" : null));
                    continue;
                }
                if (rate.CostCents == cost.FirstCents && rate.CostAdditionalCents == cost.AdditionalCents)
                {
                    lines.Add(new ShippingPlanLine(key.Country, key.Tier, ShippingChangeKind.Unchanged, rate.CostCents, cost.FirstCents,
                        rate.CostAdditionalCents, cost.AdditionalCents, rate.PriceCents, rate.PriceCents, false, null));
                    continue;
                }
                var probe = rate.Clone();
                probe.CostCents = cost.FirstCents;
                probe.CostAdditionalCents = cost.AdditionalCents;
                ShippingPricing.Reprice(probe);
                var increase = rate.CostCents > 0 ? (cost.FirstCents - rate.CostCents) * 100m / rate.CostCents : (cost.FirstCents > 0 ? 100m : 0m);
                var hold = automatic && increase > MaxAutoIncreasePercent;
                lines.Add(new ShippingPlanLine(key.Country, key.Tier, ShippingChangeKind.Updated, rate.CostCents, cost.FirstCents,
                    rate.CostAdditionalCents, cost.AdditionalCents, rate.PriceCents, probe.PriceCents, hold,
                    hold ? $"hausse de {Math.Round(increase, 1).ToString(CultureInfo.InvariantCulture)} % (plus de 20 %)" : null));
            }
            foreach (var rate in current.Where(r => !next.ContainsKey((r.Country, r.Tier)) && r.Enabled).OrderBy(r => r.Country).ThenBy(r => r.Tier))
            {
                lines.Add(new ShippingPlanLine(rate.Country, rate.Tier, ShippingChangeKind.Removed, rate.CostCents, null,
                    rate.CostAdditionalCents, null, rate.PriceCents, null, automatic, automatic ? "retiré par Printumo" : null));
            }
            return lines;
        }

        /// <summary>Nouvelle ligne : règle par défaut « offerte » dans l'UE et à Monaco, sinon coût arrondi à l'euro supérieur.</summary>
        public static ShippingRate NewRate(ShippingCost cost, DateTime at, string actor)
        {
            var zone = ShippingRules.ZoneFor(ShippingRules.DefaultZones, cost.Country);
            var eu = EuAndMonaco.Contains(cost.Country);
            var rate = new ShippingRate
            {
                Country = cost.Country, Tier = cost.Tier,
                CostCents = cost.FirstCents, CostAdditionalCents = cost.AdditionalCents,
                RuleKind = eu ? ShippingRuleKinds.Offerte : ShippingRuleKinds.MargeEuros, RuleValue = 0, RoundCents = eu ? 0 : 100,
                MinDays = zone?.MinDays ?? 5, MaxDays = zone?.MaxDays ?? 12, DutiesNotice = !eu,
                Enabled = true, UpdatedAt = at, UpdatedBy = actor,
            };
            ShippingPricing.Reprice(rate);
            return rate;
        }

        /// <summary>
        /// Applique un plan. Lignes non retenues : appliquées. Lignes retenues (automatique) : mises « à valider » sans
        /// toucher au prix (nouveau pays : créé désactivé). Une ligne « offerte » le reste toujours (la règle n'est jamais changée).
        /// </summary>
        public static (List<ShippingRate> Rates, List<ShippingRateChange> Changes) Apply(IReadOnlyList<ShippingRate> current,
            IReadOnlyList<ShippingPlanLine> plan, DateTime at, string actor, string source)
        {
            var rates = current.Select(r => r.Clone()).ToDictionary(r => (r.Country, r.Tier));
            var changes = new List<ShippingRateChange>();
            void Log(string c, string t, string field, object? o, object? n) => changes.Add(new ShippingRateChange
            {
                At = at, Actor = actor, Source = source, Country = c, Tier = t, Field = field,
                OldValue = o?.ToString(), NewValue = n?.ToString(),
            });

            foreach (var l in plan.Where(l => l.Kind != ShippingChangeKind.Unchanged))
            {
                var key = (l.Country, l.Tier);
                rates.TryGetValue(key, out var rate);
                switch (l.Kind)
                {
                    case ShippingChangeKind.New:
                        var fresh = NewRate(new ShippingCost(l.Country, l.Tier, l.NewCost ?? 0, l.NewAdditional ?? 0), at, actor);
                        if (l.Held) { fresh.Enabled = false; fresh.PendingReason = l.HoldReason; fresh.PendingCostCents = fresh.CostCents; fresh.PendingCostAdditionalCents = fresh.CostAdditionalCents; }
                        rates[key] = fresh;
                        Log(l.Country, l.Tier, l.Held ? "à valider" : "création", null, $"coût {Euros(fresh.CostCents)}, prix {Euros(fresh.PriceCents)}");
                        break;
                    case ShippingChangeKind.Updated when rate != null:
                        if (l.Held)
                        {
                            rate.PendingCostCents = l.NewCost; rate.PendingCostAdditionalCents = l.NewAdditional; rate.PendingReason = l.HoldReason;
                            Log(l.Country, l.Tier, "à valider", Euros(rate.CostCents), $"{Euros(l.NewCost ?? 0)} ({l.HoldReason})");
                        }
                        else
                        {
                            var oldCost = rate.CostCents; var oldPrice = rate.PriceCents;
                            rate.CostCents = l.NewCost ?? rate.CostCents; rate.CostAdditionalCents = l.NewAdditional ?? rate.CostAdditionalCents;
                            rate.PendingCostCents = null; rate.PendingCostAdditionalCents = null; rate.PendingReason = null;
                            ShippingPricing.Reprice(rate);
                            rate.UpdatedAt = at; rate.UpdatedBy = actor;
                            Log(l.Country, l.Tier, "coût Printumo", Euros(oldCost), Euros(rate.CostCents));
                            if (oldPrice != rate.PriceCents) Log(l.Country, l.Tier, "prix client", Euros(oldPrice), Euros(rate.PriceCents));
                        }
                        break;
                    case ShippingChangeKind.Removed when rate != null:
                        if (l.Held)
                        {
                            rate.PendingReason = l.HoldReason; rate.PendingCostCents = null; rate.PendingCostAdditionalCents = null;
                            Log(l.Country, l.Tier, "à valider", "livré", l.HoldReason);
                        }
                        else
                        {
                            rate.Enabled = false; rate.UpdatedAt = at; rate.UpdatedBy = actor;
                            Log(l.Country, l.Tier, "actif", "oui", "non (retiré par Printumo)");
                        }
                        break;
                }
            }
            return (rates.Values.OrderBy(r => r.Country).ThenBy(r => r.Tier).ToList(), changes);
        }

        /// <summary>Clic de Min's sur une ligne « à valider » : accepte (applique le changement retenu) ou refuse (garde l'actuel).</summary>
        public static List<ShippingRateChange> ResolvePending(ShippingRate rate, bool accept, DateTime at, string actor)
        {
            var changes = new List<ShippingRateChange>();
            if (rate.PendingReason == null) return changes;
            var reason = rate.PendingReason;
            if (accept)
            {
                if (reason.StartsWith("retiré", StringComparison.Ordinal)) rate.Enabled = false;
                else
                {
                    var old = rate.CostCents;
                    if (rate.PendingCostCents is int c) rate.CostCents = c;
                    if (rate.PendingCostAdditionalCents is int a) rate.CostAdditionalCents = a;
                    rate.Enabled = true;
                    ShippingPricing.Reprice(rate);
                    changes.Add(new ShippingRateChange { At = at, Actor = actor, Source = "admin", Country = rate.Country, Tier = rate.Tier, Field = "coût Printumo", OldValue = Euros(old), NewValue = Euros(rate.CostCents) });
                }
            }
            changes.Add(new ShippingRateChange { At = at, Actor = actor, Source = "admin", Country = rate.Country, Tier = rate.Tier, Field = accept ? "validé" : "refusé", OldValue = reason });
            rate.PendingReason = null; rate.PendingCostCents = null; rate.PendingCostAdditionalCents = null;
            rate.UpdatedAt = at; rate.UpdatedBy = actor;
            return changes;
        }

        public static string Euros(int cents) => (cents / 100m).ToString("0.00", CultureInfo.GetCultureInfo("fr-FR")) + " €";
    }

    /// <summary>Lignes d'une commande pour le calcul des frais par palier.</summary>
    public record ShippingLine(string Support, string Size, string? Frame, int Quantity);

    public record ShippingRateQuoteResult(bool Available, long FeeCents, int MinDays, int MaxDays, bool DutiesNotice, string? Error);

    /// <summary>Frais d'une commande à partir des tarifs par pays et palier (pur).</summary>
    public static class ShippingRateQuote
    {
        public const string MonacoCanvasRefusal = "Printumo ne livre pas les toiles à Monaco : choisissez un tirage sur papier ou une autre adresse de livraison.";

        /// <summary>
        /// Frais = prix « 1er exemplaire » du palier le plus cher du panier + prix « exemplaire en plus » de chaque autre
        /// exemplaire. Une ligne sans tarif actif pour le pays = non livrable (message clair).
        /// </summary>
        public static ShippingRateQuoteResult Quote(IReadOnlyList<ShippingRate> rates, string country, IReadOnlyList<ShippingLine> lines)
        {
            var cc = (country ?? string.Empty).Trim().ToUpperInvariant();
            if (cc == "MC" && lines.Any(l => string.Equals(l.Support, "toile", StringComparison.OrdinalIgnoreCase)))
                return new(false, 0, 0, 0, false, MonacoCanvasRefusal);
            var byTier = rates.Where(r => r.Country == cc && r.Enabled).ToDictionary(r => r.Tier);
            if (byTier.Count == 0) return new(false, 0, 0, 0, false, $"Nous ne livrons pas encore ce pays ({cc}).");
            var units = new List<ShippingRate>();
            foreach (var l in lines)
            {
                var tier = ShippingTiers.ForLine(l.Support, l.Size, l.Frame);
                if (tier == null || !byTier.TryGetValue(tier, out var rate))
                    return new(false, 0, 0, 0, false, $"Ce format ({ShippingTiers.Label(tier ?? l.Size)}) n'est pas livrable vers ce pays ({cc}).");
                for (var i = 0; i < Math.Max(1, l.Quantity); i++) units.Add(rate);
            }
            if (units.Count == 0)
            {
                var any = byTier.Values.First();
                return new(true, 0, any.MinDays, any.MaxDays, any.DutiesNotice, null);
            }
            var first = units.OrderByDescending(r => r.PriceCents).First();
            // Le premier exemplaire (le plus cher) au prix plein, chacun des autres au prix « exemplaire en plus ».
            long fee = first.PriceCents + (units.Sum(r => (long)r.AdditionalPriceCents) - first.AdditionalPriceCents);
            return new(true, fee, units.Min(r => r.MinDays), units.Max(r => r.MaxDays), units.Any(r => r.DutiesNotice), null);
        }
    }
}
