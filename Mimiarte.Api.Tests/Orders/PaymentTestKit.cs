using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Services;
using Mimiarte.Domain.Site;
using Moq;

namespace Mimiarte.Api.Tests.Orders
{
    /// <summary>
    /// Banc d'essai du paiement : vrai CheckoutService, vrai OrderWorkflow, vrai garde (SiteModePaymentGate) sur un
    /// mode du site simulé ; Stripe, fabricant, base et e-mails sont des doublures (aucun appel réel, aucune dépense).
    /// </summary>
    public sealed class PaymentTestKit
    {
        public string Mode { get; set; } = SiteModes.Open;

        public Mock<ISiteModeRepository> ModeRepository { get; } = new();
        public Mock<IOrderRepository> Orders { get; } = new();
        public Mock<IPaymentGateway> Payments { get; } = new();
        public Mock<IFulfillmentProvider> Provider { get; } = new();
        public Mock<IFulfillmentProviderResolver> Providers { get; } = new();
        public Mock<IOrderPricer> Pricer { get; } = new();
        public Mock<ICustomerRepository> Customers { get; } = new();
        public Mock<IArtworkService> Artworks { get; } = new();
        public Mock<IEmailService> Email { get; } = new();
        public Mock<IPrintFileLinkService> Links { get; } = new();
        /// <summary>Fichiers signés (P, M, G) : présents et intacts par défaut (sha256 « sha-{id}-{tranche} »).</summary>
        public Mock<ISignedPrintFileStore> SignedFiles { get; } = new();

        public IPaymentGate Gate { get; }
        public OrderWorkflow Workflow { get; }
        public CheckoutService Checkout { get; }

        /// <summary>Commandes « en base » du banc, par identifiant.</summary>
        public Dictionary<int, Order> Store { get; } = new();

        /// <summary>Réglages Orders lus par le paiement (zones de livraison : vide = grille par défaut).</summary>
        public OrderOptions OrderOptions { get; set; } = new();

        /// <summary>Codes promo (facultatif) : stockage en mémoire branché sur le workflow et le passage de commande.</summary>
        public Mimiarte.Api.Services.Promotions.PromoCodeService? PromoCodes { get; }

        public PaymentTestKit(Mimiarte.Domain.Promotions.IPromoCodeStore? promoCodes = null, TimeProvider? clock = null)
        {
            ModeRepository.Setup(m => m.GetCurrentAsync()).ReturnsAsync(() => new SiteModeSetting { Mode = Mode });
            Gate = new SiteModePaymentGate(ModeRepository.Object, NullLogger<SiteModePaymentGate>.Instance);

            Orders.Setup(o => o.GetByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) => Store.GetValueOrDefault(id));
            Orders.Setup(o => o.GetByTrackingTokenAsync(It.IsAny<string>()))
                .ReturnsAsync((string t) => Store.Values.FirstOrDefault(o => o.TrackingToken == t));
            Orders.Setup(o => o.GetByStripeSessionAsync(It.IsAny<string>()))
                .ReturnsAsync((string s) => Store.Values.FirstOrDefault(o => o.StripeSessionId == s));
            Orders.Setup(o => o.TryMarkPaidAsync(It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<DateTime>()))
                .ReturnsAsync((int id, string? pi, DateTime at) =>
                {
                    var o = Store.GetValueOrDefault(id);
                    if (o == null || o.Status != OrderStatuses.PendingPayment) return false;
                    o.Status = OrderStatuses.Confirmed;
                    o.PaidAt = at;
                    o.StripePaymentIntentId = pi;
                    return true;
                });
            Orders.Setup(o => o.CreateAsync(It.IsAny<Order>())).ReturnsAsync((Order o) =>
            {
                o.Id = Store.Count + 1;
                o.Number = $"MA-2026-{o.Id:0000}";
                Store[o.Id] = o;
                return o;
            });

