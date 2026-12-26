using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.Promotions;
using Mimiarte.Api.Tests.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Promotions;
using Mimiarte.Domain.Services;
using Moq;

namespace Mimiarte.Api.Tests.Promotions
{
    /// <summary>
    /// Codes promo (contrat du 24/12/2026) : normalisation anti-abus, éligibilité (chaque code d'erreur), calcul de la remise
    /// (percent, amount, cumulable ou non, plancher 1 €), statut admin, puis le circuit complet panier → commande → Stripe →
    /// paiement (utilisation, empreinte de carte, signalement) → abandon (libération), sur un stockage en mémoire.
    /// </summary>
    public class PromoCodeTests
    {
        private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

        private static PromoCode Code(string kind = DiscountKinds.Percent, decimal value = 10m, string scope = PromoCodeScopes.Site,
            bool stackable = false, IReadOnlyList<string>? keys = null, int? max = null, bool firstOrder = false, bool enabled = true,
            DateTime? starts = null, DateTime? ends = null, string code = "BIENVENUE10", int id = 1)
            => new(id, code, null, kind, value, scope, keys ?? Array.Empty<string>(), stackable, firstOrder, max, starts, ends, enabled);

        private static PromoCodeFacts Facts(int used = 0, int reserved = 0, int? customer = null, bool? usedByPerson = null, bool? paid = null)
            => new(new PromoCodeUsage(used, reserved), customer, usedByPerson, paid);

        private static PromoCodeLine Line(long unit, long? promo = null, int qty = 1, int artwork = 7, int collection = 3)
            => new(artwork, collection, unit, promo, qty);

        // ================================================================== normalisation

        [Theory]
        [InlineData("  Jean.Dupont+promo@GMAIL.com ", "jeandupont@gmail.com")]
        [InlineData("j.e.a.n@googlemail.com", "jean@gmail.com")]
        [InlineData("Jean.Dupont+abc+def@orange.fr", "jean.dupont@orange.fr")]   // points gardés hors gmail
        [InlineData("JEAN@Exemple.FR", "jean@exemple.fr")]
        [InlineData("sansarobase", "sansarobase")]
        public void Cle_d_email_normalisee(string email, string expected)
            => Assert.Equal(expected, PromoIdentity.EmailKey(email));

        [Fact]
        public void Cle_d_adresse_insensible_aux_accents_ponctuation_espaces_et_casse()
        {
            var a = PromoIdentity.AddressKey("FR", "75001", "12, rue de l’Église");
            Assert.Equal(a, PromoIdentity.AddressKey("fr", "75 001", "12 RUE DE L EGLISE"));
            Assert.Equal(a, PromoIdentity.AddressKey(" FR ", "75-001", "12   rue   de l'église."));
            Assert.NotEqual(a, PromoIdentity.AddressKey("FR", "75001", "14 rue de l’Église"));
            Assert.NotEqual(a, PromoIdentity.AddressKey("BE", "75001", "12 rue de l’Église"));
            Assert.Matches("^[0-9a-f]{64}$", a);   // SHA-256 hexadécimal
            Assert.Equal("coeur de lion strasse", PromoIdentity.Text("Cœur-de-Lion Straße"));
        }

        // ================================================================== éligibilité

        [Fact]
        public void Code_inexistant_ou_desactive_PROMO_UNKNOWN()
        {
            Assert.Equal(PromoCodeErrors.Unknown, PromoCodeRules.Check(null, Facts(), Now));
            Assert.Equal(PromoCodeErrors.Unknown, PromoCodeRules.Check(Code(enabled: false), Facts(), Now));
        }

        [Fact]
        public void Dates_PROMO_NOT_STARTED_et_PROMO_EXPIRED()
        {
            Assert.Equal(PromoCodeErrors.NotStarted, PromoCodeRules.Check(Code(starts: Now.AddHours(1)), Facts(), Now));
            Assert.Equal(PromoCodeErrors.Expired, PromoCodeRules.Check(Code(ends: Now), Facts(), Now));
            Assert.Null(PromoCodeRules.Check(Code(starts: Now, ends: Now.AddSeconds(1)), Facts(), Now));
        }

        [Fact]
        public void Plafond_compte_utilisees_et_reservees_PROMO_EXHAUSTED()
        {
            Assert.Equal(PromoCodeErrors.Exhausted, PromoCodeRules.Check(Code(max: 3), Facts(used: 2, reserved: 1), Now));
            Assert.Null(PromoCodeRules.Check(Code(max: 3), Facts(used: 2), Now));
            Assert.Null(PromoCodeRules.Check(Code(max: null), Facts(used: 5000), Now));   // illimité
        }

        [Fact]
        public void Code_client_PROMO_LOGIN_REQUIRED_et_PROMO_NOT_FOR_YOU()
        {
            var c = Code(scope: PromoCodeScopes.Customers, keys: new[] { "12", "40" });
            Assert.Equal(PromoCodeErrors.LoginRequired, PromoCodeRules.Check(c, Facts(), Now));
            Assert.Equal(PromoCodeErrors.NotForYou, PromoCodeRules.Check(c, Facts(customer: 13), Now));
            Assert.Null(PromoCodeRules.Check(c, Facts(customer: 40), Now));
        }

        [Fact]
        public void Une_fois_par_personne_PROMO_ALREADY_USED_et_premiere_commande_PROMO_FIRST_ORDER()
        {
            Assert.Equal(PromoCodeErrors.AlreadyUsed, PromoCodeRules.Check(Code(), Facts(usedByPerson: true), Now));
            Assert.Equal(PromoCodeErrors.FirstOrder, PromoCodeRules.Check(Code(firstOrder: true), Facts(paid: true), Now));
            Assert.Null(PromoCodeRules.Check(Code(firstOrder: false), Facts(paid: true), Now));
            // Au panier (faits inconnus) : contrôles sautés, faits à la commande.
            Assert.Null(PromoCodeRules.Check(Code(firstOrder: true), Facts(usedByPerson: null, paid: null), Now));
        }

