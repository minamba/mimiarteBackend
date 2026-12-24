using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;

namespace Mimiarte.Domain.Tests.Orders
{
    /// <summary>Livraison internationale (23/12/2026) : zones, frais, pays, codes postaux.</summary>
    public class ShippingRulesTests
    {
        private static readonly IReadOnlyList<ShippingZone> Defaults = ShippingRules.Effective(null);

        [Fact]
        public void Sans_configuration_la_grille_par_defaut_s_applique()
            => Assert.Same(ShippingRules.DefaultZones, ShippingRules.Effective(new List<ShippingZone>()));

        [Theory]
        [InlineData("FR")]
        [InlineData("BE")]
        [InlineData("LU")]
        [InlineData("MC")]
        public void Pays_deja_ouverts_restent_offerts(string country)
        {
            var q = ShippingRules.Quote(Defaults, country, 3)!;
            Assert.Equal(0, q.FeeCents);
            Assert.False(q.Zone.DutiesNotice);
        }

        [Fact]
        public void France_offerte_3_a_8_jours()   // décision de Min's du 23/12/2026 12:38 : UE 3 à 8 jours ouvrés
        {
            var q = ShippingRules.Quote(Defaults, "fr", 1)!;
            Assert.Equal("FR", q.Zone.Code);
            Assert.True(q.Free);
            Assert.Equal((3, 8), (q.Zone.MinDays, q.Zone.MaxDays));
            Assert.All(Defaults, z => Assert.Equal((3, 8), (z.MinDays, z.MaxDays)));
        }

        [Theory]
        [InlineData("DE")]
        [InlineData("AT")]
        [InlineData("SK")]
        public void UE_offerte_sans_mention_douane(string country)
        {
            var q = ShippingRules.Quote(Defaults, country, 1)!;
            Assert.Equal(0, q.FeeCents);
            Assert.False(q.Zone.DutiesNotice);
        }

        // Correction Omar du 23/12/2026 : table des tarifs vide (juste après la MEP) = UE et Monaco seulement. Les anciens
        // forfaits (CH/NO/GB 15 €, US/CA 25 €) étaient sous le coût Printumo (jusqu'à 295 € pour une toile 150 × 120 vers les US).
        [Theory]
        [InlineData("CH")]
        [InlineData("NO")]
        [InlineData("GB")]
        [InlineData("US")]
        [InlineData("CA")]
        [InlineData("AU")]
        [InlineData("AE")]
        [InlineData("NZ")]
        [InlineData("JP")]
        [InlineData("")]
        [InlineData(null)]
        public void Hors_UE_jamais_ouvert_par_une_zone(string? country)
            => Assert.Null(ShippingRules.Quote(Defaults, country, 1));

        // B013 (24/12/2026) : Malte est dans l'UE ; Printumo y livre le papier (« Malta », mêmes coûts que Chypre), pas la
        // toile (absente de son groupe « European Union »). La zone l'accepte ; la toile est refusée par CheckoutService
        // (table vide) et par ShippingRateQuote (tarifs) : voir LivraisonMondeTests.
        [Fact]
        public void Malte_offerte_comme_l_UE()
        {
            var q = ShippingRules.Quote(Defaults, "MT", 1)!;
            Assert.Equal("UE", q.Zone.Code);
            Assert.Equal(0, q.FeeCents);
        }

        [Fact]
        public void Zone_configuree_hors_UE_ignoree_premiere_zone_gagnante()
        {
            var zones = ShippingRules.Effective(new List<ShippingZone>
            {
                new() { Code = " A ", Countries = new() { " fr ", "ch", "de" }, FirstItemCents = -5, MinDays = 5, MaxDays = 2 },
                new() { Code = "B", Countries = new() { "DE" }, FirstItemCents = 999 },
                new() { Code = "US", Countries = new() { "US", "CA" }, FirstItemCents = 2500 },   // ignorée entièrement
                new() { Code = "vide", Countries = new() },
            });
            Assert.Equal(2, zones.Count);
            Assert.Equal(new[] { "FR", "DE" }, ShippingRules.Countries(zones));
            Assert.Null(ShippingRules.Quote(zones, "CH", 1));
            Assert.Null(ShippingRules.Quote(zones, "US", 1));
            var q = ShippingRules.Quote(zones, "DE", 1)!;
            Assert.Equal("A", q.Zone.Code);
            Assert.Equal(0, q.FeeCents);
            Assert.Equal(5, q.Zone.MaxDays);
        }

        [Fact]
        public void Tous_les_pays_livres_sont_connus_des_adresses()
        {
            foreach (var c in ShippingRules.AcceptedCountries(Defaults))
                Assert.True(AddressRules.KnownCountries.ContainsKey(c), c);
            Assert.Equal(28, ShippingRules.Countries(Defaults).Count);   // FR + 26 pays de l'UE (Malte comprise, B013) + MC
            Assert.Equal(55, ShippingRules.AcceptedCountries(Defaults).Count);   // + 6 hors UE + 21 pays du lot « livraison monde »
        }

        [Theory]
        [InlineData("FR", "75001", true)]
        [InlineData("FR", "7500", false)]
        [InlineData("BE", "1050", true)]
        [InlineData("DE", "10115", true)]
        [InlineData("DE", "1011", false)]
        [InlineData("AT", "1010", true)]
        [InlineData("CH", "8001", true)]
        [InlineData("CH", "80010", false)]
        [InlineData("GB", "SW1A 1AA", true)]
        [InlineData("GB", "75001", false)]
        [InlineData("US", "10001", true)]
        [InlineData("US", "10001-1234", true)]
        [InlineData("US", "1000", false)]
        [InlineData("CA", "H2X 1Y4", true)]
        [InlineData("CA", "H2X1Y4", true)]
        [InlineData("CA", "12345", false)]
        [InlineData("NL", "1012 AB", true)]
        [InlineData("MC", "98000", true)]
        [InlineData("MC", "75001", false)]
        // Lot « livraison monde » (24/12/2026)
        [InlineData("MT", "VLT 1117", true)]
        [InlineData("MT", "1117", false)]
        [InlineData("AD", "AD500", true)]
        [InlineData("GI", "GX11 1AA", true)]
        [InlineData("IM", "IM1 1AA", true)]
        [InlineData("IS", "101", true)]
        [InlineData("LI", "9490", true)]
        [InlineData("LI", "8001", false)]
        [InlineData("SM", "47890", true)]
        [InlineData("SG", "018956", true)]
        [InlineData("IL", "6100000", true)]
        [InlineData("NZ", "6011", true)]
        [InlineData("TR", "3400", false)]
        [InlineData("AE", "00000", true)]   // pas de code postal aux Émirats : règle générale, aucun format imposé
        public void Code_postal_au_format_du_pays(string country, string postal, bool ok)
            => Assert.Equal(ok, AddressRules.CheckPostalCode(country, postal) == null);

        [Fact]
        public void Message_francais_inchange()
        {
            var a = new CustomerAddress { LastName = "Test", Line1 = "1 rue", PostalCode = "7500", City = "Paris", Country = "FR" };
            Assert.Equal("Code postal invalide (5 chiffres en France).", AddressRules.Normalize(a));
        }

        [Fact]
        public void Code_postal_canadien_saisi_en_minuscules_accepte()
        {
            var a = new CustomerAddress { LastName = "Test", Line1 = "1 rue", PostalCode = "h2x 1y4", City = "Montréal", Country = "ca" };
            Assert.Null(AddressRules.Normalize(a));
            Assert.Equal("H2X 1Y4", a.PostalCode);
        }
    }
}
