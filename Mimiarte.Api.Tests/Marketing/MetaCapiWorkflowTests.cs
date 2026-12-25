using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Tests.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Controllers;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Marketing;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Services.Marketing;
using Moq;

namespace Mimiarte.Api.Tests.Marketing
{
    /// <summary>
    /// Branchement de l'API Conversions sur le paiement : Purchase seulement quand Stripe confirme, avec les valeurs du
    /// pixel ; jamais pour un paiement de test ni un statut changé dans l'admin ; un suivi en panne ne gêne jamais une vente.
    /// CheckoutService et OrderWorkflow sont construits par le conteneur, comme dans Program.cs (constructeur le plus long).
    /// </summary>
    public class MetaCapiWorkflowTests
    {
        private sealed class FakeTracker : IMetaCapiTracker
        {
            public bool Throws { get; init; }
            public List<string> Started { get; } = new();
            public List<MetaPurchase> Paid { get; } = new();
            public bool IsActive => true;
            public bool TrackBrowserEvent(MetaServerEvent e) => true;
            public void CheckoutStarted(string orderKey)
            {
                Started.Add(orderKey);
                if (Throws) throw new InvalidOperationException("suivi en panne");
            }
            public bool PaymentConfirmed(MetaPurchase purchase)
            {
                Paid.Add(purchase);
                return Throws ? throw new InvalidOperationException("suivi en panne") : true;
            }
        }