        [Fact]
        public void Aucune_ligne_dans_la_portee_PROMO_NOT_APPLICABLE()
        {
            var c = Code(scope: PromoCodeScopes.Collections, keys: new[] { "9" });
            Assert.Equal(PromoCodeErrors.NotApplicable, PromoCodeRules.Evaluate(c, Facts(), new[] { Line(10900, collection: 3) }, Now).ErrorCode);
            var art = Code(scope: PromoCodeScopes.Artworks, keys: new[] { "8" });
            Assert.Equal(PromoCodeErrors.NotApplicable, PromoCodeRules.Evaluate(art, Facts(), new[] { Line(10900, artwork: 7) }, Now).ErrorCode);
        }

        [Fact]
        public void Non_cumulable_et_promo_plus_forte_partout_PROMO_BETTER_OFFER()
        {
            // 109 € remisé de 21,80 € par la promotion ; un code -10 % non cumulable ne remise que 10,90 € : la promo reste.
            var outcome = PromoCodeRules.Evaluate(Code(value: 10m), Facts(), new[] { Line(8720, promo: 2180) }, Now);
            Assert.Equal(PromoCodeErrors.BetterOffer, outcome.ErrorCode);
            Assert.Equal(0, outcome.DiscountCents);
            // Cumulable : il s'ajoute.
            Assert.Null(PromoCodeRules.Evaluate(Code(value: 10m, stackable: true), Facts(), new[] { Line(8720, promo: 2180) }, Now).ErrorCode);
        }

        // ================================================================== calcul

        [Fact]
        public void Pourcentage_cumulable_sur_le_prix_promo_compris()
        {
            var r = PromoCodeRules.Compute(Code(value: 10m, stackable: true), new[] { Line(8720, promo: 2180, qty: 2) }).Single();
            Assert.Equal(872, r.CodeDiscountCents);
            Assert.Equal(7848, r.UnitPriceCents);
            Assert.False(r.RemovePromo);
        }

        [Fact]
        public void Pourcentage_non_cumulable_remplace_la_promo_plus_faible()
        {
            // Base = prix avant promo (8720 + 2180 = 10900) ; 30 % = 3270 > 2180 : la promo est retirée, le code s'applique.
            var outcome = PromoCodeRules.Evaluate(Code(value: 30m), Facts(), new[] { Line(8720, promo: 2180), Line(5000) }, Now);
            Assert.Null(outcome.ErrorCode);
            Assert.Equal(new PromoCodeLineResult(3270, 7630, true), outcome.Lines[0]);
            Assert.Equal(new PromoCodeLineResult(1500, 3500, false), outcome.Lines[1]);
            Assert.Equal(3270 + 1500, outcome.DiscountCents);
        }

        [Fact]
        public void Pourcentage_arrondi_au_centime()
        {
            var r = PromoCodeRules.Compute(Code(value: 12.5m), new[] { Line(3333) }).Single();
            Assert.Equal(417, r.CodeDiscountCents);   // 416,625 → 417
        }

        [Fact]
        public void Montant_reparti_au_prorata_arrondi_vers_le_bas_par_exemplaire()
        {
            // 10 € sur 60 € × 1 et 30 € × 2 (poids 6000 / 6000) : 5,00 € et 2,50 € par exemplaire.
            var outcome = PromoCodeRules.Evaluate(Code(DiscountKinds.Amount, 10m), Facts(), new[] { Line(6000), Line(3000, qty: 2, artwork: 8) }, Now);
            Assert.Equal(500, outcome.Lines[0].CodeDiscountCents);
            Assert.Equal(250, outcome.Lines[1].CodeDiscountCents);
            Assert.Equal(1000, outcome.DiscountCents);

            // 10 € sur trois lignes de 33,33 € : 3,33 € chacune (vers le bas), total 9,99 € ≤ 10 €.
            var thirds = PromoCodeRules.Evaluate(Code(DiscountKinds.Amount, 10m), Facts(),
                new[] { Line(3333), Line(3333, artwork: 8), Line(3333, artwork: 9) }, Now);
            Assert.All(thirds.Lines, l => Assert.Equal(333, l.CodeDiscountCents));
            Assert.Equal(999, thirds.DiscountCents);
        }

        [Fact]
        public void Montant_seulement_sur_les_lignes_de_la_portee()
        {
            var c = Code(DiscountKinds.Amount, 10m, PromoCodeScopes.Artworks, keys: new[] { "8" });
            var outcome = PromoCodeRules.Evaluate(c, Facts(), new[] { Line(6000, artwork: 7), Line(3000, artwork: 8) }, Now);
            Assert.Equal(0, outcome.Lines[0].CodeDiscountCents);
            Assert.Equal(1000, outcome.Lines[1].CodeDiscountCents);
            var col = Code(DiscountKinds.Percent, 10m, PromoCodeScopes.Collections, keys: new[] { "3" });
            var byCollection = PromoCodeRules.Evaluate(col, Facts(), new[] { Line(6000, collection: 3), Line(3000, artwork: 8, collection: 4) }, Now);
            Assert.Equal(600, byCollection.DiscountCents);
        }

        [Fact]
        public void Prix_unitaire_jamais_negatif_100_pourcent_tableau_offert()
        {
            var r = PromoCodeRules.Compute(Code(DiscountKinds.Amount, 50m), new[] { Line(2000) }).Single();
            Assert.Equal(2000, r.CodeDiscountCents);   // remise plus forte que le prix : tableau à 0 €, jamais négatif
            Assert.Equal(0, r.UnitPriceCents);
            var p = PromoCodeRules.Compute(Code(value: 100m), new[] { Line(15000) }).Single();
            Assert.Equal(0, p.UnitPriceCents);
            Assert.Null(PromoCodeRules.Validate(Code(value: 100m)));
            Assert.NotNull(PromoCodeRules.Validate(Code(value: 101m)));
        }

        // ================================================================== admin