            Provider.SetupGet(p => p.Name).Returns("printumo");
            Provider.SetupGet(p => p.DisplayName).Returns("Printumo");
            Provider.SetupGet(p => p.IsConfigured).Returns(true);
            Provider.Setup(p => p.SubmitAsync(It.IsAny<FulfillmentOrderRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new FulfillmentSubmitResult("printumo", "P-1", FulfillmentStatus.Accepted, Array.Empty<string>()));
            Providers.SetupGet(p => p.Current).Returns(Provider.Object);
            Providers.Setup(p => p.Get(It.IsAny<string>())).Returns(Provider.Object);

            Artworks.Setup(a => a.GetArtworkByIdAsync(It.IsAny<int>()))
                .ReturnsAsync((int id) => new Artwork { Id = id, Title = "Confluence", PrintFilePath = "hd/confluence.jpg", IsPublished = true,
                    PrintWidth = 4000, PrintHeight = 3000, ImageWidth = 2000, ImageHeight = 1500 });
            Links.Setup(l => l.CreateUrl(It.IsAny<int>(), It.IsAny<TimeSpan>())).Returns("https://api.test/print/lien-signe");
            Links.Setup(l => l.CreateSignedUrl(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<TimeSpan>()))
                .Returns((int id, string t, TimeSpan _) => $"https://api.test/api/print-files/signe/{id}-{t}");
            SignedFiles.Setup(f => f.Verify(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string?>()))
                .Returns((int id, string t, string? _) => (SignedFileState.Ok, new SignedFileEntry(t, $"sha-{id}-{t}", 4000, 3000, 1, DateTime.UtcNow, "sha-hd", "test")));

            Payments.SetupGet(p => p.IsConfigured).Returns(true);
            Payments.Setup(p => p.CreateSessionAsync(It.IsAny<Order>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                    It.IsAny<IReadOnlyDictionary<int, string>?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PaymentSession("cs_test_1", "https://checkout.stripe.test/cs_test_1"));

            Pricer.Setup(p => p.VatFranchiseAsync()).ReturnsAsync(true);
            Pricer.Setup(p => p.PriceAsync(It.IsAny<IReadOnlyList<CheckoutLine>>()))
                .ReturnsAsync((IReadOnlyList<CheckoutLine> lines) => lines.Select((l, i) => new PricedLine(i, Item(), null)).ToList());

            var options = new Mock<IOptionsSnapshot<OrderOptions>>();
            options.SetupGet(o => o.Value).Returns(() => OrderOptions);
            var monitor = new Mock<IOptionsMonitor<OrderOptions>>();
            monitor.SetupGet(o => o.CurrentValue).Returns(new OrderOptions { SiteUrl = "https://site.test" });
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);   // paiement de test possible
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PrintFiles:PublicBaseUrl"] = "https://api.test" })
                .Build();
            var urls = new SiteUrls(config, env.Object, monitor.Object);

            if (promoCodes != null)
                PromoCodes = new Mimiarte.Api.Services.Promotions.PromoCodeService(promoCodes, new Mimiarte.Api.Services.Promotions.PromoCodeAttemptLimiter(clock),
                    NullLogger<Mimiarte.Api.Services.Promotions.PromoCodeService>.Instance, clock);
            Workflow = new OrderWorkflow(Orders.Object, Providers.Object, Links.Object, Artworks.Object, Email.Object, Payments.Object,
                Gate, urls, options.Object, NullLogger<OrderWorkflow>.Instance, signedFiles: SignedFiles.Object, promoCodes: promoCodes);
            Checkout = new CheckoutService(Pricer.Object, Orders.Object, Customers.Object, ModeRepository.Object, Payments.Object, Gate,
                Workflow, urls, options.Object, env.Object, NullLogger<CheckoutService>.Instance, shippingRates: ShippingRates, promoCodes: PromoCodes);
        }

        /// <summary>Tarifs de livraison par pays (vide = zones de la configuration, comme avant).</summary>
        public FakeShippingRateRepository ShippingRates { get; } = new();

        public static OrderItem Item() => new()
        {
            ArtworkId = 7, ArtworkSlug = "confluence", ArtworkTitle = "Confluence", Support = "toile", Size = "40x30", Frame = "aucun",
            SizeLabel = "40 × 30 cm", FinishLabel = "Toile · Sans cadre", Quantity = 1, UnitPriceCents = 10900,
        };

        /// <summary>Commande enregistrée, au statut voulu (en attente de paiement par défaut).</summary>
        public Order AddOrder(string status = OrderStatuses.PendingPayment, string paymentMode = PaymentModes.Stripe)
        {
            var id = Store.Count + 1;
            var order = new Order
            {
                Id = id, Number = $"MA-2026-{id:0000}", TrackingToken = $"jeton-{id}", Status = status, PaymentMode = paymentMode,
                Email = "client@exemple.test", FirstName = "Camille", LastName = "Test", Phone = "06 12 34 56 78",
                AddressLine1 = "1 rue de l’Essai", PostalCode = "75001", City = "Paris", Country = "FR", Language = "fr",
                Currency = "EUR", SubtotalCents = 10900, TotalCents = 10900, StripeSessionId = $"cs_{id}",
                CreatedAt = DateTime.UtcNow, Items = new List<OrderItem> { Item() },
            };
            if (status != OrderStatuses.PendingPayment) order.PaidAt = DateTime.UtcNow;
            Store[id] = order;
            return order;
        }

        /// <summary>Panier complet et valide d'un visiteur (adresse saisie en France).</summary>
        public static Mimiarte.Api.Request.CheckoutRequest Request() => new()
        {
            Lines = new() { new Mimiarte.Api.Request.CheckoutLineRequest { ArtworkId = 7, Support = "toile", Size = "40x30", Frame = "aucun", Quantity = 1 } },
            Email = "client@exemple.test", FirstName = "Camille", LastName = "Test", Phone = "06 12 34 56 78",
            AddressLine1 = "1 rue de l’Essai", PostalCode = "75001", City = "Paris", Country = "FR", AcceptTerms = true, Language = "fr",
        };

        public static CustomerIdentity Admin() => new("admin-1", "admin@mimiarte.test", true, "Min", "Admin", null, null);
    }
}
