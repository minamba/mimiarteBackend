using System.Globalization;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Orders
{
    /// <summary>
    /// Clé de tarif = UNE taille réellement vendue (correction Omar du 23/12/2026 : plus de paliers regroupés, qui
    /// gonflaient les prix) : support, encadré ou non, taille « grand x petit » en cm. Exemples : « toile-70x50 »,
    /// « toile-cadre-70x50 », « papier-84.1x59.4 », « papier-cadre-70x50 ». Les grilles de Printumo distinguent toile nue
    /// et toile encadrée, papier roulé et papier encadré : chaque cas a son coût.
    /// </summary>
    public static class ShippingTiers
    {
        public const string Toile = "toile", ToileCadre = "toile-cadre", Papier = "papier", PapierCadre = "papier-cadre";

        /// <summary>Familles, dans l'ordre d'affichage.</summary>
        public static readonly IReadOnlyList<string> Families = new[] { Toile, ToileCadre, Papier, PapierCadre };

        public static string FamilyLabel(string family) => family switch
        {
            Toile => "Toile",
            ToileCadre => "Toile encadrée",
            Papier => "Papier roulé",
            PapierCadre => "Papier encadré",
            _ => family,
        };

        private static readonly Regex KeyPattern = new(@"^(toile-cadre|toile|papier-cadre|papier)-(\d+(?:\.\d+)?x\d+(?:\.\d+)?)$", RegexOptions.Compiled);

        public static string Key(string support, bool framed, string sizeCode)
        {
            var canvas = string.Equals(support, "toile", StringComparison.OrdinalIgnoreCase);
            return $"{(canvas ? Toile : Papier)}{(framed ? "-cadre" : "")}-{SizeCode(sizeCode)}";
        }

        /// <summary>Famille d'une clé (« toile-cadre ») ; la clé elle-même si elle n'est pas reconnue.</summary>
        public static string Family(string tier)
        {
            var m = KeyPattern.Match(tier ?? string.Empty);
            return m.Success ? m.Groups[1].Value : tier ?? string.Empty;
        }

        /// <summary>Taille « 70x50 » d'une clé ; null si la clé n'est pas reconnue.</summary>
        public static string? Size(string tier)
        {
            var m = KeyPattern.Match(tier ?? string.Empty);
            return m.Success ? m.Groups[2].Value : null;
        }

        public static string Label(string tier)
        {
            var size = Size(tier);
            return size == null ? tier : $"{FamilyLabel(Family(tier))} {size.Replace("x", " × ")} cm";
        }

        public static bool IsCanvas(string tier) => tier.StartsWith(Toile, StringComparison.Ordinal);

        /// <summary>Ordre d'affichage : famille, puis grand côté, puis petit côté.</summary>
        public static (int, double, double) SortKey(string tier)
        {
            var size = Size(tier) ?? "0x0";
            var parts = size.Split('x');
            var family = Families.ToList().IndexOf(Family(tier));
            return (family < 0 ? 99 : family, double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture));
        }

        private static readonly Regex SizePattern = new(@"^\s*([\d.]+)\s*x\s*([\d.]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Grand côté (cm) d'un code de taille « 70x50 » ou d'un libellé « 50 x 70 cm » ; null si illisible.</summary>
        public static double? LongestCm(string? size)
        {
            var d = Dimensions(size);
            return d == null ? null : Math.Max(d.Value.A, d.Value.B);
        }

        private static (double A, double B)? Dimensions(string? size)
        {
            var m = SizePattern.Match(size ?? string.Empty);
            if (!m.Success) return null;
            if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)) return null;
            if (!double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)) return null;
            return (a, b);
        }

        /// <summary>« 50 x 70 cm / 20 x 28″ » ou « 50x70 » → « 70x50 » (grand côté d'abord, même forme que PricingEngine.SizeCode) ; texte inchangé si illisible.</summary>
        public static string SizeCode(string label)
        {
            var d = Dimensions(label);
            if (d == null) return label;
            static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
            return $"{N(Math.Max(d.Value.A, d.Value.B))}x{N(Math.Min(d.Value.A, d.Value.B))}";
        }

        /// <summary>Clé d'une ligne de commande (cadre « aucun » ou vide = non encadré) ; null si la taille est illisible.</summary>
        public static string? ForLine(string support, string size, string? frame)
        {
            if (Dimensions(size) == null) return null;
            var framed = !string.IsNullOrWhiteSpace(frame) && !string.Equals(frame, "aucun", StringComparison.OrdinalIgnoreCase);
            return Key(support, framed, size);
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

    /// <summary>
    /// Calcul du prix client à partir du coût et de la règle (pur). TVA sur les frais de port (décision de Min's du
    /// 23/12/2026 16:54) : prix client TTC = règle appliquée au coût HT, × (1 + taux de TVA des réglages de prix), puis
    /// arrondi. Même facteur qu'une œuvre (<c>PricingEngine</c>) : TVA facturée en société, TVA non récupérable sur le
    /// coût fournisseur en franchise. Une ligne « offerte » reste à 0 €.
    /// </summary>
    public static class ShippingPricing
    {
        public static int ClientCents(int costCents, string kind, decimal value, int roundCents, decimal vatRate)
        {
            if (kind == ShippingRuleKinds.Offerte) return 0;
            decimal raw = kind == ShippingRuleKinds.MargePourcent ? costCents * (1 + value / 100m) : costCents + value * 100m;
            if (raw < 0) raw = 0;
            raw *= 1 + vatRate;
            if (roundCents > 0) raw = Math.Ceiling(raw / roundCents) * roundCents;
            return (int)Math.Round(raw, MidpointRounding.AwayFromZero);
        }

        /// <summary>Recalcule les deux prix client TTC d'une ligne (exemplaire en plus : même règle, sans la marge fixe).</summary>
        public static void Reprice(ShippingRate r, decimal vatRate)
        {
            r.PriceCents = ClientCents(r.CostCents, r.RuleKind, r.RuleValue, r.RoundCents, vatRate);
            r.AdditionalPriceCents = r.RuleKind == ShippingRuleKinds.MargeEuros
                ? ClientCents(r.CostAdditionalCents, r.RuleKind, 0, r.RoundCents, vatRate)
                : ClientCents(r.CostAdditionalCents, r.RuleKind, r.RuleValue, r.RoundCents, vatRate);
        }

        /// <summary>
        /// Saisie manuelle d'un prix TTC : elle devient la règle de la ligne (marge HT en euros = prix ÷ (1 + TVA) − coût,
        /// sans arrondi) ; le prix saisi est gardé au centime près.
        /// </summary>
        public static void SetManualPrice(ShippingRate r, int priceCents, decimal vatRate)
        {
            r.RuleKind = ShippingRuleKinds.MargeEuros;
            r.RuleValue = Math.Round((priceCents / (1 + vatRate) - r.CostCents) / 100m, 2, MidpointRounding.AwayFromZero);
            r.RoundCents = 0;
            Reprice(r, vatRate);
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

    /// <summary>
    /// Règle donnée aux NOUVELLES lignes hors UE (réglage Orders:ShippingRates:NonEu…) et taux de TVA appliqué aux frais
    /// de port. Par défaut (décisions de Min's du 23/12/2026 16:54) : coût HT × 1,20 (marge-pourcent 20), TVA en plus
    /// (taux des réglages de prix, 20 % par défaut), arrondi à l'euro supérieur (100 centimes).
    /// </summary>
    public record ShippingDefaults(string NonEuRuleKind, decimal NonEuRuleValue, int NonEuRoundCents, decimal VatRate = ShippingDefaults.StandardVatRate)
    {
        public const decimal StandardVatRate = 0.20m;
        public static readonly ShippingDefaults Standard = new(ShippingRuleKinds.MargePourcent, 20m, 100);
    }

    /// <summary>Plan d'import et application (pur, testé).</summary>
    public static class ShippingImportPlanner
    {
        /// <summary>Au-delà de cette hausse, la mise à jour automatique n'applique pas la ligne.</summary>
        public const decimal MaxAutoIncreasePercent = 20m;

        /// <summary>Au-delà de cette baisse, la ligne passe « à valider » (bouton ET mise à jour automatique) : grille suspecte.</summary>
        public const decimal MaxDecreasePercent = 50m;

        /// <summary>
        /// Délais annoncés des nouvelles lignes (jours ouvrés après expédition). UE et Monaco : 3 à 8 (décision de Min's du
        /// 23/12/2026 12:38) ; hors UE : délais de la grille proposée le 23/12 (modifiables dans l'admin).
        /// </summary>
        public static (int Min, int Max) DefaultDelay(string country) => country switch
        {
            "CH" or "NO" or "GB" => (4, 8),
            // Lot « livraison monde » (24/12/2026) : Europe hors UE comme CH/NO/GB ; les autres pays (Moyen-Orient, Asie,
            // Nouvelle-Zélande, Turquie) prennent 5 à 12 comme l'Australie. Délais PROPOSÉS (Printumo n'en publie pas par
            // pays dans ses grilles) : modifiables dans l'admin avant d'appliquer.
            "AD" or "GI" or "IM" or "IS" or "LI" or "ME" or "SM" => (4, 8),
            "US" or "CA" => (4, 10),
            "AU" => (5, 12),
            _ when EuAndMonaco.Contains(country) => (3, 8),
            _ => (5, 12),
        };

        /// <summary>Raison de mettre une ligne « à valider » quel que soit le déclencheur (null = rien de suspect).</summary>
        public static string? SuspectReason(int? oldCost, int newCost)
        {
            if (newCost <= 0) return "coût à 0 € (grille suspecte)";
            if (oldCost is > 0 && (oldCost.Value - newCost) * 100m / oldCost.Value > MaxDecreasePercent)
                return $"baisse de {Math.Round((oldCost.Value - newCost) * 100m / oldCost.Value, 1).ToString(CultureInfo.InvariantCulture)} % (plus de 50 %)";
            return null;
        }

        public static readonly IReadOnlySet<string> EuAndMonaco = new HashSet<string>(ShippingRules.EuAndMonacoCountries);

        public static List<ShippingPlanLine> Plan(IReadOnlyList<ShippingRate> current, IReadOnlyList<ShippingCost> imported, bool automatic,
            ShippingDefaults? defaults = null)
        {
            var vat = (defaults ?? ShippingDefaults.Standard).VatRate;
            var now = current.ToDictionary(r => (r.Country, r.Tier));
            var next = imported.GroupBy(c => (c.Country, c.Tier)).ToDictionary(g => g.Key, g => g.First());
            var lines = new List<ShippingPlanLine>();
            foreach (var (key, cost) in next.OrderBy(k => k.Key.Country).ThenBy(k => k.Key.Tier))
            {
                if (!now.TryGetValue(key, out var rate))
                {
                    var fresh = NewRate(cost, DateTime.MinValue, "", defaults);
                    var suspect = SuspectReason(null, cost.FirstCents);
                    var holdNew = suspect != null || automatic;
                    lines.Add(new ShippingPlanLine(key.Country, key.Tier, ShippingChangeKind.New, null, cost.FirstCents, null, cost.AdditionalCents,
                        null, fresh.PriceCents, holdNew, suspect ?? (automatic ? "nouveau pays ou taille" : null)));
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
                ShippingPricing.Reprice(probe, vat);
                var increase = rate.CostCents > 0 ? (cost.FirstCents - rate.CostCents) * 100m / rate.CostCents : (cost.FirstCents > 0 ? 100m : 0m);
                var reason = SuspectReason(rate.CostCents, cost.FirstCents)
                    ?? (automatic && increase > MaxAutoIncreasePercent ? $"hausse de {Math.Round(increase, 1).ToString(CultureInfo.InvariantCulture)} % (plus de 20 %)" : null);
                lines.Add(new ShippingPlanLine(key.Country, key.Tier, ShippingChangeKind.Updated, rate.CostCents, cost.FirstCents,
                    rate.CostAdditionalCents, cost.AdditionalCents, rate.PriceCents, probe.PriceCents, reason != null, reason));
            }
            foreach (var rate in current.Where(r => !next.ContainsKey((r.Country, r.Tier)) && r.Enabled).OrderBy(r => r.Country).ThenBy(r => r.Tier))
            {
                lines.Add(new ShippingPlanLine(rate.Country, rate.Tier, ShippingChangeKind.Removed, rate.CostCents, null,
                    rate.CostAdditionalCents, null, rate.PriceCents, null, automatic, automatic ? "retiré par Printumo" : null));
            }
            return lines;
        }

        /// <summary>
        /// Nouvelle ligne : « offerte » dans l'UE et à Monaco ; hors UE, la règle <paramref name="defaults"/> (par défaut
        /// coût HT × 1,20 arrondi à l'euro supérieur, voir <see cref="ShippingDefaults.Standard"/>).
        /// </summary>
        public static ShippingRate NewRate(ShippingCost cost, DateTime at, string actor, ShippingDefaults? defaults = null)
        {
            var d = defaults ?? ShippingDefaults.Standard;
            var eu = EuAndMonaco.Contains(cost.Country);
            var (min, max) = DefaultDelay(cost.Country);
            var rate = new ShippingRate
            {
                Country = cost.Country, Tier = cost.Tier,
                CostCents = cost.FirstCents, CostAdditionalCents = cost.AdditionalCents,
                RuleKind = eu ? ShippingRuleKinds.Offerte : d.NonEuRuleKind, RuleValue = eu ? 0 : d.NonEuRuleValue, RoundCents = eu ? 0 : d.NonEuRoundCents,
                MinDays = min, MaxDays = max, DutiesNotice = !eu,
                Enabled = true, UpdatedAt = at, UpdatedBy = actor,
            };
            ShippingPricing.Reprice(rate, d.VatRate);
            return rate;
        }

        /// <summary>
        /// Applique un plan. Lignes non retenues : appliquées. Lignes retenues (automatique) : mises « à valider » sans
        /// toucher au prix (nouveau pays : créé désactivé). Une ligne « offerte » le reste toujours (la règle n'est jamais changée).
        /// </summary>
        public static (List<ShippingRate> Rates, List<ShippingRateChange> Changes) Apply(IReadOnlyList<ShippingRate> current,
            IReadOnlyList<ShippingPlanLine> plan, DateTime at, string actor, string source, ShippingDefaults? defaults = null)
        {
            var vat = (defaults ?? ShippingDefaults.Standard).VatRate;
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
                        var fresh = NewRate(new ShippingCost(l.Country, l.Tier, l.NewCost ?? 0, l.NewAdditional ?? 0), at, actor, defaults);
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
                            ShippingPricing.Reprice(rate, vat);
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
        public static List<ShippingRateChange> ResolvePending(ShippingRate rate, bool accept, DateTime at, string actor, decimal vatRate)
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
                    ShippingPricing.Reprice(rate, vatRate);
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

    public record ShippingRateQuoteResult(bool Available, long FeeCents, int MinDays, int MaxDays, bool DutiesNotice, string? Error)
    {
        /// <summary>
        /// Motif stable du refus (B010, 24/12/2026) : le site affiche le message dans la langue du client à partir de ce
        /// code ; <see cref="Error"/> reste le texte français (journal, admin). Null si la livraison est possible.
        /// </summary>
        public string? ErrorCode { get; init; }
    }

    /// <summary>Motifs de refus du devis de livraison (<see cref="ShippingRateQuoteResult.ErrorCode"/>), lus par le front.</summary>
    public static class ShippingErrorCodes
    {
        public const string CountryNotServed = "pays-non-livre";
        public const string FormatNotDeliverable = "format-non-livrable";
        public const string MonacoCanvas = "toile-monaco";
    }

    /// <summary>Frais d'une commande à partir des tarifs par pays et palier (pur).</summary>
    public static class ShippingRateQuote
    {
        /// <summary>Pays de l'UE dont les tarifs servent à un autre pays de l'UE sans ligne (B013).</summary>
        public const string ReferenceEuCountry = "FR";

        /// <summary>
        /// Repli B013 : un pays de l'UE (hors France et Monaco) prend les tarifs de la France SEULEMENT s'il n'a aucune ligne,
        /// ou si toutes ses lignes sont désactivées « à valider » (motif en attente : Malte créée par la mise à jour du lundi).
        /// Une ligne active, ou désactivée sans motif en attente (retirée par Printumo puis appliquée, fermée par Min's),
        /// bloque le repli : un pays fermé n'est jamais rouvert (correction Omar du 24/12/2026, cas du Portugal).
        /// </summary>
        public static bool UsesReferenceRates(IEnumerable<ShippingRate> rates, string country)
        {
            var cc = (country ?? string.Empty).Trim().ToUpperInvariant();
            if (cc == "MC" || cc == ReferenceEuCountry || !ShippingImportPlanner.EuAndMonaco.Contains(cc)) return false;
            return rates.Where(r => r.Country == cc).All(r => !r.Enabled && r.PendingReason != null
                && !r.PendingReason.StartsWith("retiré", StringComparison.Ordinal));
        }

        /// <summary>
        /// Pays proposés à la commande : ceux qui ont une ligne active, plus les pays de l'UE qui reçoivent les tarifs de la
        /// France (<see cref="UsesReferenceRates"/>) quand la France a une ligne active. France en tête, puis ordre alphabétique.
        /// Liste vide si aucune ligne active (l'appelant prend alors les zones de la configuration).
        /// </summary>
        public static List<string> DeliverableCountries(IReadOnlyList<ShippingRate> rates)
        {
            var active = rates.Where(r => r.Enabled).Select(r => r.Country).Distinct().ToList();
            if (active.Contains(ReferenceEuCountry))
                active = active.Union(ShippingRules.EuAndMonacoCountries.Where(c => UsesReferenceRates(rates, c))).ToList();
            return active.OrderBy(c => c == ReferenceEuCountry ? 0 : 1).ThenBy(c => c, StringComparer.Ordinal).ToList();
        }

        public const string MonacoCanvasRefusal = "Nous ne livrons pas les toiles à Monaco : choisissez un tirage sur papier ou une autre adresse de livraison.";

        /// <summary>
        /// Frais = prix « 1er exemplaire » du palier le plus cher du panier + prix « exemplaire en plus » de chaque autre
        /// exemplaire. Une ligne sans tarif actif pour le pays = non livrable (message clair), sauf dans l'UE et à Monaco pour
        /// une taille ABSENTE des grilles Printumo (A6 papier, aucune ligne pour aucun pays) : la livraison y est offerte
        /// quel que soit le coût (décision de Min's), donc 0 € et le délai UE ; aucun coût n'est inventé.
        /// </summary>
        public static ShippingRateQuoteResult Quote(IReadOnlyList<ShippingRate> rates, string country, IReadOnlyList<ShippingLine> lines)
        {
            var cc = (country ?? string.Empty).Trim().ToUpperInvariant();
            if (cc == "MC" && lines.Any(l => string.Equals(l.Support, "toile", StringComparison.OrdinalIgnoreCase)))
                return new(false, 0, 0, 0, false, MonacoCanvasRefusal) { ErrorCode = ShippingErrorCodes.MonacoCanvas };
            var byTier = rates.Where(r => r.Country == cc && r.Enabled).ToDictionary(r => r.Tier);
            // B013 (24/12/2026) : Printumo ne livre pas la toile à Malte (absente de son groupe « European Union ») ;
            // le papier oui (« Malta », mêmes coûts que Chypre). Refus clair avant tout calcul, y compris pour une taille de
            // toile absente de toutes les grilles (sinon « offerte dans l'UE » par la règle de l'A6).
            if (cc != "MC" && ShippingRules.PaperOnlyEuAndMonaco.Contains(cc) && lines.Any(l => string.Equals(l.Support, "toile", StringComparison.OrdinalIgnoreCase)))
                return new(false, 0, 0, 0, false, $"Nous ne livrons pas les toiles vers ce pays ({cc}) : choisissez un tirage sur papier ou une autre adresse de livraison.")
                    { ErrorCode = ShippingErrorCodes.FormatNotDeliverable };
            // Un pays de l'UE sans aucune ligne (Malte : non lue avant ce lot), ou dont toutes les lignes sont « à valider »,
            // reçoit les tarifs de la France, PAPIER seulement s'il n'a pas la toile (voir UsesReferenceRates). Aucune
            // ligne n'est écrite. Un pays fermé (lignes désactivées sans motif en attente) reste fermé.
            if (UsesReferenceRates(rates, cc))
                byTier = rates.Where(r => r.Country == ReferenceEuCountry && r.Enabled
                        && !(ShippingRules.PaperOnlyEuAndMonaco.Contains(cc) && ShippingTiers.IsCanvas(r.Tier)))
                    .ToDictionary(r => r.Tier);
            if (byTier.Count == 0)
                return new(false, 0, 0, 0, false, $"Nous ne livrons pas encore ce pays ({cc}).") { ErrorCode = ShippingErrorCodes.CountryNotServed };
            var units = new List<ShippingRate>();
            foreach (var l in lines)
            {
                var tier = ShippingTiers.ForLine(l.Support, l.Size, l.Frame);
                if (tier != null && !byTier.ContainsKey(tier) && ShippingImportPlanner.EuAndMonaco.Contains(cc) && rates.All(r => r.Tier != tier))
                {
                    var (min, max) = ShippingImportPlanner.DefaultDelay(cc);
                    for (var i = 0; i < Math.Max(1, l.Quantity); i++)
                        units.Add(new ShippingRate { Country = cc, Tier = tier, RuleKind = ShippingRuleKinds.Offerte, MinDays = min, MaxDays = max, Enabled = true });
                    continue;
                }
                if (tier == null || !byTier.TryGetValue(tier, out var rate))
                    return new(false, 0, 0, 0, false, $"Ce format ({ShippingTiers.Label(tier ?? l.Size)}) n'est pas livrable vers ce pays ({cc}).")
                        { ErrorCode = ShippingErrorCodes.FormatNotDeliverable };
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