        [Fact]
        public void Statut_admin_de_chaque_code()
        {
            Assert.Equal(PromoCodeStatuses.Disabled, PromoCodeRules.Status(Code(enabled: false, ends: Now.AddDays(-1)), PromoCodeUsage.None, Now));
            Assert.Equal(PromoCodeStatuses.Expired, PromoCodeRules.Status(Code(ends: Now.AddDays(-1)), PromoCodeUsage.None, Now));
            Assert.Equal(PromoCodeStatuses.Scheduled, PromoCodeRules.Status(Code(starts: Now.AddDays(1)), PromoCodeUsage.None, Now));
            Assert.Equal(PromoCodeStatuses.Exhausted, PromoCodeRules.Status(Code(max: 2), new PromoCodeUsage(1, 1), Now));
            Assert.Equal(PromoCodeStatuses.Active, PromoCodeRules.Status(Code(max: 2), new PromoCodeUsage(1, 0), Now));
        }

        [Fact]
        public void Saisie_admin_normalisee_et_controlee()
        {
            var c = PromoCodesController.ToCode(0, new PromoCodeBody(" bienvenue10 ", "Accueil", "percent", 10m, "collections",
                new List<string> { " 3 ", "3", "" }, false, true, null, null, null, true));
            Assert.Equal("BIENVENUE10", c.Code);
            Assert.Equal(new[] { "3" }, c.TargetKeys);
            Assert.Null(PromoCodeRules.Validate(c));
            Assert.NotNull(PromoCodeRules.Validate(c with { Code = "AB" }));
            Assert.NotNull(PromoCodeRules.Validate(c with { Code = "BIENVENUE 10" }));
            Assert.NotNull(PromoCodeRules.Validate(c with { Value = 101m }));
            Assert.NotNull(PromoCodeRules.Validate(c with { TargetKeys = new[] { "abc" } }));
            Assert.NotNull(PromoCodeRules.Validate(c with { MaxUses = 0 }));
            Assert.NotNull(PromoCodeRules.Validate(c with { StartsAtUtc = Now, EndsAtUtc = Now }));
            Assert.Empty(PromoCodesController.ToCode(0, new PromoCodeBody("X12", null, "amount", 5m, "site", new List<string> { "3" }, false, false, null, null, null, true)).TargetKeys);
        }

