using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;
using Moq;

namespace Mimiarte.Api.Tests.PrintFiles
{
    /// <summary>Clé et fabrique communes : vrai PrintFileLinkService (HMAC réel), clé de test construite à l'exécution.</summary>
    internal static class LinkTestKit
    {
        // Clé de test : 32 fois la même lettre (aucune valeur réelle, rien qui ressemble à un secret).
        internal static readonly string Key = new('k', 32);

        internal static PrintFileLinkService Service()
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PrintFiles:SigningKey"] = Key,
                ["PrintFiles:PublicBaseUrl"] = "https://api.test",
            }).Build();
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);   // la clé est exigée : pas de clé de dev
            return new PrintFileLinkService(config, env.Object, NullLogger<PrintFileLinkService>.Instance);
        }

        /// <summary>Jeton = dernier segment de l'adresse (le Base64Url ne contient pas de « / »).</summary>
        internal static string TokenOf(string url) => url[(url.LastIndexOf('/') + 1)..];

        /// <summary>Signe une charge quelconque avec la clé de test (pour forger un jeton bien signé mais au contenu invalide).</summary>
        internal static string Forge(string payload)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Key));
            return $"{payload}.{WebEncoders.Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)))}";
        }

        /// <summary>Change le dernier caractère de la signature.</summary>
        internal static string Tamper(string token) => token[..^1] + (token[^1] == 'A' ? 'B' : 'A');

        internal static long In(int seconds) => DateTimeOffset.UtcNow.AddSeconds(seconds).ToUnixTimeSeconds();
    }

    /// <summary>Service des liens signés : chaque garde du jeton de fichier signé, sur le vrai HMAC.</summary>
    public class PrintFileLinkServiceTests
    {
        private readonly PrintFileLinkService _links = LinkTestKit.Service();

        [Fact]
        public void Jeton_signe_valide_donne_l_oeuvre_et_la_tranche()
        {
            var url = _links.CreateSignedUrl(7, "M", TimeSpan.FromDays(14));
            Assert.StartsWith("https://api.test/api/print-files/signe/7-M.", url);
            Assert.Equal((7, "M"), _links.ValidateSigned(LinkTestKit.TokenOf(url)));
        }

        [Fact]
        public void Signature_modifiee_refusee()
        {
            var jeton = LinkTestKit.TokenOf(_links.CreateSignedUrl(7, "M", TimeSpan.FromDays(14)));
            Assert.Null(_links.ValidateSigned(LinkTestKit.Tamper(jeton)));
        }

        [Fact]
        public void Charge_modifiee_sous_la_meme_signature_refusee()
        {
            var jeton = LinkTestKit.TokenOf(_links.CreateSignedUrl(7, "M", TimeSpan.FromDays(14)));
            Assert.Null(_links.ValidateSigned(jeton.Replace("7-M.", "8-M.")));   // autre œuvre
            Assert.Null(_links.ValidateSigned(jeton.Replace("7-M.", "7-G.")));   // autre tranche
        }

        [Fact]
        public void Jeton_expire_refuse_meme_bien_signe()
        {
            Assert.Null(_links.ValidateSigned(LinkTestKit.TokenOf(_links.CreateSignedUrl(7, "M", TimeSpan.FromSeconds(-5)))));
            Assert.Null(_links.ValidateSigned(LinkTestKit.Forge($"7-M.{LinkTestKit.In(-60)}")));
            Assert.Equal((7, "M"), _links.ValidateSigned(LinkTestKit.Forge($"7-M.{LinkTestKit.In(60)}")));   // témoin : la forge est juste
        }

        [Fact]
        public void Jeton_HD_refuse_comme_jeton_signe_et_inversement()
        {
            var hd = LinkTestKit.TokenOf(_links.CreateUrl(7, TimeSpan.FromDays(14)));
            var signed = LinkTestKit.TokenOf(_links.CreateSignedUrl(7, "G", TimeSpan.FromDays(14)));
            Assert.Equal(7, _links.Validate(hd));                // témoins : chacun vaut sur SA route
            Assert.Equal((7, "G"), _links.ValidateSigned(signed));
            Assert.Null(_links.ValidateSigned(hd));
            Assert.Null(_links.Validate(signed));
        }

        [Theory]
        [InlineData("X")]
        [InlineData("g")]
        [InlineData("")]
        [InlineData("MG")]
        public void Tranche_invalide_refusee_meme_bien_signee(string tranche)
        {
            Assert.Null(_links.ValidateSigned(LinkTestKit.Forge($"7-{tranche}.{LinkTestKit.In(3600)}")));
            Assert.Throws<ArgumentException>(() => _links.CreateSignedUrl(7, tranche, TimeSpan.FromDays(1)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("n-importe-quoi")]
        [InlineData("7-M.123")]
        [InlineData("7-M-G.123.abc")]
        public void Jeton_mal_forme_refuse(string token) => Assert.Null(_links.ValidateSigned(token));
    }

    /// <summary>
    /// Route publique des fichiers signés (sans connexion, fichiers pleine définition) : vrai service de liens, vrai
    /// magasin sur un dossier temporaire, HD simulé en mémoire. Toute anomalie = 404, jamais le fichier.
    /// </summary>
    public sealed class PrintFilesControllerTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "mimiarte-lien-" + Guid.NewGuid().ToString("N"));
        private readonly PrintFileLinkService _links = LinkTestKit.Service();
        private readonly SignedPrintFileStore _store;
        private readonly Mock<IPrintFileStorage> _hd = new();
        private readonly Mock<IArtworkService> _artworks = new();
        private byte[] _hdBytes = Encoding.ASCII.GetBytes("HD non signé, version 1");

        public PrintFilesControllerTests()
        {
            _store = new SignedPrintFileStore(_root, NullLogger<SignedPrintFileStore>.Instance);
            _artworks.Setup(a => a.GetArtworkByIdAsync(7))
                .ReturnsAsync(new Artwork { Id = 7, Slug = "confluence", Title = "Confluence", PrintFilePath = "print/hd.jpg" });
            _hd.Setup(h => h.Open("print/hd.jpg")).Returns(() => (new MemoryStream(_hdBytes), "image/jpeg"));
            Put("M", "fichier signé M");
        }

        public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

        /// <summary>Dépose une tranche tirée du HD actuel (source = sha256 du HD).</summary>
        private void Put(string tranche, string content)
        {
            var tmp = _store.NewTempPath(7);
            File.WriteAllText(tmp, content);
            _store.Commit(7, tmp, new SignedFileEntry(tranche, ISignedPrintFileStore.Sha256Of(tmp), 1, 1, content.Length, DateTime.UtcNow, Sha(_hdBytes), "test"));
        }

        private PrintFilesController Controller() => new(_links, _hd.Object, _artworks.Object, NullLogger<PrintFilesController>.Instance, _store)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        private string SignedToken(string tranche = "M", int seconds = 3600) =>
            LinkTestKit.TokenOf(_links.CreateSignedUrl(7, tranche, TimeSpan.FromSeconds(seconds)));

        [Fact]
        public async Task Jeton_valide_sert_le_fichier_signe_de_la_tranche()
        {
            var controller = Controller();
            var r = Assert.IsType<PhysicalFileResult>(await controller.DownloadSigned(SignedToken()));
            Assert.Equal(_store.PathOf(7, "M"), r.FileName);
            Assert.Equal(("image/jpeg", "confluence-signe-M.jpg"), (r.ContentType, r.FileDownloadName));
            Assert.Equal("private, no-store", controller.Response.Headers.CacheControl.ToString());
            Assert.Equal("noindex, nofollow", controller.Response.Headers["X-Robots-Tag"].ToString());
        }

        [Fact]
        public async Task Signature_modifiee_404()
            => Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(LinkTestKit.Tamper(SignedToken())));

        [Fact]
        public async Task Jeton_expire_404()
        {
            Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(SignedToken(seconds: -5)));
            Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(LinkTestKit.Forge($"7-M.{LinkTestKit.In(-60)}")));
        }

        [Fact]
        public async Task Jeton_HD_sur_la_route_signe_404()
        {
            foreach (var t in new[] { "P", "G" }) Put(t, $"fichier signé {t}");   // toutes les tranches présentes : le 404 vient du jeton seul
            var hd = LinkTestKit.TokenOf(_links.CreateUrl(7, TimeSpan.FromHours(1)));
            Assert.IsType<FileStreamResult>(await Controller().Download(hd));          // témoin : le jeton HD vaut sur sa route
            Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(hd));
        }

        [Fact]
        public async Task Jeton_signe_sur_la_route_HD_404()
        {
            var signed = SignedToken();
            Assert.IsType<PhysicalFileResult>(await Controller().DownloadSigned(signed));   // témoin
            Assert.IsType<NotFoundResult>(await Controller().Download(signed));
        }

        [Theory]
        [InlineData("X")]
        [InlineData("m")]
        public async Task Tranche_invalide_404(string tranche)
            => Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(LinkTestKit.Forge($"7-{tranche}.{LinkTestKit.In(3600)}")));

        [Fact]
        public async Task Tranche_valide_mais_non_deposee_404()
            => Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(SignedToken("G")));

        [Fact]
        public async Task Fichier_altere_par_rapport_au_manifeste_404()
        {
            File.WriteAllText(_store.PathOf(7, "M")!, "fichier remplacé à la main");
            Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(SignedToken()));
        }

        [Fact]
        public async Task HD_remplace_sous_le_meme_nom_fichier_signe_de_l_ancien_HD_404()
        {
            _hdBytes = Encoding.ASCII.GetBytes("HD non signé, version 2");   // même PrintFilePath, autre contenu
            Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(SignedToken()));
        }

        [Fact]
        public async Task HD_absent_404()
        {
            _hd.Setup(h => h.Open("print/hd.jpg")).Returns(((Stream, string)?)null);
            Assert.IsType<NotFoundResult>(await Controller().DownloadSigned(SignedToken()));
        }
    }
    /// <summary>Production : l'injection de dépendances fournit bien le stockage du HD à OrderWorkflow (sinon aucune commande ne partirait).</summary>
    public class OrderWorkflowInjectionTests
    {
        [Fact]
        public void Le_conteneur_injecte_le_stockage_HD_et_le_magasin_signe()
        {
            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            void Mock<T>() where T : class => Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, new Mock<T>().Object);
            Mock<Mimiarte.Domain.Repositories.IOrderRepository>();
            Mock<Mimiarte.Domain.Fulfillment.IFulfillmentProviderResolver>();
            Mock<IPrintFileLinkService>();
            Mock<IArtworkService>();
            Mock<Mimiarte.Api.Services.IEmailService>();
            Mock<Mimiarte.Api.Services.Orders.IPaymentGateway>();
            Mock<Mimiarte.Api.Services.Orders.IPaymentGate>();
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, env.Object);
            var monitor = new Mock<Microsoft.Extensions.Options.IOptionsMonitor<Mimiarte.Api.Services.Orders.OrderOptions>>();
            monitor.SetupGet(m => m.CurrentValue).Returns(new Mimiarte.Api.Services.Orders.OrderOptions { SiteUrl = "https://site.test" });
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, monitor.Object);
            Mock<Microsoft.Extensions.Options.IOptionsSnapshot<Mimiarte.Api.Services.Orders.OrderOptions>>();
            Mock<IPrintFileStorage>();
            Mock<ISignedPrintFileStore>();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IConfiguration>(services, new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PrintFiles:PublicBaseUrl"] = "https://api.test" }).Build());
            Microsoft.Extensions.DependencyInjection.LoggingServiceCollectionExtensions.AddLogging(services);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<Mimiarte.Api.Services.Orders.SiteUrls>(services);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<Mimiarte.Api.Services.Orders.OrderWorkflow>(services);

            using var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
            var workflow = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Mimiarte.Api.Services.Orders.OrderWorkflow>(provider);

            object? Field(string name) => typeof(Mimiarte.Api.Services.Orders.OrderWorkflow)
                .GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(workflow);
            Assert.NotNull(Field("_printFiles"));
            Assert.NotNull(Field("_signedFiles"));
        }
    }
}
