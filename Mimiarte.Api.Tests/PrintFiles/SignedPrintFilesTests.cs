using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Builders.impl;
using Mimiarte.Api.Services;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Security;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.Services.PrintFiles;
using Mimiarte.Api.Tests.Orders;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Orders;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;
using Mimiarte.Security;
using Moq;
using SkiaSharp;

namespace Mimiarte.Api.Tests.PrintFiles
{
    /// <summary>Lot B : chaque ligne part avec le fichier signé de SA tranche ; jamais de repli sur le HD non signé.</summary>
    public class SignedSubmitTests
    {
        private static OrderItem Line(string size, int artworkId = 7) => new()
        {
            ArtworkId = artworkId, ArtworkSlug = "confluence", ArtworkTitle = "Confluence", Support = "toile", Size = size, Frame = "aucun",
            SizeLabel = size, FinishLabel = "Toile", Quantity = 1, UnitPriceCents = 10900,
        };

        private static (PaymentTestKit Kit, Order Order) ThreeLines()
        {
            var kit = new PaymentTestKit();
            var order = kit.AddOrder(OrderStatuses.Confirmed);
            order.Items = new List<OrderItem> { Line("25x20"), Line("65x50"), Line("70x55") };   // 254, 635, 711 mm de large : P, M, G
            return (kit, order);
        }

        [Fact]
        public async Task Trois_lignes_P_M_G_partent_avec_trois_fichiers_differents_de_la_bonne_tranche()
        {
            var (kit, order) = ThreeLines();
            FulfillmentOrderRequest? sent = null;
            kit.Provider.Setup(p => p.SubmitAsync(It.IsAny<FulfillmentOrderRequest>(), It.IsAny<CancellationToken>()))
                .Callback((FulfillmentOrderRequest r, CancellationToken _) => sent = r)
                .ReturnsAsync(new FulfillmentSubmitResult("printumo", "P-1", FulfillmentStatus.Accepted, Array.Empty<string>()));

            var result = await kit.Workflow.SubmitAsync(order, "admin@mimiarte.test");

            Assert.Equal(OperationStatus.Success, result.Status);
            Assert.NotNull(sent);
            Assert.Equal(new[] { "https://api.test/api/print-files/signe/7-P", "https://api.test/api/print-files/signe/7-M", "https://api.test/api/print-files/signe/7-G" },
                sent!.Items.Select(i => i.ImageUrl));
            kit.Links.Verify(l => l.CreateUrl(It.IsAny<int>(), It.IsAny<TimeSpan>()), Times.Never);   // jamais le HD non signé
            Assert.Contains(order.Events, e => e.Message.Contains("fichier signé G, sha256 sha-7-G"));
            Assert.Contains(order.Events, e => e.Message.Contains("fichier signé P, sha256 sha-7-P"));
        }

