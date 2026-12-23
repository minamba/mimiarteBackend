namespace Mimiarte.Domain.Orders
{
    /// <summary>
    /// Zone de livraison (section « Orders:ShippingZones » de la configuration) : pays desservis, frais demandés au
    /// client et délai annoncé. Les montants sont des PARAMÈTRES à valider par Min's (voir <see cref="ShippingRules.DefaultZones"/>).
    /// </summary>
    public class ShippingZone
    {
        /// <summary>Code court et stable (« FR », « UE », « HORS-UE-EUROPE »…).</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Nom lisible en français (traduit par le site).</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>Pays de la zone (ISO 3166-1 alpha-2).</summary>
        public List<string> Countries { get; set; } = new();

        /// <summary>Frais du premier exemplaire de la commande, en centimes TTC (0 = offerte).</summary>
        public int FirstItemCents { get; set; }

        /// <summary>Frais de chaque exemplaire suivant, en centimes TTC.</summary>
        public int AdditionalItemCents { get; set; }

        /// <summary>Délai de livraison annoncé après expédition, en jours ouvrés.</summary>
        public int MinDays { get; set; }
        public int MaxDays { get; set; }

        /// <summary>Hors Union européenne : droits de douane et taxes locales éventuels à la charge du destinataire.</summary>
        public bool DutiesNotice { get; set; }
    }

    /// <summary>Frais et délai d'une livraison vers un pays.</summary>
    public record ShippingQuote(ShippingZone Zone, long FeeCents)
    {
        public bool Free => FeeCents == 0;
    }

    /// <summary>Règles pures de la livraison (testées dans Mimiarte.Domain.Tests).</summary>
    public static class ShippingRules
    {
        /// <summary>Message affiché avant le paiement pour une zone hors UE (choix par défaut, à confirmer par Min's).</summary>
        public const string DutiesText = "Droits de douane et taxes locales éventuels à la charge du destinataire.";

        /// <summary>
        /// Grille proposée (23/12/2026) quand la configuration n'a pas de zones. Pays = ceux que Printumo livre pour les
        /// DEUX supports (toile et papier) d'après sa page publique https://printumo.com/shipping relevée le 23/12/2026,
        /// plus Monaco (déjà ouvert). France, UE et Monaco : offerte, 3 à 7 jours ouvrés (délai des CGV, inchangé). Hors UE :
        /// tarif Printumo « premier exemplaire » des petits et moyens formats, arrondi ; délais de Printumo (3-5 j en moyenne) élargis.
        /// </summary>
        public static IReadOnlyList<ShippingZone> DefaultZones { get; } = new List<ShippingZone>
        {
            new() { Code = "FR", Label = "France métropolitaine", Countries = new() { "FR" }, FirstItemCents = 0, AdditionalItemCents = 0, MinDays = 3, MaxDays = 7 },
            new()
            {
                Code = "UE", Label = "Union européenne et Monaco",
                Countries = new() { "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "GR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MC", "NL", "PL", "PT", "RO", "SE", "SI", "SK" },
                FirstItemCents = 0, AdditionalItemCents = 0, MinDays = 3, MaxDays = 7,
            },
            new() { Code = "EUROPE-HORS-UE", Label = "Suisse, Norvège, Royaume-Uni", Countries = new() { "CH", "NO", "GB" }, FirstItemCents = 1500, AdditionalItemCents = 500, MinDays = 4, MaxDays = 8, DutiesNotice = true },
            new() { Code = "AMERIQUE-DU-NORD", Label = "États-Unis et Canada", Countries = new() { "US", "CA" }, FirstItemCents = 2500, AdditionalItemCents = 1000, MinDays = 4, MaxDays = 10, DutiesNotice = true },
            new() { Code = "OCEANIE", Label = "Australie", Countries = new() { "AU" }, FirstItemCents = 2500, AdditionalItemCents = 1000, MinDays = 5, MaxDays = 12, DutiesNotice = true },
        };

        /// <summary>Zones retenues : celles de la configuration (nettoyées), sinon la grille par défaut.</summary>
        public static IReadOnlyList<ShippingZone> Effective(IEnumerable<ShippingZone>? configured)
        {
            var zones = (configured ?? Enumerable.Empty<ShippingZone>())
                .Where(z => z != null && z.Countries.Count > 0)
                .Select(z => new ShippingZone
                {
                    Code = z.Code.Trim(),
                    Label = z.Label.Trim(),
                    Countries = z.Countries.Select(c => c.Trim().ToUpperInvariant()).Where(c => c.Length == 2).Distinct().ToList(),
                    FirstItemCents = Math.Max(0, z.FirstItemCents),
                    AdditionalItemCents = Math.Max(0, z.AdditionalItemCents),
                    MinDays = Math.Max(0, z.MinDays),
                    MaxDays = Math.Max(Math.Max(0, z.MinDays), z.MaxDays),
                    DutiesNotice = z.DutiesNotice,
                })
                .ToList();
            return zones.Count > 0 ? zones : DefaultZones;
        }

        /// <summary>Tous les pays livrés, dans l'ordre des zones (un pays présent dans deux zones : la première l'emporte).</summary>
        public static IReadOnlyList<string> Countries(IReadOnlyList<ShippingZone> zones)
            => zones.SelectMany(z => z.Countries).Distinct().ToList();

        public static ShippingZone? ZoneFor(IReadOnlyList<ShippingZone> zones, string? country)
        {
            var cc = country?.Trim().ToUpperInvariant();
            return string.IsNullOrEmpty(cc) ? null : zones.FirstOrDefault(z => z.Countries.Contains(cc));
        }

        /// <summary>Frais d'une commande de <paramref name="items"/> exemplaires vers <paramref name="country"/> ; null si non livré.</summary>
        public static ShippingQuote? Quote(IReadOnlyList<ShippingZone> zones, string? country, int items)
        {
            var zone = ZoneFor(zones, country);
            if (zone == null) return null;
            var n = Math.Max(1, items);
            return new ShippingQuote(zone, zone.FirstItemCents + (long)zone.AdditionalItemCents * (n - 1));
        }
    }
}