        [Fact]
        public async Task Admin_code_deja_pris_409_et_code_utilise_non_supprimable_409()
        {
            var store = new MemoryPromoCodeStore();
            var controller = Admin(store);
            var body = new PromoCodeBody("BIENVENUE10", null, "percent", 10m, "site", null, false, false, null, null, null, true);
            var created = Assert.IsType<ObjectResult>(await controller.Create(body));
            Assert.Equal(201, created.StatusCode);
            var taken = Assert.IsType<ConflictObjectResult>(await controller.Create(body with { Code = "bienvenue10" }));
            Assert.Equal(PromoCodeErrors.Taken, JsonSerializer.SerializeToElement(taken.Value).GetProperty("code").GetString());

            store.Redemptions.Add(new PromoRedemption(1, 1, 1, "MA-2026-0001", null, "a@b.fr", "k", null, RedemptionStatuses.Used, 1090, Now, Now, Now));
            var used = Assert.IsType<ConflictObjectResult>(await controller.Delete(1));
            Assert.Equal(PromoCodeErrors.Used, JsonSerializer.SerializeToElement(used.Value).GetProperty("code").GetString());

            var list = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await controller.List()).Value);
            var row = list.GetProperty("codes")[0];
            Assert.Equal(1, row.GetProperty("uses").GetInt32());
            Assert.Equal("active", row.GetProperty("status").GetString());
        }

        private static PromoCodesController Admin(IPromoCodeStore store)
            => new(store, new Mock<IPromotionStore>().Object, NullLogger<PromoCodesController>.Instance)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

        // ================================================================== anti force brute

        [Fact]
        public void Plus_de_dix_codes_inconnus_en_dix_minutes_bloque_l_adresse()
        {
            var clock = new FixedClock(Now);
            var limiter = new PromoCodeAttemptLimiter(clock);
            for (var i = 0; i < 10; i++) limiter.RecordUnknown("1.2.3.4", "FAUX" + i);
            limiter.RecordUnknown("1.2.3.4", "FAUX0");   // le même code renvoyé par le panier ne compte qu'une fois
            Assert.True(limiter.IsBlocked("1.2.3.4"));
            Assert.False(limiter.IsBlocked("5.6.7.8"));
            clock.Now = Now.AddMinutes(10).AddSeconds(1);
            Assert.False(limiter.IsBlocked("1.2.3.4"));

            var few = new PromoCodeAttemptLimiter(clock);
            for (var i = 0; i < 9; i++) few.RecordUnknown("1.2.3.4", "FAUX" + i);
            Assert.False(few.IsBlocked("1.2.3.4"));
        }

        // ================================================================== circuit complet

        private static PricedLine Priced(int index = 0, long unit = 10900, long? promo = null, int qty = 1, int artwork = 7, int collection = 3)
            => new(index, new OrderItem
            {
                ArtworkId = artwork, ArtworkSlug = "confluence", ArtworkTitle = "Confluence", Support = "toile", Size = "40x30", Frame = "aucun",
                SizeLabel = "40 × 30 cm", FinishLabel = "Toile · Sans cadre", Quantity = qty, UnitPriceCents = unit,
                PromoOfferId = promo == null ? null : 5, PromoName = promo == null ? null : "Hiver", PromoMention = promo == null ? null : "Offre d’hiver",
                PromoDiscountCents = promo,
            }, null, promo == null ? null : new AppliedDiscount(5, "Offre d’hiver", (unit + promo.Value) / 100m, unit / 100m, null, null, false, "Hiver"), collection);

        private static (PaymentTestKit Kit, MemoryPromoCodeStore Store, List<Order> Sessions) Kit(PromoCode code, Func<PricedLine[]>? lines = null)
        {
            var store = new MemoryPromoCodeStore();
            store.Codes.Add(code);
            var kit = new PaymentTestKit(store, new FixedClock(Now));
            kit.Pricer.Setup(p => p.PriceAsync(It.IsAny<IReadOnlyList<CheckoutLine>>()))
                .ReturnsAsync(() => (IReadOnlyList<PricedLine>)(lines?.Invoke() ?? new[] { Priced() }));
            var sessions = new List<Order>();
            var n = 0;
            kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Order o, string _, string _, string? _, IReadOnlyDictionary<int, string>? _, CancellationToken _) =>
                {
                    sessions.Add(o);
                    n++;
                    return new PaymentSession($"cs_test_{n}", $"https://checkout.stripe.test/cs_test_{n}", Now.AddHours(2));
                });
            return (kit, store, sessions);
        }

        private static CheckoutRequest Request(string code = "bienvenue10", string email = "client@exemple.test", string line1 = "1 rue de l’Essai")
        {
            var r = PaymentTestKit.Request();
            r.PromoCode = code;
            r.Email = email;
            r.AddressLine1 = line1;
            return r;
        }

        [Fact]
        public async Task Panier_commande_et_Stripe_donnent_le_meme_total()
        {
            var (kit, store, sessions) = Kit(Code(value: 10m));
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Lines = PaymentTestKit.Request().Lines, PromoCode = " bienvenue10 ",
            }));
            var promo = quote.GetProperty("promoCode");
            Assert.True(promo.GetProperty("valid").GetBoolean());
            Assert.Equal("BIENVENUE10", promo.GetProperty("code").GetString());
            Assert.Equal(10.90m, promo.GetProperty("discount").GetDecimal());
            Assert.Equal(JsonValueKind.Null, promo.GetProperty("errorCode").ValueKind);
            Assert.Equal(10.90m, quote.GetProperty("lines")[0].GetProperty("codeDiscountUnit").GetDecimal());
            Assert.Equal(98.10m, quote.GetProperty("subtotal").GetDecimal());

            var result = await kit.Checkout.CreateAsync(Request(), null);
            Assert.Equal(OperationStatus.Success, result.Status);
            var order = Assert.Single(sessions);
            Assert.Equal(quote.GetProperty("total").GetDecimal() * 100m, order.TotalCents);   // panier = commande
            Assert.Equal(9810, order.Items[0].UnitPriceCents);                                // = prix unitaire envoyé à Stripe
            Assert.Equal(1090, order.Items[0].CodeDiscountCents);
            Assert.Equal("BIENVENUE10", order.PromoCode);
            Assert.Equal(1090, order.PromoCodeDiscountCents);
            Assert.Equal("client@exemple.test", order.EmailKey);

            var r = Assert.Single(store.Redemptions);
            Assert.Equal(RedemptionStatuses.Reserved, r.Status);
            Assert.Equal(Now.AddHours(2), r.ExpiresAtUtc);   // expire avec la session Stripe
        }

        [Fact]
        public async Task Panier_avec_code_inconnu_repond_quand_meme_et_vue_de_commande_complete()
        {
            var (kit, _, _) = Kit(Code());
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, PromoCode = "NOPE" }));
            Assert.False(quote.GetProperty("promoCode").GetProperty("valid").GetBoolean());
            Assert.Equal(PromoCodeErrors.Unknown, quote.GetProperty("promoCode").GetProperty("errorCode").GetString());
            Assert.Equal(109m, quote.GetProperty("subtotal").GetDecimal());
            Assert.Equal(JsonValueKind.Null, quote.GetProperty("lines")[0].GetProperty("codeDiscountUnit").ValueKind);

            var none = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines }));
            Assert.Equal(JsonValueKind.Null, none.GetProperty("promoCode").ValueKind);

            await kit.Checkout.CreateAsync(Request(), null);
            var view = JsonSerializer.SerializeToElement(Mimiarte.Api.ViewModels.OrderViews.Customer(kit.Store[1], true));
            Assert.Equal("BIENVENUE10", view.GetProperty("promoCode").GetString());
            Assert.Equal(10.90m, view.GetProperty("promoCodeDiscount").GetDecimal());
            Assert.Equal(10.90m, view.GetProperty("items")[0].GetProperty("codeDiscountUnit").GetDecimal());
            var admin = JsonSerializer.SerializeToElement(Mimiarte.Api.ViewModels.OrderViews.Admin(kit.Store[1], null));
            Assert.Equal("BIENVENUE10", admin.GetProperty("promoCode").GetString());
        }

        [Fact]
        public async Task Code_deja_utilise_par_la_personne_refuse_des_le_devis()
        {
            var (kit, store, _) = Kit(Code(value: 10m));
            store.Redemptions.Add(new PromoRedemption(1, store.Codes[0].Id, 99, "MA-1", null, PromoIdentity.EmailKey("camille@example.com"), "",
                null, RedemptionStatuses.Used, 870, DateTime.UtcNow, DateTime.UtcNow, DateTime.UtcNow.AddDays(1)));
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
                { Lines = PaymentTestKit.Request().Lines, PromoCode = "BIENVENUE10", Email = "Camille@Example.com" }));
            Assert.False(quote.GetProperty("promoCode").GetProperty("valid").GetBoolean());
            Assert.Equal(PromoCodeErrors.AlreadyUsed, quote.GetProperty("promoCode").GetProperty("errorCode").GetString());
            // Personne inconnue (ni compte ni e-mail) : rien à vérifier au devis, le contrôle se fait à la commande.
            var anonymous = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
                { Lines = PaymentTestKit.Request().Lines, PromoCode = "BIENVENUE10" }));
            Assert.True(anonymous.GetProperty("promoCode").GetProperty("valid").GetBoolean());
        }

        [Fact]
        public void Code_illimite_par_personne_reste_valable()
        {
            Assert.Null(PromoCodeRules.Check(Code() with { UnlimitedPerPerson = true }, Facts(usedByPerson: true), Now));
        }

        [Fact]
        public async Task Code_illimite_par_personne_accepte_au_devis_et_a_la_commande()
        {
            var (kit, store, _) = Kit(Code(value: 10m) with { UnlimitedPerPerson = true });
            store.Redemptions.Add(new PromoRedemption(1, store.Codes[0].Id, 99, "MA-1", null, PromoIdentity.EmailKey("client@exemple.test"), "",
                null, RedemptionStatuses.Used, 870, DateTime.UtcNow, DateTime.UtcNow, DateTime.UtcNow.AddDays(1)));
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
                { Lines = PaymentTestKit.Request().Lines, PromoCode = "BIENVENUE10", Email = "client@exemple.test" }));
            Assert.True(quote.GetProperty("promoCode").GetProperty("valid").GetBoolean());
            Assert.Equal(OperationStatus.Success, (await kit.Checkout.CreateAsync(Request(email: "client@exemple.test"), null)).Status);
        }

        [Fact]
        public async Task Non_cumulable_plus_fort_retire_la_promo_de_la_ligne()
        {
            var (kit, _, sessions) = Kit(Code(value: 30m), () => new[] { Priced(unit: 8720, promo: 2180) });
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, PromoCode = "BIENVENUE10" }));
            Assert.Equal(JsonValueKind.Null, quote.GetProperty("lines")[0].GetProperty("promoMention").ValueKind);
            Assert.Equal(76.30m, quote.GetProperty("lines")[0].GetProperty("unitPrice").GetDecimal());

            await kit.Checkout.CreateAsync(Request(), null);
            var item = sessions.Single().Items[0];
            Assert.Null(item.PromoOfferId);
            Assert.Null(item.PromoDiscountCents);
            Assert.Equal(3270, item.CodeDiscountCents);
            Assert.Equal(7630, item.UnitPriceCents);
        }

        [Fact]
        public async Task Commande_refusee_400_avec_le_code_PROMO_et_429_apres_trop_d_essais()
        {
            var (kit, _, _) = Kit(Code(value: 10m), () => new[] { Priced(unit: 8720, promo: 2180) });
            var better = await kit.Checkout.CreateAsync(Request(), null);
            Assert.Equal(OperationStatus.Invalid, better.Status);
            Assert.Equal(PromoCodeErrors.BetterOffer, better.Code);
            Assert.Empty(kit.Store);   // aucune commande créée

            for (var i = 0; i < 10; i++)
                Assert.Equal(PromoCodeErrors.Unknown, (await kit.Checkout.CreateAsync(Request(code: "FAUX" + i), null, "9.9.9.9")).Code);
            var blocked = await kit.Checkout.CreateAsync(Request(), null, "9.9.9.9");
            Assert.Equal(OperationStatus.TooManyRequests, blocked.Status);
            Assert.Equal(PromoCodeErrors.TooManyAttempts, blocked.Code);
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, PromoCode = "BIENVENUE10" }, null, "9.9.9.9"));
            Assert.Equal(PromoCodeErrors.TooManyAttempts, quote.GetProperty("promoCode").GetProperty("errorCode").GetString());
            Assert.True(quote.GetProperty("lines")[0].GetProperty("available").GetBoolean());   // le panier marche toujours

            var controller = new CheckoutController(kit.Checkout, NullLogger<CheckoutController>.Instance)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            var bad = Assert.IsType<BadRequestObjectResult>(await controller.Create(Request(code: "INCONNU")));
            var json = JsonSerializer.SerializeToElement(bad.Value);
            Assert.Equal(PromoCodeErrors.Unknown, json.GetProperty("code").GetString());
            Assert.False(string.IsNullOrEmpty(json.GetProperty("message").GetString()));
        }

        [Fact]
        public async Task Paiement_utilise_le_code_puis_meme_personne_refusee_puis_meme_carte_signalee()
        {
            var (kit, store, sessions) = Kit(Code(value: 10m));
            kit.Payments.Setup(p => p.GetCardFingerprintAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("fp_carte_1");

            Assert.Equal(OperationStatus.Success, (await kit.Checkout.CreateAsync(Request(), null)).Status);
            await kit.Workflow.HandlePaymentNotificationAsync(new PaymentNotification("evt_1", "checkout.session.completed", "cs_test_1", true, "pi_1", null));
            var first = Assert.Single(store.Redemptions);
            Assert.Equal(RedemptionStatuses.Used, first.Status);
            Assert.Equal("fp_carte_1", first.CardFingerprint);
            Assert.False(first.Flagged);

            // Même e-mail (variante gmail-like ignorée ici) : refus ; même adresse avec un autre e-mail : refus aussi.
            Assert.Equal(PromoCodeErrors.AlreadyUsed, (await kit.Checkout.CreateAsync(Request(email: "CLIENT@exemple.test"), null)).Code);
            Assert.Equal(PromoCodeErrors.AlreadyUsed, (await kit.Checkout.CreateAsync(Request(email: "autre@exemple.test"), null)).Code);

            // Autre e-mail et autre adresse, mais la MÊME carte au paiement : commande payée, signalée (journal + point d'attention).
            Assert.Equal(OperationStatus.Success, (await kit.Checkout.CreateAsync(Request(email: "autre@exemple.test", line1: "8 avenue Foch"), null)).Status);
            await kit.Workflow.HandlePaymentNotificationAsync(new PaymentNotification("evt_2", "checkout.session.completed", "cs_test_2", true, "pi_2", null));
            var second = store.Redemptions.Last();
            Assert.Equal(RedemptionStatuses.Used, second.Status);
            Assert.True(second.Flagged);
            var order = kit.Store.Values.Single(o => o.StripeSessionId == "cs_test_2");
            Assert.NotNull(order.PaidAt);                          // jamais bloquée : payée, envoyée au fabricant,
            Assert.DoesNotContain(order.Status, new[] { OrderStatuses.Cancelled, OrderStatuses.Refunded });   // pas de remboursement automatique
            Assert.Contains("carte a déjà servi", order.Attention);
            Assert.Contains(order.Events, e => e.Message.Contains("carte a déjà servi"));
        }

        [Fact]
        public async Task Empreinte_illisible_journalisee_sans_bloquer_le_paiement()
        {
            var (kit, store, _) = Kit(Code(value: 10m));
            kit.Payments.Setup(p => p.GetCardFingerprintAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Stripe indisponible"));
            await kit.Checkout.CreateAsync(Request(), null);
            Assert.Equal("commande confirmée", await kit.Workflow.HandlePaymentNotificationAsync(new PaymentNotification("evt_1", "checkout.session.completed", "cs_test_1", true, "pi_1", null)));
            Assert.Equal(RedemptionStatuses.Used, store.Redemptions.Single().Status);
            Assert.Null(store.Redemptions.Single().CardFingerprint);
        }

        [Fact]
        public async Task Session_expiree_libere_le_code_qui_resert_ensuite()
        {
            var (kit, store, _) = Kit(Code(value: 10m, max: 1));
            await kit.Checkout.CreateAsync(Request(), null);
            // Plafond atteint par la réservation : un autre client est refusé pendant le paiement.
            Assert.Equal(PromoCodeErrors.Exhausted, (await kit.Checkout.CreateAsync(Request(email: "b@exemple.test", line1: "2 rue Neuve"), null)).Code);

            await kit.Workflow.HandlePaymentNotificationAsync(new PaymentNotification("evt_x", "checkout.session.expired", "cs_test_1", false, null, null));
            Assert.Equal(RedemptionStatuses.Released, store.Redemptions.Single().Status);
            Assert.Contains(kit.Store[1].Events, e => e.Message.Contains("libéré"));
            Assert.Equal(OperationStatus.Success, (await kit.Checkout.CreateAsync(Request(email: "b@exemple.test", line1: "2 rue Neuve"), null)).Status);
        }

        [Fact]
        public async Task Annulation_par_l_admin_libere_le_code()
        {
            var (kit, store, _) = Kit(Code(value: 10m));
            await kit.Checkout.CreateAsync(Request(), null);
            await kit.Workflow.CancelAsync(kit.Store[1], refund: false, reason: null, author: "admin@mimiarte.test", notifyCustomer: false);
            Assert.Equal(RedemptionStatuses.Released, store.Redemptions.Single().Status);
        }

        [Fact]
        public async Task Premiere_commande_seulement_refusee_si_commande_payee_au_meme_email()
        {
            var (kit, store, _) = Kit(Code(value: 10m, firstOrder: true));
            store.PaidEmails.Add("client@exemple.test");
            Assert.Equal(PromoCodeErrors.FirstOrder, (await kit.Checkout.CreateAsync(Request(email: "Client+x@exemple.test"), null)).Code);
            Assert.Equal(OperationStatus.Success, (await kit.Checkout.CreateAsync(Request(email: "neuf@exemple.test", line1: "3 rue Neuve"), null)).Status);
        }

        [Fact]
        public async Task Code_client_au_panier_demande_la_connexion()
        {
            var (kit, _, _) = Kit(Code(scope: PromoCodeScopes.Customers, keys: new[] { "12" }));
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, PromoCode = "BIENVENUE10" }));
            Assert.Equal(PromoCodeErrors.LoginRequired, quote.GetProperty("promoCode").GetProperty("errorCode").GetString());

            kit.Customers.Setup(c => c.SyncAsync(It.IsAny<CustomerIdentity>())).ReturnsAsync(new Customer { Id = 12, Email = "client@exemple.test" });
            var mine = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest { Lines = PaymentTestKit.Request().Lines, PromoCode = "BIENVENUE10" },
                new CustomerIdentity("u-12", "client@exemple.test", true, "Camille", "Test", null)));
            Assert.True(mine.GetProperty("promoCode").GetProperty("valid").GetBoolean());
        }

        // ================================================================== bandeau des promotions

        private static PromoOffer Offer(int id, bool show = true, Dictionary<string, string>? texts = null, string target = OfferTargets.Site,
            IReadOnlyList<string>? keys = null, bool enabled = true, bool countdown = false, DateTime? ends = null)
            => new(id, "Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, target, keys ?? Array.Empty<string>(), null, ends, enabled, countdown, Now.AddDays(-1),
                null, texts ?? new Dictionary<string, string> { ["fr"] = "−20 % sur tout le site", ["en"] = "20% off" }, show);

        [Fact]
        public void Bandeau_offres_actives_marquees_bandeau_meme_sans_texte_saisi()
        {
            var offers = new[]
            {
                Offer(1), Offer(2, show: false), Offer(3, enabled: false), Offer(4, texts: new()), Offer(5, ends: Now.AddDays(-1)),
            };
            Assert.Equal(new[] { 1, 4 }, PromotionRules.BannerOffers(offers, Now).Select(o => o.Id));
        }

        [Fact]
        public void Bandeau_texte_automatique_reduction_et_cible_traduit()
        {
            var site = Offer(1);
            Assert.Equal("−20 % sur tout le site", AutoBannerText.Build(site, "fr", Array.Empty<string>(), Array.Empty<(string, string?)>()));
            var col = Offer(2, target: OfferTargets.Collections, keys: new[] { "3" });
            Assert.Equal("−20 % sur toute la collection Horizons", AutoBannerText.Build(col, "fr", new[] { "Horizons" }, Array.Empty<(string, string?)>()));
            Assert.Equal("−20 % on the entire Horizons collection", AutoBannerText.Build(col, "en", new[] { "Horizons" }, Array.Empty<(string, string?)>()));
            var art = Offer(3, target: OfferTargets.Artworks, keys: new[] { "7" });
            Assert.Equal("−20 % sur le tableau « Les théiers du Fuji » de la collection Horizons",
                AutoBannerText.Build(art, "fr", Array.Empty<string>(), new (string, string?)[] { ("Les théiers du Fuji", "Horizons") }));
            Assert.Equal("−20 % sur une sélection de tableaux",
                AutoBannerText.Build(art, "fr", Array.Empty<string>(), new (string, string?)[] { ("a", null), ("b", null), ("c", null), ("d", null) }));
            var amount = site with { Kind = DiscountKinds.Amount, Value = 15.5m };
            Assert.Equal("−15,5 € sur tout le site", AutoBannerText.Build(amount, "fr", Array.Empty<string>(), Array.Empty<(string, string?)>()));
        }

        [Fact]
        public void Bandeau_code_promo_texte_automatique_et_jamais_pour_des_clients_precis()
        {
            var welcome = new PromoCode(1, "BIENVENU10", null, DiscountKinds.Percent, 10m, PromoCodeScopes.Site, Array.Empty<string>(),
                false, true, null, null, null, true, ShowInBanner: true);
            Assert.Equal("−10 % sur votre première commande avec le code BIENVENU10", AutoBannerText.BuildCode(welcome, "", "fr"));
            Assert.Equal("−10 % on your first order with code BIENVENU10", AutoBannerText.BuildCode(welcome, "", "en"));
            var winter = welcome with { Code = "HIVER", FirstOrderOnly = false, Scope = PromoCodeScopes.Collections };
            Assert.Equal("−10 % sur toute la collection Horizons avec le code HIVER",
                AutoBannerText.BuildCode(winter, "−10 % sur toute la collection Horizons", "fr"));

            var body = new PromoCodeBody("vip", null, DiscountKinds.Percent, 10m, PromoCodeScopes.Customers, new List<string> { "4" },
                false, false, null, null, null, true, ShowInBanner: true);
            Assert.False(PromoCodesController.ToCode(0, body).ShowInBanner);
            Assert.True(PromoCodesController.ToCode(0, body with { Scope = PromoCodeScopes.Site }).ShowInBanner);
        }

        [Fact]
        public void Bandeau_code_promo_seulement_dans_les_langues_cochees()
        {
            var body = new PromoCodeBody("welcome10", null, DiscountKinds.Percent, 10m, PromoCodeScopes.Site, null,
                false, false, null, null, null, true, ShowInBanner: true, BannerLangs: new List<string> { "EN", "de", "xx", "en" });
            var code = PromoCodesController.ToCode(0, body);
            Assert.Equal(new[] { "en", "de" }, code.BannerLangs);
            Assert.True(code.ShownInBannerFor("en"));
            Assert.False(code.ShownInBannerFor("fr"));
            // Aucune ou toutes cochées : toutes les langues.
            Assert.Empty(PromoCodesController.ToCode(0, body with { BannerLangs = null }).BannerLangs!);
            var all = PromoCodesController.ToCode(0, body with { BannerLangs = new List<string> { "fr", "en", "de", "es", "it", "ar", "zh" } });
            Assert.Empty(all.BannerLangs!);
            Assert.True(all.ShownInBannerFor("zh"));
        }

        [Fact]
        public void Bandeau_texte_saisi_facultatif_140_caracteres_au_plus()
        {
            Assert.Null(PromotionRules.Validate(Offer(1)));
            Assert.Null(PromotionRules.Validate(Offer(1, texts: new())));   // texte automatique
            Assert.Null(PromotionRules.Validate(Offer(1, show: false, texts: new())));
            Assert.NotNull(PromotionRules.Validate(Offer(1, texts: new() { ["fr"] = new string('a', 141) })));
            Assert.NotNull(PromotionRules.Validate(Offer(1, texts: new() { ["fr"] = "ok", ["xx"] = "?" })));

            var body = new PromoOfferBody("Hiver", "Offre d’hiver", DiscountKinds.Percent, 20m, OfferTargets.Collections, new List<string> { "3" }, null, null, true, false,
                null, new Dictionary<string, string?> { ["FR"] = " −20 % Horizons ", ["en"] = " " }, true);
            var offer = PromotionsController.ToOffer(0, body, null, Now);
            Assert.True(offer.ShowInBanner);
            Assert.Equal(new Dictionary<string, string> { ["fr"] = "−20 % Horizons" }, offer.BannerTexts);
            Assert.False(PromotionsController.ToOffer(0, body with { BannerTexts = null, ShowInBanner = null }, null, Now).ShowInBanner);
        }

        [Fact]
        public async Task Bandeau_public_lien_vers_la_collection_ou_le_tableau()
        {
            var store = new Mock<IPromotionStore>();
            var future = DateTime.UtcNow.AddDays(3);
            store.Setup(s => s.ListOffersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[]
            {
                Offer(1, target: OfferTargets.Collections, keys: new[] { "3" }, countdown: true, ends: future),
                Offer(2, target: OfferTargets.Artworks, keys: new[] { "7" }),
                Offer(3, target: OfferTargets.Collections, keys: new[] { "3", "4" }),
            });
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworkByIdAsync(7)).ReturnsAsync(new Artwork { Id = 7, Slug = "lumiere-du-soir", Title = "Lumière du soir", CollectionId = 3, IsPublished = true, CollectionPublished = true });
            var collections = new Mock<ICollectionService>();
            collections.Setup(c => c.GetCollectionByIdAsync(3)).ReturnsAsync(new Collection { Id = 3, Slug = "horizons", Name = "Horizons" });
            var controller = new PromotionsController(store.Object, new Mock<IPromotionPricingLoader>().Object, artworks.Object,
                new Mock<IOfferCalculator>().Object, new Mock<IFileStorageService>().Object, NullLogger<PromotionsController>.Instance,
                new MemoryCache(new MemoryCacheOptions()), new Mock<IPriceHistoryRecorder>().Object, collections.Object)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

            var json = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await controller.Banner("en")).Value);
            var items = json.GetProperty("items");
            Assert.Equal(3, items.GetArrayLength());
            Assert.Equal("−20 % on the entire Horizons collection", items[0].GetProperty("text").GetString());
            Assert.Equal("−20 % on the painting “Lumière du soir” from the Horizons collection", items[1].GetProperty("text").GetString());
            Assert.Equal("/collections/horizons", items[0].GetProperty("link").GetString());
            Assert.Equal("horizons", items[0].GetProperty("collectionSlug").GetString());
            Assert.NotEqual(JsonValueKind.Null, items[0].GetProperty("endsAt").ValueKind);
            Assert.Equal("/artworks/lumiere-du-soir", items[1].GetProperty("link").GetString());
            Assert.Equal("lumiere-du-soir", items[1].GetProperty("artworkSlug").GetString());
            Assert.Equal(JsonValueKind.Null, items[1].GetProperty("endsAt").ValueKind);   // pas de compte à rebours
            Assert.Equal(JsonValueKind.Null, items[2].GetProperty("link").ValueKind);     // plusieurs collections : pas de lien
        }
    }

    /// <summary>Horloge réglable des tests.</summary>
    public sealed class FixedClock : TimeProvider
    {
        public FixedClock(DateTime now) => Now = now;
        public DateTime Now { get; set; }
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Now, DateTimeKind.Utc));
    }

    /// <summary>Stockage des codes en mémoire : mêmes règles que PromoCodeRepository (sans la base).</summary>
    public sealed class MemoryPromoCodeStore : IPromoCodeStore
    {
        public List<PromoCode> Codes { get; } = new();
        public List<PromoRedemption> Redemptions { get; } = new();
        /// <summary>E-mails normalisés ayant déjà une commande payée (première commande).</summary>
        public HashSet<string> PaidEmails { get; } = new();
        private readonly object _gate = new();

        private IEnumerable<PromoRedemption> Live(DateTime now)
            => Redemptions.Where(r => r.Status == RedemptionStatuses.Used || (r.Status == RedemptionStatuses.Reserved && r.ExpiresAtUtc > now));

        private static bool Same(PromoRedemption r, int? customerId, string? emailKey, string? addressKey)
            => (customerId != null && r.CustomerId == customerId) || (!string.IsNullOrEmpty(emailKey) && r.EmailKey == emailKey)
               || (!string.IsNullOrEmpty(addressKey) && r.AddressKey == addressKey);

        public Task<IReadOnlyList<PromoCode>> ListAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PromoCode>>(Codes.ToList());
        public Task<PromoCode?> GetAsync(int id, CancellationToken ct = default) => Task.FromResult(Codes.FirstOrDefault(c => c.Id == id));
        public Task<PromoCode?> GetByCodeAsync(string code, CancellationToken ct = default) => Task.FromResult(Codes.FirstOrDefault(c => c.Code == code));

        public Task<PromoCode?> SaveAsync(PromoCode code, CancellationToken ct = default)
        {
            if (Codes.Any(c => c.Code == code.Code && c.Id != code.Id)) return Task.FromResult<PromoCode?>(null);
            var saved = code.Id == 0 ? code with { Id = Codes.Count == 0 ? 1 : Codes.Max(c => c.Id) + 1 } : code;
            Codes.RemoveAll(c => c.Id == saved.Id);
            Codes.Add(saved);
            return Task.FromResult<PromoCode?>(saved);
        }

        public Task<bool> DeleteAsync(int id, CancellationToken ct = default) => Task.FromResult(Codes.RemoveAll(c => c.Id == id) > 0);

        public Task<IReadOnlyDictionary<int, PromoCodeUsage>> UsageAsync(IReadOnlyCollection<int> codeIds, DateTime nowUtc, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<int, PromoCodeUsage>>(Live(nowUtc).Where(r => codeIds.Contains(r.CodeId)).GroupBy(r => r.CodeId)
                .ToDictionary(g => g.Key, g => new PromoCodeUsage(g.Count(r => r.Status == RedemptionStatuses.Used), g.Count(r => r.Status == RedemptionStatuses.Reserved))));

        public Task<bool> UsedByPersonAsync(int codeId, int? customerId, string? emailKey, string? addressKey, DateTime nowUtc, CancellationToken ct = default)
            => Task.FromResult(Live(nowUtc).Any(r => r.CodeId == codeId && Same(r, customerId, emailKey, addressKey)));

        public Task<bool> HasPaidOrderAsync(int? customerId, string? emailKey, string? country, string? postalCode, string? addressKey, int? excludeOrderId, CancellationToken ct = default)
            => Task.FromResult(emailKey != null && PaidEmails.Contains(emailKey));

        public Task<string?> TryReserveAsync(PromoRedemption redemption, int? maxUses, DateTime nowUtc, CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (maxUses is int max && Live(nowUtc).Count(r => r.CodeId == redemption.CodeId) >= max) return Task.FromResult<string?>(PromoCodeErrors.Exhausted);
                var unlimited = Codes.FirstOrDefault(c => c.Id == redemption.CodeId)?.UnlimitedPerPerson == true;
                if (!unlimited && Live(nowUtc).Any(r => r.CodeId == redemption.CodeId && r.OrderId != redemption.OrderId && Same(r, redemption.CustomerId, redemption.EmailKey, redemption.AddressKey)))
                    return Task.FromResult<string?>(PromoCodeErrors.AlreadyUsed);
                Redemptions.Add(redemption with { Id = Redemptions.Count + 1 });
                return Task.FromResult<string?>(null);
            }
        }

        private void Replace(PromoRedemption old, PromoRedemption updated) => Redemptions[Redemptions.IndexOf(old)] = updated;

        public Task SetExpiryAsync(int orderId, DateTime expiresAtUtc, CancellationToken ct = default)
        {
            foreach (var r in Redemptions.Where(r => r.OrderId == orderId && r.Status == RedemptionStatuses.Reserved).ToList()) Replace(r, r with { ExpiresAtUtc = expiresAtUtc });
            return Task.CompletedTask;
        }

        public Task<PromoRedemption?> MarkUsedAsync(int orderId, string? cardFingerprint, DateTime nowUtc, CancellationToken ct = default)
        {
            var row = Redemptions.LastOrDefault(r => r.OrderId == orderId);
            if (row == null) return Task.FromResult<PromoRedemption?>(null);
            var flagged = cardFingerprint != null && Redemptions.Any(r => r.CodeId == row.CodeId && r.Id != row.Id && r.OrderId != orderId
                && r.Status == RedemptionStatuses.Used && r.CardFingerprint == cardFingerprint);
            var updated = row with { Status = RedemptionStatuses.Used, UsedAtUtc = nowUtc, CardFingerprint = cardFingerprint ?? row.CardFingerprint, Flagged = row.Flagged || flagged };
            Replace(row, updated);
            return Task.FromResult<PromoRedemption?>(updated);
        }

        public Task<bool> ReleaseAsync(int orderId, CancellationToken ct = default)
        {
            var rows = Redemptions.Where(r => r.OrderId == orderId && r.Status != RedemptionStatuses.Released).ToList();
            foreach (var r in rows) Replace(r, r with { Status = RedemptionStatuses.Released });
            return Task.FromResult(rows.Count > 0);
        }

        public Task<bool> HasBeenUsedAsync(int codeId, DateTime nowUtc, CancellationToken ct = default)
            => Task.FromResult(Live(nowUtc).Any(r => r.CodeId == codeId));

        public Task<IReadOnlyList<PromoRedemptionView>> ListRedemptionsAsync(int codeId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PromoRedemptionView>>(Redemptions.Where(r => r.CodeId == codeId)
                .Select(r => new PromoRedemptionView(r.OrderNumber, r.EmailKey, "", r.DiscountCents, r.Status, r.UsedAtUtc ?? r.CreatedAtUtc, r.Flagged)).ToList());
    }
}