        [Theory]
        [InlineData(SignedFileState.Missing, "Fichier signé G manquant pour « Confluence » : déposez-le, puis Renvoyer au fabricant.")]
        [InlineData(SignedFileState.Altered, "Fichier signé G altéré pour « Confluence »")]
        [InlineData(SignedFileState.Obsolete, "Fichier signé G tiré d’un ancien HD pour « Confluence »")]
        public async Task Tranche_absente_ou_alteree_rien_ne_part_point_d_attention_statut_inchange(SignedFileState state, string attention)
        {
            var (kit, order) = ThreeLines();
            kit.SignedFiles.Setup(f => f.Verify(7, "G", It.IsAny<string?>())).Returns((state, state == SignedFileState.Missing ? null
                : new SignedFileEntry("G", "sha-manifeste", 4000, 3000, 1, DateTime.UtcNow, "sha-hd", "test")));

            var result = await kit.Workflow.SubmitAsync(order, "admin@mimiarte.test");

            Assert.Equal(OperationStatus.Conflict, result.Status);
            Assert.Equal(OrderWorkflow.SignedFileCode, result.Code);
            Assert.Equal(OrderStatuses.Confirmed, order.Status);
            Assert.StartsWith(attention, order.Attention);
            kit.Provider.Verify(p => p.SubmitAsync(It.IsAny<FulfillmentOrderRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            kit.Links.Verify(l => l.CreateUrl(It.IsAny<int>(), It.IsAny<TimeSpan>()), Times.Never);
        }

        [Fact]
        public async Task La_maintenance_reste_la_premiere_verification()
        {
            var (kit, order) = ThreeLines();
            kit.Mode = Mimiarte.Domain.Site.SiteModes.Maintenance;
            var result = await kit.Workflow.SubmitAsync(order, "admin@mimiarte.test");
            Assert.Equal(PaymentGateRules.Code, result.Code);
            kit.SignedFiles.Verify(f => f.Verify(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
        }

        [Fact]
        public async Task Portrait_70x55_demande_M()
        {
            var kit = new PaymentTestKit();
            kit.Artworks.Setup(a => a.GetArtworkByIdAsync(It.IsAny<int>()))
                .ReturnsAsync((int id) => new Artwork { Id = id, Title = "Confluence", PrintFilePath = "hd.jpg", PrintWidth = 3000, PrintHeight = 4000 });
            var order = kit.AddOrder(OrderStatuses.Confirmed);
            order.Items = new List<OrderItem> { Line("70x55") };
            await kit.Workflow.SubmitAsync(order, "admin@mimiarte.test");
            kit.Links.Verify(l => l.CreateSignedUrl(7, "M", It.IsAny<TimeSpan>()), Times.Once);
        }
    }

    /// <summary>Magasin des fichiers signés (disque réel dans un dossier temporaire).</summary>
    public sealed class SignedStoreTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "mimiarte-signe-" + Guid.NewGuid().ToString("N"));
        private SignedPrintFileStore Store() => new(_root, NullLogger<SignedPrintFileStore>.Instance);
        public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        private static void Put(SignedPrintFileStore s, int id, string t, string content)
        {
            var tmp = s.NewTempPath(id);
            File.WriteAllText(tmp, content);
            s.Commit(id, tmp, new SignedFileEntry(t, ISignedPrintFileStore.Sha256Of(tmp), 1, 1, content.Length, DateTime.UtcNow, "hd", "test"));
        }

        [Fact]
        public void Depot_puis_verification_puis_alteration_puis_suppression()
        {
            var s = Store();
            Put(s, 3, "M", "signe-M");
            Assert.Equal(SignedFileState.Ok, s.Verify(3, "M", "hd").State);
            Assert.Equal(SignedFileState.Missing, s.Verify(3, "G", "hd").State);
            Assert.True(File.Exists(Path.Combine(_root, "print", "signe", "3", "manifeste.json")));

            File.WriteAllText(s.PathOf(3, "M")!, "trafique");
            Assert.Equal(SignedFileState.Altered, s.Verify(3, "M", "hd").State);

            s.DeleteAll(3);
            Assert.Equal(SignedFileState.Missing, s.Verify(3, "M", "hd").State);
            Assert.False(Directory.Exists(Path.Combine(_root, "print", "signe", "3")));
        }

        [Fact]
        public void Le_manifeste_garde_les_autres_tranches()
        {
            var s = Store();
            Put(s, 4, "P", "p");
            Put(s, 4, "G", "g");
            Put(s, 4, "G", "g2");
            Assert.Equal(new[] { "G", "P" }, s.List(4).Keys.OrderBy(k => k));
            Assert.Equal(SignedFileState.Ok, s.Verify(4, "G", "hd").State);
        }

        [Theory]
        [InlineData("hd", SignedFileState.Ok)]
        [InlineData("HD", SignedFileState.Ok)]
        [InlineData("autre-hd", SignedFileState.Obsolete)]
        [InlineData("", SignedFileState.Obsolete)]
        [InlineData(null, SignedFileState.Obsolete)]
        public void Verify_refuse_une_entree_tiree_d_un_autre_HD(string? currentHd, SignedFileState expected)
        {
            var s = Store();
            Put(s, 5, "M", "signe-M");   // source notée au manifeste : « hd »
            Assert.Equal(expected, s.Verify(5, "M", currentHd).State);
        }
    }

    /// <summary>Dépôt d'un fichier signé : chaque refus, idempotence, remplacement de l'image du site (lot E).</summary>
    public sealed class SignedUploadTests : IDisposable
    {
        private const int HdW = 400, HdH = 300;
        private readonly string _root = Path.Combine(Path.GetTempPath(), "mimiarte-depot-" + Guid.NewGuid().ToString("N"));
        private readonly byte[] _hd = Jpeg(HdW, HdH, SKColors.Gray);
        private readonly Mock<IArtworkService> _artworks = new();
        private readonly Mock<IPrintFileStorage> _hdStorage = new();
        private readonly Mock<IArtworkViewModelBuilder> _images = new();
        private Artwork _artwork;

        public SignedUploadTests()
        {
            _artwork = new Artwork { Id = 9, Slug = "confluence", Title = "Confluence", PrintFilePath = "print/hd.jpg", PrintWidth = HdW, PrintHeight = HdH,
                ImagePath = "/media/artworks/ancienne.webp", ImageWidth = 200, ImageHeight = 150, ImageAlt = "Alt", ImageFraming = null, Price = 100m, IsPublished = true };
            _artworks.Setup(a => a.GetArtworkByIdAsync(9)).ReturnsAsync(() => _artwork);
            _hdStorage.Setup(h => h.Open("print/hd.jpg")).Returns(() => (new MemoryStream(_hd), "image/jpeg"));
            _images.Setup(i => i.UpdateImageAsync(9, It.IsAny<ArtworkImageUploadRequest>()))
                .ReturnsAsync(OperationResult<ArtworkViewModel>.Ok(new ArtworkViewModel { Id = 9 }));
        }

        public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        private static string Sha(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)).ToLowerInvariant();

        private SignedPrintFileStore StoreOnDisk() => new(_root, NullLogger<SignedPrintFileStore>.Instance);

        private SignedPrintFileService Service(SignedPrintFileStore store)
        {
            var calc = new Mock<IOfferCalculator>();
            var costs = new[] { "25x20", "40x30", "70x55" }.Select(c => new PrintCost { Provider = "t", Support = "toile", Size = c, CostCents = 1000 }).ToList();
            calc.Setup(c => c.LoadAsync()).ReturnsAsync(new OfferContext(costs, new PricingSettings { MinPpi = 1 }, _ => true));   // HD de test de 400 px : résolution ignorée
            return new SignedPrintFileService(_artworks.Object, _hdStorage.Object, store, calc.Object, NullLogger<SignedPrintFileService>.Instance, _images.Object);
        }

        internal static byte[] Jpeg(int w, int h, SKColor color)
        {
            using var bmp = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque);
            bmp.Erase(color);
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Jpeg, 90);
            return data.ToArray();
        }