        private static ServiceProvider Container(PaymentTestKit kit, IMetaCapiTracker? tracker, bool register = true,
            Dictionary<string, string?>? settings = null)
        {
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PrintFiles:PublicBaseUrl"] = "https://api.test",
            }).AddInMemoryCollection(settings ?? new Dictionary<string, string?>()).Build();
            var s = new ServiceCollection();
            s.AddLogging();
            s.AddSingleton<IConfiguration>(config);
            s.AddSingleton(env.Object);
            s.AddSingleton<IHostEnvironment>(env.Object);
            s.Configure<OrderOptions>(o => o.SiteUrl = "https://site.test");
            s.AddSingleton<SiteUrls>();
            s.AddSingleton(kit.Orders.Object);
            s.AddSingleton(kit.Providers.Object);
            s.AddSingleton(kit.Links.Object);
            s.AddSingleton(kit.Artworks.Object);
            s.AddSingleton(kit.Email.Object);
            s.AddSingleton(kit.Payments.Object);
            s.AddSingleton(kit.Gate);
            s.AddSingleton(kit.Pricer.Object);
            s.AddSingleton(kit.Customers.Object);
            s.AddSingleton(kit.ModeRepository.Object);
            s.AddSingleton(kit.SignedFiles.Object);
            if (register) s.AddMetaCapi(config);
            if (tracker != null) s.AddSingleton(tracker);   // le dernier enregistré l'emporte
            s.AddScoped<OrderWorkflow>();
            s.AddScoped<CheckoutService>();
            return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }

        private static (PaymentTestKit Kit, FakeTracker Tracker, OrderWorkflow Workflow, CheckoutService Checkout) Bench(bool throws = false)
        {
            var kit = new PaymentTestKit();
            var tracker = new FakeTracker { Throws = throws };
            var scope = Container(kit, tracker).CreateScope().ServiceProvider;
            return (kit, tracker, scope.GetRequiredService<OrderWorkflow>(), scope.GetRequiredService<CheckoutService>());
        }

        private static PaymentNotification Paid(Order o, string evt = "evt_1")
            => new(evt, "checkout.session.completed", o.StripeSessionId, true, "pi_1", o.Number);

        private static void SubmittedOnce(PaymentTestKit kit)
            => kit.Provider.Verify(p => p.SubmitAsync(It.IsAny<FulfillmentOrderRequest>(), It.IsAny<CancellationToken>()), Times.Once);

        // ------------------------------------------------------------------ paiement confirmé par Stripe

        [Fact]
        public async Task Webhook_paye_un_Purchase_aux_valeurs_du_pixel_puis_rejeu_sans_effet()
        {
            var b = Bench();
            var order = b.Kit.AddOrder();
            order.ShippingCents = 1250;
            order.TotalCents = 23050;
            order.Items = new List<OrderItem> { PaymentTestKit.Item(), PaymentTestKit.Item(), PaymentTestKit.Item() };
            order.Items[1].ArtworkSlug = "Brume-d-Or";
            order.Items[1].Quantity = 2;

            Assert.Equal("commande confirmée", await b.Workflow.HandlePaymentNotificationAsync(Paid(order)));

            var p = Assert.Single(b.Tracker.Paid);
            Assert.Equal(order.Number, p.EventId);          // eventID du pixel = order.number
            Assert.Equal(order.Number, p.OrderId);
            Assert.Equal(230.50m, p.Value);                 // order.total : port compris
            Assert.Equal("EUR", p.Currency);
            Assert.Equal(new[] { "confluence", "brume-d-or" }, p.ContentIds);   // slugs, minuscules, sans doublon
            Assert.Equal(4, p.NumItems);
            Assert.Equal(order.PaidAt!.Value, p.PaidAt.UtcDateTime);
            Assert.False(p.IsTestPayment);
            Assert.Equal("1", p.OrderKey);

            // Rejeu : autre événement Stripe pour la même commande.
            Assert.Equal("déjà payée", await b.Workflow.HandlePaymentNotificationAsync(Paid(order, "evt_2")));
            Assert.Single(b.Tracker.Paid);
            SubmittedOnce(b.Kit);
        }

        [Fact]
        public async Task Relecture_de_la_session_Stripe_un_Purchase()
        {
            var b = Bench();
            var order = b.Kit.AddOrder();
            b.Kit.Payments.Setup(p => p.GetSessionAsync(order.StripeSessionId!, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PaymentSessionState("cs_1", true, false, "pi_9"));

            var after = await b.Workflow.ReconcileAsync(order);
            await b.Workflow.ReconcileAsync(after);

            Assert.Equal(order.Number, Assert.Single(b.Tracker.Paid).EventId);
        }

        [Fact]
        public void Client_adresse_de_facturation_sinon_livraison_et_identifiant()
        {
            var order = new PaymentTestKit().AddOrder();
            var guest = MetaPurchaseFactory.From(order).Customer!;
            Assert.Equal(("Paris", "75001", "FR", "client@exemple.test"), (guest.City, guest.Zip, guest.CountryIso2, guest.ExternalId));
            Assert.Equal(("client@exemple.test", "06 12 34 56 78", "Camille", "Test"), (guest.Email, guest.Phone, guest.FirstName, guest.LastName));

            order.UserId = "compte-7";
            order.BillingAddressLine1 = "2 Musterweg";
            order.BillingCity = "Berlin";
            order.BillingPostalCode = "10115";
            order.BillingCountry = "DE";
            var member = MetaPurchaseFactory.From(order).Customer!;
            Assert.Equal(("Berlin", "10115", "DE", "compte-7"), (member.City, member.Zip, member.CountryIso2, member.ExternalId));
        }

        // ------------------------------------------------------------------ jamais envoyés

        [Fact]
        public async Task Paiement_de_test_aucun_appel()
        {
            var b = Bench();
            var order = b.Kit.AddOrder(paymentMode: PaymentModes.Test);
            var r = await b.Checkout.TestPaymentAsync(new Mimiarte.Api.Request.TestPaymentRequest { Number = order.Number, Token = "jeton-1", Success = true });

            Assert.True(r.Status == OperationStatus.Success);
            SubmittedOnce(b.Kit);   // la suite réelle a bien eu lieu
            Assert.Empty(b.Tracker.Paid);
            Assert.True(MetaPurchaseFactory.From(order).IsTestPayment);   // second verrou, dans le suivi
        }

        [Fact]
        public async Task Statut_change_par_l_admin_aucun_appel()
        {
            var b = Bench();
            var order = b.Kit.AddOrder();   // commande Stripe : seul l'auteur distingue les deux chemins
            var r = await b.Workflow.ChangeStatusAsync(order, OrderStatuses.Confirmed, false, "admin@mimiarte.test");

            Assert.True(r.Status == OperationStatus.Success);
            SubmittedOnce(b.Kit);
            Assert.Empty(b.Tracker.Paid);
        }

        // ------------------------------------------------------------------ suivi en panne : la vente continue

        [Fact]
        public async Task Suivi_en_panne_le_paiement_est_identique()
        {
            var ok = Bench();
            var ko = Bench(throws: true);
            var a = ok.Kit.AddOrder();
            var z = ko.Kit.AddOrder();

            var expected = await ok.Workflow.HandlePaymentNotificationAsync(Paid(a));
            Assert.Equal(expected, await ko.Workflow.HandlePaymentNotificationAsync(Paid(z)));

            Assert.Single(ko.Tracker.Paid);   // il a bien été appelé, et a levé
            Assert.Equal(a.Status, z.Status);
            Assert.Equal(a.ProviderOrderId, z.ProviderOrderId);
            Assert.Equal(a.Attention, z.Attention);
            Assert.Equal(a.Events.Select(e => e.Message), z.Events.Select(e => e.Message));
            SubmittedOnce(ko.Kit);
            ko.Kit.Orders.Verify(o => o.RecordWebhookEventAsync(OrderWorkflow.StripeSource, "evt_1", "checkout.session.completed"), Times.Once);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Session_creee_contexte_garde_une_fois_sous_la_cle_du_Purchase(bool throws)
        {
            var b = Bench(throws);
            var r = await b.Checkout.CreateAsync(PaymentTestKit.Request(), null);

            Assert.True(r.Status == OperationStatus.Success);
            Assert.Equal("https://checkout.stripe.test/cs_test_1", r.Value!.RedirectUrl);
            var key = Assert.Single(b.Tracker.Started);
            var order = Assert.Single(b.Kit.Store.Values);
            Assert.Equal(OrderStatuses.PendingPayment, order.Status);

            await b.Workflow.HandlePaymentNotificationAsync(Paid(order));
            Assert.Equal(key, Assert.Single(b.Tracker.Paid).OrderKey);
        }

        [Fact]
        public async Task Session_Stripe_refusee_ou_paiement_de_test_aucun_contexte()
        {
            var refused = Bench();
            refused.Kit.Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new PaymentException("Stripe indisponible"));
            Assert.False((await refused.Checkout.CreateAsync(PaymentTestKit.Request(), null)).Status == OperationStatus.Success);
            Assert.Empty(refused.Tracker.Started);

            var test = Bench();
            test.Kit.Payments.SetupGet(p => p.IsConfigured).Returns(false);
            Assert.True((await test.Checkout.CreateAsync(PaymentTestKit.Request(), null)).Status == OperationStatus.Success);
            Assert.Empty(test.Tracker.Started);
        }

        // ------------------------------------------------------------------ injection de dépendances

        [Fact]
        public async Task Vrai_suivi_enregistre_par_AddMetaCapi_coupe_par_defaut()
        {
            var kit = new PaymentTestKit();
            await using var root = Container(kit, null);
            using var scope = root.CreateScope();
            var tracker = root.GetRequiredService<IMetaCapiTracker>();
            Assert.IsType<MetaCapiTracker>(tracker);
            Assert.False(tracker.IsActive);

            var order = kit.AddOrder();
            Assert.Equal("commande confirmée", await scope.ServiceProvider.GetRequiredService<OrderWorkflow>().HandlePaymentNotificationAsync(Paid(order)));
            Assert.True((await scope.ServiceProvider.GetRequiredService<CheckoutService>().CreateAsync(PaymentTestKit.Request(), null)).Status == OperationStatus.Success);
        }

        /// <summary>
        /// Du paiement ouvert au Purchase en file, avec le vrai suivi réglé par la configuration : sans la clé
        /// MetaCapi:SendCustomerData (ou à false), aucune donnée client ; elle ne part que si la clé vaut true.
        /// Rien n'est envoyé : le service d'envoi en arrière-plan n'est pas démarré.
        /// </summary>
        [Theory]
        [InlineData(null, false)]
        [InlineData("false", false)]
        [InlineData("true", true)]
        public async Task Purchase_sans_donnees_client_sauf_reglage_explicite(string? sendCustomerData, bool expected)
        {
            var settings = new Dictionary<string, string?>
            {
                ["MetaCapi:Enabled"] = "true",
                ["MetaCapi:DatasetId"] = "1234567890123456",
                ["MetaCapi:AccessToken"] = "jeton-test-01",
            };
            if (sendCustomerData != null) settings["MetaCapi:SendCustomerData"] = sendCustomerData;
            var kit = new PaymentTestKit();
            await using var root = Container(kit, null, settings: settings);
            using var scope = root.CreateScope();

            var http = new DefaultHttpContext();
            http.Request.Headers[MetaVisitorReader.ConsentHeader] = "1";
            http.Request.Headers.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/140.0 Safari/537.36";
            http.Request.Headers["X-Forwarded-For"] = "2001:db8::7";
            http.Connection.RemoteIpAddress = IPAddress.Parse("fd00::2");   // Traefik, réseau local
            root.GetRequiredService<IHttpContextAccessor>().HttpContext = http;

            Assert.True((await scope.ServiceProvider.GetRequiredService<CheckoutService>().CreateAsync(PaymentTestKit.Request(), null)).Status == OperationStatus.Success);
            var order = Assert.Single(kit.Store.Values);
            await scope.ServiceProvider.GetRequiredService<OrderWorkflow>().HandlePaymentNotificationAsync(Paid(order));

            Assert.True(root.GetRequiredService<MetaCapiQueue>().Reader.TryRead(out var e));
            Assert.Equal((MetaCapiEventNames.Purchase, order.Number, "2001:db8::7"), (e!.EventName, e.EventId, e.Visitor.ClientIp));
            Assert.Equal(expected, e.Customer != null);
            var user = MetaCapiPayloadBuilder.Build(e)["user_data"]!.AsObject();
            foreach (var key in new[] { "em", "ph", "fn", "ln", "ct", "zp", "country", "external_id" })
                Assert.Equal(expected, user.ContainsKey(key));
        }

        [Fact]
        public async Task Sans_AddMetaCapi_le_constructeur_d_origine_sert_encore()
        {
            var kit = new PaymentTestKit();
            await using var root = Container(kit, null, register: false);
            using var scope = root.CreateScope();
            var order = kit.AddOrder();
            Assert.Equal("commande confirmée", await scope.ServiceProvider.GetRequiredService<OrderWorkflow>().HandlePaymentNotificationAsync(Paid(order)));
            Assert.NotNull(scope.ServiceProvider.GetRequiredService<CheckoutService>());
        }

        // ------------------------------------------------------------------ POST /api/meta/events, vrai serveur HTTP local

        [Fact]
        public async Task Route_anonyme_202_si_valide_400_sinon()
        {
            // Constructeur « vide » : aucun appsettings lu. API Conversions coupée : rien ne peut partir chez Meta.
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            builder.WebHost.UseKestrelCore().UseUrls("http://[::1]:0");
            builder.Services.AddRouting();
            builder.Services.AddControllers().AddApplicationPart(typeof(MetaEventsController).Assembly);
            builder.Services.AddAuthentication();
            builder.Services.AddAuthorization();
            builder.Services.AddMetaCapi(builder.Configuration);
            await using var app = builder.Build();
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

            var ok = await client.PostAsJsonAsync("/api/meta/events", new { eventName = "AddToCart", eventId = "a-1", contentIds = new[] { "confluence" }, value = 109 });
            Assert.Equal(HttpStatusCode.Accepted, ok.StatusCode);
            var purchase = await client.PostAsJsonAsync("/api/meta/events", new { eventName = "Purchase", eventId = "MA-2026-0001" });
            Assert.Equal(HttpStatusCode.BadRequest, purchase.StatusCode);   // Purchase : serveur seul
            var noId = await client.PostAsJsonAsync("/api/meta/events", new { eventName = "AddToCart" });
            Assert.Equal(HttpStatusCode.BadRequest, noId.StatusCode);
        }
    }
}
