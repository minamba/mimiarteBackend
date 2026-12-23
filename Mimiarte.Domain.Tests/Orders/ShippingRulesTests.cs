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
        public void France_inchangee_offerte_3_a_7_jours()
        {
            var q = ShippingRules.Quote(Defaults, "fr", 1)!;
            Assert.Equal("FR", q.Zone.Code);
            Assert.True(q.Free);
            Assert.Equal((3, 7), (q.Zone.MinDays, q.Zone.MaxDays));
        }

        [Theory]
        [InlineData("DE", 0, false)]
        [InlineData("AT", 0, false)]
        [InlineData("CH", 1500, true)]
        [InlineData("GB", 1500, true)]
        [InlineData("US", 2500, true)]
        [InlineData("CA", 2500, true)]
        public void Frais_et_mention_douane_par_zone(string country, long fee, bool duties)
        {
            var q = ShippingRules.Quote(Defaults, country, 1)!;
            Assert.Equal(fee, q.FeeCents);
            Assert.Equal(duties, q.Zone.DutiesNotice);
        }

        [Fact]
        public void Exemplaires_suivants_ajoutent_le_supplement()
        {
            Assert.Equal(1500 + 2 * 500, ShippingRules.Quote(Defaults, "CH", 3)!.FeeCents);
            Assert.Equal(2500, ShippingRules.Quote(Defaults, "US", 0)!.FeeCents);   // 0 exemplaire compté comme 1
        }

        [Theory]
        [InlineData("AE")]   // Printumo livre, mais pas de code postal (exigé par Printumo) : à décider par Min's
        [InlineData("NZ")]   // Printumo : formats manquants (toile et papier)
        [InlineData("JP")]   // non livré par Printumo
        [InlineData("")]
        [InlineData(null)]
        public void Pays_non_livres(string? country)
            => Assert.Null(ShippingRules.Quote(Defaults, country, 1));

        [Fact]
        public void Configuration_nettoyee_et_premiere_zone_gagnante()
        {
            var zones = ShippingRules.Effective(new List<ShippingZone>
            {
                new() { Code = " A ", Countries = new() { " fr ", "ch" }, FirstItemCents = -5, MinDays = 5, MaxDays = 2 },
                new() { Code = "B", Countries = new() { "CH" }, FirstItemCents = 999 },
                new() { Code = "vide", Countries = new() },
            });
            Assert.Equal(2, zones.Count);
            Assert.Equal(new[] { "FR", "CH" }, ShippingRules.Countries(zones));
            var q = ShippingRules.Quote(zones, "CH", 1)!;
            Assert.Equal("A", q.Zone.Code);
            Assert.Equal(0, q.FeeCents);
            Assert.Equal(5, q.Zone.MaxDays);
        }

        [Fact]
        public void Tous_les_pays_livres_sont_connus_des_adresses()
        {
            foreach (var c in ShippingRules.Countries(Defaults))
                Assert.True(AddressRules.KnownCountries.ContainsKey(c), c);
            Assert.Equal(33, ShippingRules.Countries(Defaults).Count);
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