        private static IFormFile File(byte[] bytes, long? length = null)
        {
            var f = new Mock<IFormFile>();
            f.SetupGet(x => x.Length).Returns(length ?? bytes.Length);
            f.Setup(x => x.OpenReadStream()).Returns(() => new MemoryStream(bytes));
            return f.Object;
        }

        /// <summary>JPEG avec un profil ICC minimal (balise « desc » v2) inséré juste après SOI.</summary>
        internal static byte[] WithIcc(byte[] jpeg, string description)
        {
            var desc = Encoding.ASCII.GetBytes(description + "\0");
            var tagData = new List<byte>();
            tagData.AddRange(Encoding.ASCII.GetBytes("desc")); tagData.AddRange(new byte[4]);
            tagData.AddRange(BE(desc.Length)); tagData.AddRange(desc);
            var offset = 128 + 4 + 12;
            var profile = new List<byte>();
            profile.AddRange(BE(offset + tagData.Count)); profile.AddRange(new byte[124]);
            profile.AddRange(BE(1)); profile.AddRange(Encoding.ASCII.GetBytes("desc")); profile.AddRange(BE(offset)); profile.AddRange(BE(tagData.Count));
            profile.AddRange(tagData);
            var seg = new List<byte>();
            seg.AddRange(Encoding.ASCII.GetBytes("ICC_PROFILE\0")); seg.Add(1); seg.Add(1); seg.AddRange(profile);
            var len = seg.Count + 2;
            return jpeg.Take(2).Concat(new byte[] { 0xFF, 0xE2, (byte)(len >> 8), (byte)len }).Concat(seg).Concat(jpeg.Skip(2)).ToArray();
            static byte[] BE(int v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        }

        /// <summary>Change le nombre de composantes du SOF (en-tête seulement).</summary>
        private static byte[] WithComponents(byte[] jpeg, byte components)
        {
            var copy = (byte[])jpeg.Clone();
            for (var i = 2; i < copy.Length - 9; i++)
                if (copy[i] == 0xFF && copy[i + 1] is 0xC0 or 0xC2) { copy[i + 9] = components; return copy; }
            throw new InvalidOperationException("SOF absent");
        }

        [Fact]
        public async Task Un_JPEG_signe_valide_est_range_avec_son_manifeste()
        {
            var store = StoreOnDisk();
            var r = await Service(store).UploadAsync(9, "m", File(Jpeg(HdW, HdH, SKColors.Red)), false, "admin@test");
            Assert.Equal(OperationStatus.Success, r.Status);
            Assert.Equal(SignedFileState.Ok, store.Verify(9, "M", Sha(_hd)).State);
            var e = store.List(9)["M"];
            Assert.Equal((HdW, HdH, "admin@test"), (e.Width, e.Height, e.Author));
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(_hd)).ToLowerInvariant(), e.Source);
            Assert.True(r.Value!.Tranches.Single(t => t.Tranche == "M").Present);
        }

        public static IEnumerable<object[]> Refus() => new[]
        {
            new object[] { "X", "jpeg", "Tranche « X » inconnue" },
            new object[] { "M", "png", "n’est pas un JPEG" },
            new object[] { "M", "gris", "RGB 8 bits" },
            new object[] { "M", "cmjn", "RGB 8 bits" },
            new object[] { "M", "adobe", "Profil couleur refusé (« Adobe RGB (1998) »)" },
            new object[] { "M", "large+1", "différentes du HD" },
            new object[] { "M", "haut-1", "différentes du HD" },
            new object[] { "M", "hd", "est le HD non signé" },
            new object[] { "M", "trop-gros", "dépasse 100 Mo" },
        };

        [Theory]
        [MemberData(nameof(Refus))]
        public async Task Chaque_cas_de_refus_a_son_message_et_rien_n_est_range(string tranche, string kind, string message)
        {
            var ok = Jpeg(HdW, HdH, SKColors.Red);
            IFormFile file = kind switch
            {
                "png" => File(PngBytes()),
                "gris" => File(WithComponents(ok, 1)),
                "cmjn" => File(WithComponents(ok, 4)),
                "adobe" => File(WithIcc(ok, "Adobe RGB (1998)")),
                "large+1" => File(Jpeg(HdW + 1, HdH, SKColors.Red)),
                "haut-1" => File(Jpeg(HdW, HdH - 1, SKColors.Red)),
                "hd" => File(_hd),
                "trop-gros" => File(ok, 100L * 1024 * 1024 + 1),
                _ => File(ok),
            };
            var store = StoreOnDisk();
            var r = await Service(store).UploadAsync(9, tranche, file, false, "admin@test");
            Assert.Equal(OperationStatus.Invalid, r.Status);
            Assert.Contains(message, r.Message);
            Assert.Empty(store.List(9));
            Assert.Empty(Directory.Exists(Path.Combine(_root, "print", "signe", "9")) ? Directory.GetFiles(Path.Combine(_root, "print", "signe", "9")) : Array.Empty<string>());
        }

        [Fact]
        public async Task Un_profil_sRGB_est_accepte()
        {
            var r = await Service(StoreOnDisk()).UploadAsync(9, "G", File(WithIcc(Jpeg(HdW, HdH, SKColors.Red), "sRGB built-in")), false, "admin@test");
            Assert.Equal(OperationStatus.Success, r.Status);
        }

        [Fact]
        public async Task Sans_HD_le_depot_est_refuse()
        {
            _artwork = new Artwork { Id = 9, Title = "Confluence", PrintFilePath = null };
            var r = await Service(StoreOnDisk()).UploadAsync(9, "M", File(Jpeg(HdW, HdH, SKColors.Red)), false, "admin@test");
            Assert.Contains("pas de fichier HD", r.Message);
        }

        [Fact]
        public async Task Meme_fichier_deux_fois_rien_n_est_reecrit_fichier_different_remplace()
        {
            var store = StoreOnDisk();
            var service = Service(store);
            var first = Jpeg(HdW, HdH, SKColors.Red);
            await service.UploadAsync(9, "M", File(first), false, "a@test");
            var date1 = store.List(9)["M"].Date;
            var write1 = System.IO.File.GetLastWriteTimeUtc(store.PathOf(9, "M")!);
            await Task.Delay(30);

            var again = await service.UploadAsync(9, "M", File(first), false, "b@test");
            Assert.Equal(OperationStatus.Success, again.Status);
            Assert.Equal(date1, store.List(9)["M"].Date);
            Assert.Equal("a@test", store.List(9)["M"].Author);
            Assert.Equal(write1, System.IO.File.GetLastWriteTimeUtc(store.PathOf(9, "M")!));

            var other = Jpeg(HdW, HdH, SKColors.Blue);
            await service.UploadAsync(9, "M", File(other), false, "c@test");
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(other)).ToLowerInvariant(), store.List(9)["M"].Sha256);
        }

        [Fact]
        public async Task HD_remplace_meme_nom_la_tranche_n_est_plus_presente_et_se_redepose()
        {
            var store = StoreOnDisk();
            var service = Service(store);
            var signe = Jpeg(HdW, HdH, SKColors.Red);
            await service.UploadAsync(9, "M", File(signe), false, "a@test");

            var nouveauHd = Jpeg(HdW, HdH, SKColors.DarkGray);   // même nom « print/hd.jpg », autre contenu
            _hdStorage.Setup(h => h.Open("print/hd.jpg")).Returns(() => (new MemoryStream(nouveauHd), "image/jpeg"));

            Assert.Equal(SignedFileState.Obsolete, store.Verify(9, "M", Sha(nouveauHd)).State);
            var view = await service.GetAsync(9);
            var m = view.Value!.Tranches.Single(t => t.Tranche == "M");
            Assert.False(m.Present);
            Assert.True(m.Obsolete);

            // Même fichier signé redéposé : il est réécrit avec la nouvelle source (pas « déjà présent »).
            await service.UploadAsync(9, "M", File(signe), false, "b@test");
            Assert.Equal((Sha(nouveauHd), "b@test"), (store.List(9)["M"].Source, store.List(9)["M"].Author));
            Assert.Equal(SignedFileState.Ok, store.Verify(9, "M", Sha(nouveauHd)).State);
        }

        [Fact]
        public async Task Tranches_requises_et_presentes()
        {
            // Œuvre 4:3 paysage avec 25x20 (5:4, non vendue), 40x30 (406 mm : M) et 70x55 (711 mm : G).
            var r = await Service(StoreOnDisk()).GetAsync(9);
            Assert.Equal(new[] { "M", "G" }, r.Value!.Required);
            Assert.All(r.Value.Tranches, t => Assert.False(t.Present));
        }

        [Fact]
        public async Task G_avec_remplacerImage_passe_par_le_remplacement_d_image_a_la_meme_taille()
        {
            ArtworkImageUploadRequest? sent = null;
            _images.Setup(i => i.UpdateImageAsync(9, It.IsAny<ArtworkImageUploadRequest>()))
                .Callback((int _, ArtworkImageUploadRequest q) =>
                {
                    using var ms = new MemoryStream();
                    q.File!.OpenReadStream().CopyTo(ms);
                    sent = q;
                    using var decoded = SKBitmap.Decode(ms.ToArray());
                    Assert.Equal((200, 150), (decoded.Width, decoded.Height));
                })
                .ReturnsAsync(OperationResult<ArtworkViewModel>.Ok(new ArtworkViewModel { Id = 9 }));

            var r = await Service(StoreOnDisk()).UploadAsync(9, "G", File(Jpeg(HdW, HdH, SKColors.Red)), true, "admin@test");

            Assert.Equal(OperationStatus.Success, r.Status);
            Assert.NotNull(sent);
            Assert.Equal((200, 150, "Alt", "image/webp"), (sent!.Width!.Value, sent.Height!.Value, sent.Alt, sent.File!.ContentType));
            Assert.True(r.Value!.ImageReplaced);
        }

        [Fact]
        public async Task Sans_remplacerImage_ou_hors_G_l_image_du_site_ne_change_pas()
        {
            var service = Service(StoreOnDisk());
            await service.UploadAsync(9, "G", File(Jpeg(HdW, HdH, SKColors.Red)), false, "admin@test");
            await service.UploadAsync(9, "M", File(Jpeg(HdW, HdH, SKColors.Red)), true, "admin@test");
            _images.Verify(i => i.UpdateImageAsync(It.IsAny<int>(), It.IsAny<ArtworkImageUploadRequest>()), Times.Never);
        }

        [Fact]
        public void L_image_web_n_est_jamais_agrandie()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".jpg");
            System.IO.File.WriteAllBytes(path, Jpeg(HdW, HdH, SKColors.Red));
            try
            {
                var (_, w, h, ext, _) = SignedPrintFileService.BuildWebImage(path, 5000, "/media/artworks/x.jpg");
                Assert.Equal((HdW, HdH, ".jpg"), (w, h, ext));
            }
            finally { System.IO.File.Delete(path); }
        }

        private static byte[] PngBytes()
        {
            using var bmp = new SKBitmap(HdW, HdH);
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
    }

    /// <summary>Lot B : quand le HD non signé est remplacé ou retiré, ses fichiers signés sont supprimés avec lui.</summary>
    public class HdRemplaceTests
    {
        private static (ArtworkViewModelBuilder Builder, Mock<ISignedPrintFileStore> Signed, Mock<IPrintFileStorage> Hd) Make()
        {
            var artworks = new Mock<IArtworkService>();
            artworks.Setup(a => a.GetArtworkByIdAsync(9)).ReturnsAsync(new Artwork { Id = 9, PrintFilePath = "print/ancien.jpg" });
            artworks.Setup(a => a.SetPrintFileAsync(9, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<long?>()))
                .ReturnsAsync(new Artwork { Id = 9 });
            var mapper = new Mock<AutoMapper.IMapper>();
            mapper.Setup(m => m.Map<ArtworkViewModel>(It.IsAny<object>())).Returns(new ArtworkViewModel { Id = 9 });
            var hd = new Mock<IPrintFileStorage>();
            hd.Setup(h => h.SaveAsync(It.IsAny<IFormFile>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new StoredPrintFile("print/nouveau.jpg", 4000, 3000, 1, "image/jpeg"));
            var calc = new Mock<IOfferCalculator>();
            var signed = new Mock<ISignedPrintFileStore>();
            var builder = new ArtworkViewModelBuilder(mapper.Object, artworks.Object, new Mock<ICollectionService>().Object, new Mock<IFileStorageService>().Object,
                hd.Object, new Mock<IPrintFileLinkService>().Object, calc.Object, NullLogger<ArtworkViewModelBuilder>.Instance, null, signed.Object);
            return (builder, signed, hd);
        }

        [Fact]
        public async Task HD_remplace_fichiers_signes_supprimes()
        {
            var (builder, signed, _) = Make();
            await builder.UpdatePrintFileAsync(9, new Mock<IFormFile>().Object);
            signed.Verify(s => s.DeleteAll(9), Times.Once);
        }

        [Fact]
        public async Task HD_remplace_sous_le_meme_nom_fichiers_signes_supprimes_et_nouveau_HD_garde()
        {
            var (builder, signed, hd) = Make();
            hd.Setup(h => h.SaveAsync(It.IsAny<IFormFile>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new StoredPrintFile("print/ancien.jpg", 4000, 3000, 1, "image/jpeg"));   // même RelativePath que l'actuel

            var r = await builder.UpdatePrintFileAsync(9, new Mock<IFormFile>().Object);

            Assert.Equal(OperationStatus.Success, r.Status);
            signed.Verify(s => s.DeleteAll(9), Times.Once);
            hd.Verify(h => h.Delete(It.IsAny<string?>()), Times.Never);   // le nouveau HD, rangé sous ce nom, n'est pas effacé
        }

        [Fact]
        public async Task HD_refuse_fichiers_signes_gardes()
        {
            var (builder, signed, hd) = Make();
            hd.Setup(h => h.SaveAsync(It.IsAny<IFormFile>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ImageValidationException("Format non pris en charge."));
            var r = await builder.UpdatePrintFileAsync(9, new Mock<IFormFile>().Object);
            Assert.Equal(OperationStatus.Invalid, r.Status);
            signed.Verify(s => s.DeleteAll(It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task HD_retire_fichiers_signes_supprimes()
        {
            var (builder, signed, _) = Make();
            await builder.DeletePrintFileAsync(9);
            signed.Verify(s => s.DeleteAll(9), Times.Once);
        }
    }

    /// <summary>Lot F : droit « fichiers-signes », super-admin d'office, personne d'autre par défaut.</summary>
    public class SignedFilesPermissionTests
    {
        // Clés d'un administrateur « jamais réglé » AVANT la nouvelle clé : liste figée, aucune ne doit disparaître.
        private static readonly string[] AdminDefaultBefore =
        {
            "collections", "oeuvres", "themes", "commandes", "clients", "avis", "tarifs", "accueil", "expositions", "mode", "frequentation",
            "emails", "historique_emails", "messagerie", "messagerie.support", "utilisateurs", "utilisateurs.motdepasse", "utilisateurs.bannir",
            "utilisateurs.supprimer",
        };

        [Fact]
        public void Administrateur_jamais_regle_garde_toutes_ses_cles_et_n_a_pas_fichiers_signes()
        {
            var keys = SystemRoles.EffectivePermissions(SystemRoles.Admin, null);
            Assert.Equal(AdminDefaultBefore, keys);
            Assert.DoesNotContain(AdminPermissions.FichiersSignes, keys);
        }

        [Fact]
        public void Super_admin_l_a_d_office_et_la_cle_est_connue_du_catalogue()
        {
            Assert.Equal("fichiers-signes", AdminPermissions.FichiersSignes);
            Assert.Contains(AdminPermissions.FichiersSignes, SystemRoles.EffectivePermissions(SystemRoles.SuperAdmin, null));
            Assert.Equal(new[] { "fichiers-signes" }, AdminPermissions.Normalize(new[] { "fichiers-signes" }));
        }

        private static AccessProfile Profile(string kind) => kind switch
        {
            "super" => AccessProfile.Create("u1", "s@test", true, 1, null, SystemRoles.SuperAdmin, null),
            "admin-jamais-regle" => AccessProfile.Create("u2", "a@test", false, 2, null, SystemRoles.Admin, null),
            "admin-sans-cle" => AccessProfile.Create("u3", "b@test", false, 2, null, SystemRoles.Admin, "oeuvres,commandes"),
            "admin-avec-cle" => AccessProfile.Create("u4", "c@test", false, 2, null, SystemRoles.Admin, "oeuvres,fichiers-signes"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        [Theory]
        [InlineData("super", 200)]
        [InlineData("admin-jamais-regle", 403)]
        [InlineData("admin-sans-cle", 403)]
        [InlineData("admin-avec-cle", 200)]
        public async Task Points_d_API_exigent_le_droit(string kind, int expected)
        {
            var attribute = (RequirePermissionAttribute)Attribute.GetCustomAttribute(typeof(AdminSignedPrintFilesController), typeof(RequirePermissionAttribute))!;
            Assert.Equal(new[] { AdminPermissions.FichiersSignes }, attribute.Permissions);

            var reader = new Mock<IAdminAccessReader>();
            reader.Setup(r => r.GetProfileAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>())).ReturnsAsync(Profile(kind));
            var services = new ServiceCollection().AddSingleton(reader.Object).BuildServiceProvider();
            var http = new DefaultHttpContext { RequestServices = services, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "u") }, "test")) };
            var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>());

            await attribute.OnAuthorizationAsync(context);

            var status = context.Result is ObjectResult o ? o.StatusCode : 200;
            Assert.Equal(expected, status);
        }
    }
}
