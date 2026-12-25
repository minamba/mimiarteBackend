using Mimiarte.Api.Tests.Exhibitions;
using Mimiarte.Dal.Repositories;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Promotions;

namespace Mimiarte.Api.Tests.Promotions
{
    /// <summary>
    /// Réservation des codes promo sur une VRAIE base PostgreSQL JETABLE (ignoré si MIMIARTE_TEST_PG n'est pas défini) :
    /// deux paiements simultanés du même code ne passent jamais tous les deux quand le code ne peut servir qu'une fois.
    /// </summary>
    public class PromoCodeDatabaseTests : IClassFixture<DisposableDatabase>
    {
        private readonly DisposableDatabase _db;

        public PromoCodeDatabaseTests(DisposableDatabase db) => _db = db;

        private async Task<Order> NewOrderAsync(string email)
        {
            await using var ctx = _db.NewContext();
            return await new OrderRepository(ctx).CreateAsync(new Order
            {
                Email = email, FirstName = "Camille", LastName = "Test", AddressLine1 = "1 rue de l’Essai", PostalCode = "75001",
                City = "Paris", Country = "FR", Currency = "EUR", Status = OrderStatuses.PendingPayment,
                TrackingToken = Guid.NewGuid().ToString("N"), PaymentMode = PaymentModes.Stripe, CreatedAt = DateTime.UtcNow,
                EmailKey = PromoIdentity.EmailKey(email),
            });
        }

        private async Task<PromoCode> NewCodeAsync(int? maxUses)
        {
            await using var ctx = _db.NewContext();
            var code = "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            return (await new PromoCodeRepository(ctx).SaveAsync(new PromoCode(0, code, null, DiscountKinds.Percent, 10m, PromoCodeScopes.Site,
                Array.Empty<string>(), false, false, maxUses, null, null, true)))!;
        }

        private static PromoRedemption Redemption(PromoCode code, Order order, string emailKey, string addressKey)
            => new(0, code.Id, order.Id, order.Number, null, emailKey, addressKey, null, RedemptionStatuses.Reserved, 1090,
                DateTime.UtcNow, null, DateTime.UtcNow.AddHours(2));

        private async Task<string?> ReserveAsync(PromoRedemption r, int? max)
        {
            await using var ctx = _db.NewContext();   // un contexte (une connexion) par paiement
            return await new PromoCodeRepository(ctx).TryReserveAsync(r, max, DateTime.UtcNow);
        }

        [PostgresFact]
        public async Task Deux_paiements_simultanes_un_seul_passe_quand_le_plafond_est_de_un()
        {
            var code = await NewCodeAsync(maxUses: 1);
            var a = await NewOrderAsync("a@exemple.test");
            var b = await NewOrderAsync("b@exemple.test");
            var results = await Task.WhenAll(
                ReserveAsync(Redemption(code, a, "a@exemple.test", "adresse-a"), 1),
                ReserveAsync(Redemption(code, b, "b@exemple.test", "adresse-b"), 1));
            Assert.Single(results, r => r == null);
            Assert.Single(results, r => r == PromoCodeErrors.Exhausted);
        }

        [PostgresFact]
        public async Task Meme_personne_deux_commandes_simultanees_une_seule_reservee()
        {
            var code = await NewCodeAsync(maxUses: null);
            var a = await NewOrderAsync("a@exemple.test");
            var b = await NewOrderAsync("a+bis@exemple.test");
            var results = await Task.WhenAll(
                ReserveAsync(Redemption(code, a, "a@exemple.test", "adresse-a"), null),
                ReserveAsync(Redemption(code, b, "a@exemple.test", "adresse-b"), null));
            Assert.Single(results, r => r == null);
            Assert.Single(results, r => r == PromoCodeErrors.AlreadyUsed);
        }

        [PostgresFact]
        public async Task Liberation_puis_utilisation_et_signalement_de_la_meme_carte()
        {
            var code = await NewCodeAsync(maxUses: null);
            var a = await NewOrderAsync("a@exemple.test");
            var b = await NewOrderAsync("b@exemple.test");
            Assert.Null(await ReserveAsync(Redemption(code, a, "a@exemple.test", "adresse-a"), null));
            await using var ctx = _db.NewContext();
            var repo = new PromoCodeRepository(ctx);
            Assert.True(await repo.ReleaseAsync(a.Id));
            Assert.False(await repo.HasBeenUsedAsync(code.Id, DateTime.UtcNow));
            Assert.Null(await ReserveAsync(Redemption(code, a, "a@exemple.test", "adresse-a"), null));   // re-réservable
            Assert.False((await repo.MarkUsedAsync(a.Id, "fp_1", DateTime.UtcNow))!.Flagged);
            Assert.Null(await ReserveAsync(Redemption(code, b, "b@exemple.test", "adresse-b"), null));
            Assert.True((await repo.MarkUsedAsync(b.Id, "fp_1", DateTime.UtcNow))!.Flagged);   // même carte : signalée
            // Première commande : aucune commande payée dans cette base de test.
            Assert.False(await repo.HasPaidOrderAsync(null, "a@exemple.test", "FR", "75 001",
                PromoIdentity.AddressKey("FR", "75001", "1 rue de l’Essai"), null));
        }
    }
}
