using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Site;
using Moq;

namespace Mimiarte.Api.Tests.Orders
{
    /// <summary>
    /// Règle de Min's (18/12/2026) : en maintenance, le panier reste ouvert mais RIEN ne se paie ni ne part chez le
    /// fabricant, quel que soit le chemin (API directe, administrateur connecté, paiement de test). Hors maintenance :
    /// parcours inchangé. Chaque blocage a son test ; retirer l'appel au garde dans un chemin rend son test ROUGE.
    /// </summary>
    public class PaymentMaintenanceTests
    {
        private static PaymentTestKit Maintenance() => new() { Mode = SiteModes.Maintenance };

        private static void NeverSubmitted(PaymentTestKit kit)
            => kit.Provider.Verify(p => p.SubmitAsync(It.IsAny<FulfillmentOrderRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        // ------------------------------------------------------------------ le garde lui-même

        [Theory]
        [InlineData(SiteModes.Maintenance, true)]
        [InlineData(SiteModes.Open, false)]
        [InlineData(SiteModes.Holiday, false)]      // vacances / avant-première : bloqués ailleurs (CanBuy), pas par ce garde
        [InlineData(SiteModes.Preview, false)]
        public async Task Garde_suspend_seulement_en_maintenance(string mode, bool suspended)
            => Assert.Equal(suspended, await new PaymentTestKit { Mode = mode }.Gate.IsSuspendedAsync());

        [Fact]
        public async Task Garde_sans_mode_enregistre_le_site_est_ouvert()
        {
            var modes = new Mock<ISiteModeRepository>();
            modes.Setup(m => m.GetCurrentAsync()).ReturnsAsync((SiteModeSetting?)null);
            Assert.False(await new SiteModePaymentGate(modes.Object, NullLogger<SiteModePaymentGate>.Instance).IsSuspendedAsync());
        }

        [Fact]
        public async Task Garde_mode_illisible_suspend_par_prudence()
        {
            var modes = new Mock<ISiteModeRepository>();
            modes.Setup(m => m.GetCurrentAsync()).ThrowsAsync(new InvalidOperationException("base injoignable"));
            Assert.True(await new SiteModePaymentGate(modes.Object, NullLogger<SiteModePaymentGate>.Instance).IsSuspendedAsync());
        }

        // ------------------------------------------------------------------ a. session de paiement (POST api/checkout)

        [Fact]
        public async Task Maintenance_admin_connecte_aucune_session_de_paiement()
        {
            var kit = Maintenance();
            var result = await kit.Checkout.CreateAsync(PaymentTestKit.Request(), PaymentTestKit.Admin());

            Assert.Equal(OperationStatus.Conflict, result.Status);
            Assert.Equal(PaymentGateRules.Code, result.Code);
            Assert.Equal(PaymentGateRules.Message, result.Message);
            kit.Orders.Verify(o => o.CreateAsync(It.IsAny<Order>()), Times.Never);
            kit.Payments.Verify(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Maintenance_visiteur_sans_compte_aucune_session_de_paiement()
        {
            var kit = Maintenance();
            var result = await kit.Checkout.CreateAsync(PaymentTestKit.Request(), null);
            Assert.Equal(PaymentGateRules.Code, result.Code);
            kit.Orders.Verify(o => o.CreateAsync(It.IsAny<Order>()), Times.Never);
        }

        [Fact]
        public async Task Hors_maintenance_session_de_paiement_creee_comme_avant()
        {
            var kit = new PaymentTestKit();
            var result = await kit.Checkout.CreateAsync(PaymentTestKit.Request(), null);

            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.Equal("https://checkout.stripe.test/cs_test_1", result.Value!.RedirectUrl);
            Assert.Equal(CheckoutService.ModeStripe, result.Value.PaymentMode);
        }

        [Fact]
        public async Task Controleur_maintenance_repond_409_avec_le_code()
        {
            var kit = Maintenance();
            var controller = new CheckoutController(kit.Checkout, NullLogger<CheckoutController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            var response = Assert.IsType<ConflictObjectResult>(await controller.Create(PaymentTestKit.Request()));
            var json = JsonSerializer.SerializeToElement(response.Value);
            Assert.Equal(PaymentGateRules.Code, json.GetProperty("code").GetString());
        }

        // ------------------------------------------------------------------ e. quote : reste ouvert

        [Fact]
        public async Task Maintenance_quote_reste_ouvert_et_annonce_achat_impossible()
        {
            var kit = Maintenance();
            var quote = JsonSerializer.SerializeToElement(await kit.Checkout.QuoteAsync(new CartQuoteRequest
            {
                Lines = new() { new CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            }));
            Assert.Equal(109m, quote.GetProperty("total").GetDecimal());
            Assert.False(quote.GetProperty("canBuy").GetBoolean());
            Assert.Equal(SiteModes.Maintenance, quote.GetProperty("siteMode").GetString());
        }

        // ------------------------------------------------------------------ b. paiement simulé (test-payment)

        [Fact]
        public async Task Maintenance_paiement_de_test_refuse_et_commande_toujours_en_attente()
        {
            var kit = Maintenance();
            var order = kit.AddOrder(paymentMode: PaymentModes.Test);
            var result = await kit.Checkout.TestPaymentAsync(new TestPaymentRequest { Number = order.Number, Token = order.TrackingToken });

            Assert.Equal(OperationStatus.Conflict, result.Status);
            Assert.Equal(PaymentGateRules.Code, result.Code);
            Assert.Equal(OrderStatuses.PendingPayment, order.Status);
            kit.Orders.Verify(o => o.TryMarkPaidAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<DateTime>()), Times.Never);
            NeverSubmitted(kit);
        }

        [Fact]
        public async Task Hors_maintenance_paiement_de_test_valide_et_envoye_au_fabricant()
        {
            var kit = new PaymentTestKit();
            var order = kit.AddOrder(paymentMode: PaymentModes.Test);
            var result = await kit.Checkout.TestPaymentAsync(new TestPaymentRequest { Number = order.Number, Token = order.TrackingToken });

            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.NotNull(order.PaidAt);
            kit.Provider.Verify(p => p.SubmitAsync(It.IsAny<FulfillmentOrderRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        // ------------------------------------------------------------------ c. validation par l'admin (« Changer le statut »)

        [Fact]
        public async Task Maintenance_admin_ne_peut_pas_valider_une_commande_non_payee()
        {
            var kit = Maintenance();
            var order = kit.AddOrder();
            var result = await kit.Workflow.ChangeStatusAsync(order, OrderStatuses.Confirmed, notifyCustomer: true, author: "admin@mimiarte.test");

            Assert.Equal(OperationStatus.Conflict, result.Status);
            Assert.Equal(PaymentGateRules.Code, result.Code);
            Assert.Equal(OrderStatuses.PendingPayment, order.Status);
            kit.Orders.Verify(o => o.TryMarkPaidAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<DateTime>()), Times.Never);
            NeverSubmitted(kit);
        }

        [Fact]
        public async Task Hors_maintenance_admin_valide_comme_avant()
        {
            var kit = new PaymentTestKit();
            var order = kit.AddOrder();
            var result = await kit.Workflow.ChangeStatusAsync(order, OrderStatuses.Confirmed, notifyCustomer: true, author: "admin@mimiarte.test");
            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.NotNull(order.PaidAt);
        }

        // ------------------------------------------------------------------ c. webhook Stripe : jamais perdu, envoi en attente

        [Fact]
        public async Task Maintenance_webhook_stripe_enregistre_le_paiement_mais_rien_ne_part_chez_le_fabricant()
        {
            var kit = Maintenance();
            var order = kit.AddOrder();
            var outcome = await kit.Workflow.HandlePaymentNotificationAsync(
                new PaymentNotification("evt_1", "checkout.session.completed", order.StripeSessionId, true, "pi_1", order.Number));

            Assert.Equal("commande confirmée", outcome);
            Assert.Equal(OrderStatuses.Confirmed, order.Status);     // paiement réel conservé
            Assert.Equal("pi_1", order.StripePaymentIntentId);
            Assert.Equal(PaymentGateRules.SubmitSuspended, order.Attention);   // état clair pour l'équipe
            kit.Orders.Verify(o => o.RecordWebhookEventAsync(OrderWorkflow.StripeSource, "evt_1", It.IsAny<string?>()), Times.Once);
            NeverSubmitted(kit);
        }

        [Fact]
        public async Task Hors_maintenance_webhook_stripe_envoie_au_fabricant_comme_avant()
        {
            var kit = new PaymentTestKit();
            var order = kit.AddOrder();
            await kit.Workflow.HandlePaymentNotificationAsync(
                new PaymentNotification("evt_2", "checkout.session.completed", order.StripeSessionId, true, "pi_2", order.Number));

            kit.Provider.Verify(p => p.SubmitAsync(It.IsAny<FulfillmentOrderRequest>(), It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal("P-1", order.ProviderOrderId);
        }

        // ------------------------------------------------------------------ d. envoi au fabricant (bouton « Renvoyer »)

        [Fact]
        public async Task Maintenance_renvoi_au_fabricant_refuse()
        {
            var kit = Maintenance();
            var order = kit.AddOrder(OrderStatuses.Confirmed);
            var result = await kit.Workflow.SubmitAsync(order, "admin@mimiarte.test");

            Assert.Equal(OperationStatus.Conflict, result.Status);
            Assert.Equal(PaymentGateRules.Code, result.Code);
            Assert.Equal(PaymentGateRules.SubmitSuspended, order.Attention);
            NeverSubmitted(kit);
        }

        [Fact]
        public async Task Apres_la_maintenance_le_renvoi_part_et_efface_le_point_d_attention()
        {
            var kit = Maintenance();
            var order = kit.AddOrder(OrderStatuses.Confirmed);
            await kit.Workflow.SubmitAsync(order, "admin@mimiarte.test");

            kit.Mode = SiteModes.Open;
            var result = await kit.Workflow.SubmitAsync(order, "admin@mimiarte.test");

            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.Null(order.Attention);
            Assert.Equal("P-1", order.ProviderOrderId);
        }
    }
}
