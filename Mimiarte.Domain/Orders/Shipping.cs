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
        /// Zones utilisées tant que la table des tarifs par pays (admin « Livraison ») est VIDE, c'est-à-dire juste après la
        /// mise en production : France, UE et Monaco seulement, livraison offerte, 3 à 8 jours ouvrés (décision de Min's du
        /// 23/12/2026 12:38). Correction Omar du 23/12/2026 : aucun pays hors UE n'est ouvert par une zone forfaitaire (les
        /// forfaits 15 € / 25 € étaient sous le coût Printumo, jusqu'à 295 €) ; un pays hors UE ne s'ouvre qu'après un
        /// chargement Printumo appliqué, avec un coût par taille vendue.
        /// </summary>
        public static IReadOnlyList<ShippingZone> DefaultZones { get; } = new List<ShippingZone>
        {
            new() { Code = "FR", Label = "France métropolitaine", Countries = new() { "FR" }, FirstItemCents = 0, AdditionalItemCents = 0, MinDays = 3, MaxDays = 8 },
            new()
            {
                Code = "UE", Label = "Union européenne et Monaco",
                Countries = new() { "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "GR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MC", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK" },
                FirstItemCents = 0, AdditionalItemCents = 0, MinDays = 3, MaxDays = 8,
            },
        };

        /// <summary>
        /// Pays hors UE présents dans les grilles CSV publiques de port Printumo (relevées le 23/12/2026) : ils ne s'ouvrent
        /// qu'avec des tarifs chargés et appliqués dans l'admin (« Charger » puis « Appliquer », clic de Min's). Sert à filtrer
        /// les grilles CSV et à accepter une adresse (c'est le calcul des frais qui refuse un pays sans tarif ou un format
        /// absent de sa grille). Lot « livraison monde » (24/12/2026) : + 21 pays. D'après les 4 grilles :
        /// toile ET papier : AE, NZ (NZ : papier roulé seulement) ; toile seule : BH HK IL KR KW MY OM QA SA SG TH TR ;
        /// papier seul : AD GI IS LI ME SM (encadré ou non), IM (papier roulé seulement).
        /// </summary>
        public static readonly IReadOnlyList<string> NonEuPrintumoCountries = new[]
        {
            "CH", "NO", "GB", "US", "CA", "AU",
            "AD", "AE", "BH", "GI", "HK", "IL", "IM", "IS", "KR", "KW", "LI", "ME", "MY", "NZ", "OM", "QA", "SA", "SG", "SM", "TH", "TR",
        };

        /// <summary>
        /// Pays de l'UE et Monaco où Printumo ne livre PAS la toile (papier seulement) : Monaco (refus propre, voir
        /// ShippingRateQuote.MonacoCanvasRefusal) et Malte (absente du groupe « European Union » des grilles de toile,
        /// relevé du 24/12/2026).
        /// </summary>
        public static readonly IReadOnlyList<string> PaperOnlyEuAndMonaco = new[] { "MC", "MT" };

        /// <summary>Les 27 pays de l'Union européenne et Monaco : livraison offerte (décision de Min's), toujours acceptés.</summary>
        public static readonly IReadOnlyList<string> EuAndMonacoCountries = new[]
        {
            "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT",
            "NL", "PL", "PT", "RO", "SE", "SI", "SK", "MC",
        };

        /// <summary>
        /// Pays acceptés pour une adresse et lus dans les grilles Printumo : pays des zones, TOUS les pays de l'UE et Monaco
        /// (B013 : une configuration de zones qui oublie un pays de l'UE, Malte le 24/12/2026, ne le ferme plus), puis les pays
        /// hors UE de Printumo. Accepter n'est pas ouvrir : hors UE, le calcul des frais refuse tout pays sans tarif appliqué.
        /// </summary>
        public static IReadOnlyList<string> AcceptedCountries(IReadOnlyList<ShippingZone> zones)
            => Countries(zones).Concat(EuAndMonacoCountries).Concat(NonEuPrintumoCountries).Distinct().ToList();

        /// <summary>
        /// Zones retenues : celles de la configuration (nettoyées), sinon la grille par défaut. Les pays hors UE et hors Monaco
        /// d'une zone configurée sont IGNORÉS : hors UE, seuls les tarifs par taille de l'admin font foi.
        /// </summary>
        public static IReadOnlyList<ShippingZone> Effective(IEnumerable<ShippingZone>? configured)
        {
            var zones = (configured ?? Enumerable.Empty<ShippingZone>())
                .Where(z => z != null && z.Countries.Count > 0)
                .Select(z => new ShippingZone
                {
                    Code = z.Code.Trim(),
                    Label = z.Label.Trim(),
                    Countries = z.Countries.Select(c => c.Trim().ToUpperInvariant()).Where(c => c.Length == 2 && ShippingImportPlanner.EuAndMonaco.Contains(c)).Distinct().ToList(),
                    FirstItemCents = Math.Max(0, z.FirstItemCents),
                    AdditionalItemCents = Math.Max(0, z.AdditionalItemCents),
                    MinDays = Math.Max(0, z.MinDays),
                    MaxDays = Math.Max(Math.Max(0, z.MinDays), z.MaxDays),
                    DutiesNotice = z.DutiesNotice,
                })
                .Where(z => z.Countries.Count > 0)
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
