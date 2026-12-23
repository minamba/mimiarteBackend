using System.Buffers.Binary;
using System.Text;
using Mimiarte.Api.Controllers;
using Mimiarte.Domain.Promotions;
using SkiaSharp;
using Xunit;

namespace Mimiarte.Api.Tests.Promotions
{
    /// <summary>
    /// Corrections d'Omar (0935) sur les fichiers des visuels : largeur minimale lue dans le fichier, marque ftyp d'un MP4
    /// (HEIC, AVIF, MOV refusés), métadonnées EXIF/GPS retirées sans recompresser les pixels (R051).
    /// </summary>
    public class PromoMediaTests
    {
        private const string MarqueurFactice = "GPS-48.8566N-2.3522E";

        private static byte[] Encode(int w, int h, SKEncodedImageFormat format, int quality = 90)
        {
            using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
            for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) bmp.SetPixel(x, y, new SKColor((byte)(x * 7), (byte)(y * 5), (byte)((x + y) * 3)));
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(format, quality);
            return data.ToArray();
        }

        private static byte[] Pixels(byte[] file)
        {
            using var bmp = SKBitmap.Decode(file);
            Assert.NotNull(bmp);
            return bmp.Bytes;
        }

        private static bool Contains(byte[] haystack, string needle) => haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(needle)) >= 0;

        /// <summary>TIFF petit-boutiste : IFD0 (description = MarqueurFactice, orientation, pointeur GPS) + IFD GPS (latitude « N » + MarqueurFactice).</summary>
        private static byte[] Tiff(int orientation)
        {
            var text = Encoding.ASCII.GetBytes(MarqueurFactice + "\0");
            using var m = new MemoryStream();
            void U16(int v) { m.WriteByte((byte)v); m.WriteByte((byte)(v >> 8)); }
            void U32(int v) { U16(v & 0xFFFF); U16(v >> 16); }
            m.Write("II"u8); U16(42); U32(8);
            // IFD0 à 8 : 3 entrées → 2 + 36 + 4 = 42 octets → GPS IFD à 50
            const int gps = 50, gpsText = gps + 2 + 24 + 4, descText = gpsText + 32;
            U16(3);
            U16(0x010E); U16(2); U32(text.Length); U32(descText);       // ImageDescription
            U16(0x0112); U16(3); U32(1); U16(orientation); U16(0);       // Orientation
            U16(0x8825); U16(4); U32(1); U32(gps);                       // GPS IFD
            U32(0);
            U16(2);
            U16(0x0001); U16(2); U32(2); m.Write("N\0\0\0"u8);           // GPSLatitudeRef
            U16(0x001B); U16(7); U32(text.Length); U32(gpsText);         // GPSProcessingMethod
            U32(0);
            m.Write(text); m.Write(new byte[32 - text.Length]);
            m.Write(text);
            return m.ToArray();
        }

        private static byte[] Segment(byte marker, byte[] content)
            => new byte[] { 0xFF, marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2) }.Concat(content).ToArray();

        /// <summary>JPEG de Skia + EXIF (GPS), XMP, IPTC, commentaire, données après la fin d'image.</summary>
        private static byte[] JpegWithMetadata(byte[] clean, int orientation)
        {
            var exif = Segment(0xE1, Encoding.ASCII.GetBytes("Exif\0\0").Concat(Tiff(orientation)).ToArray());
            var xmp = Segment(0xE1, Encoding.ASCII.GetBytes($"http://ns.adobe.com/xap/1.0/\0<x:xmpmeta>{MarqueurFactice}</x:xmpmeta>"));
            var iptc = Segment(0xED, Encoding.ASCII.GetBytes($"Photoshop 3.0\0{MarqueurFactice}"));
            var com = Segment(0xFE, Encoding.ASCII.GetBytes(MarqueurFactice));
            var afterSoi = clean.Length > 4 && clean[2] == 0xFF && clean[3] == 0xE0 ? 4 + BinaryPrimitives.ReadUInt16BigEndian(clean.AsSpan(4)) : 2;
            var withMeta = clean[..afterSoi].Concat(exif).Concat(xmp).Concat(iptc).Concat(clean[afterSoi..]).ToArray();
            return InsertBefore(withMeta, 0xDB, com).Concat(Encoding.ASCII.GetBytes("TRAILER" + MarqueurFactice)).ToArray();
        }

        /// <summary>Insère un segment juste avant le premier marqueur donné (ici DQT).</summary>
        private static byte[] InsertBefore(byte[] b, byte marker, byte[] segment)
        {
            for (var i = 2; i + 1 < b.Length; i++)
                if (b[i] == 0xFF && b[i + 1] == marker) return b[..i].Concat(segment).Concat(b[i..]).ToArray();
            throw new InvalidOperationException("marqueur absent");
        }

        // ------------------------------------------------------------------ JPEG

        [Fact]
        public void Jpeg_EXIF_GPS_XMP_IPTC_commentaire_et_traine_retires_octets_de_Skia_rendus_a_l_identique()
        {
            var clean = Encode(800, 450, SKEncodedImageFormat.Jpeg);
            var dirty = JpegWithMetadata(clean, 1);
            Assert.True(Contains(dirty, MarqueurFactice));
            var (stripped, error) = PromoMedia.StripMetadata(dirty, ".jpg");
            Assert.Null(error);
            Assert.False(Contains(stripped!, MarqueurFactice));
            Assert.False(Contains(stripped!, "Exif"));
            Assert.Equal(clean, stripped);                    // octet pour octet : rien de recompressé
            Assert.Equal(Pixels(dirty), Pixels(stripped!));
        }

        [Fact]
        public void Jpeg_tourne_garde_son_orientation_seule_et_ses_dimensions_affichees()
        {
            var clean = Encode(1200, 700, SKEncodedImageFormat.Jpeg);
            var dirty = JpegWithMetadata(clean, 6);
            var (stripped, error) = PromoMedia.StripMetadata(dirty, ".jpg");
            Assert.Null(error);
            Assert.False(Contains(stripped!, MarqueurFactice));
            Assert.Equal(clean.Length + 4 + 6 + 26, stripped!.Length);       // un APP1 minimal : l'orientation
            using var codec = SKCodec.Create(new MemoryStream(stripped));
            Assert.Equal(SKEncodedOrigin.RightTop, codec.EncodedOrigin);
            Assert.Equal((700, 1200), PromoMedia.Dimensions(stripped, ".jpg"));   // largeur affichée = 700
            Assert.Equal(Pixels(dirty), Pixels(stripped));
        }

        [Fact]
        public void Jpeg_progressif_ou_tronque()
        {
            var clean = Encode(640, 480, SKEncodedImageFormat.Jpeg);
            var (_, error) = PromoMedia.StripMetadata(clean[..(clean.Length / 2)], ".jpg");
            Assert.Equal("Image illisible (fichier tronqué ou abîmé) : exportez-la de nouveau.", error);
        }

        // ------------------------------------------------------------------ PNG

        private static uint Crc(ReadOnlySpan<byte> data)
        {
            var c = 0xFFFFFFFFu;
            foreach (var x in data) { c ^= x; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; }
            return ~c;
        }

        private static byte[] PngChunk(string type, byte[] data)
        {
            var b = new byte[12 + data.Length];
            BinaryPrimitives.WriteUInt32BigEndian(b, (uint)data.Length);
            Encoding.ASCII.GetBytes(type).CopyTo(b, 4);
            data.CopyTo(b, 8);
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8 + data.Length), Crc(b.AsSpan(4, 4 + data.Length)));
            return b;
        }

        [Fact]
        public void Png_textes_eXIf_et_date_retires_octets_rendus_a_l_identique()
        {
            var clean = Encode(640, 480, SKEncodedImageFormat.Png);
            var ihdrEnd = 8 + 25;
            var dirty = clean[..ihdrEnd]
                .Concat(PngChunk("tEXt", Encoding.ASCII.GetBytes("Comment\0" + MarqueurFactice)))
                .Concat(PngChunk("eXIf", Tiff(1)))
                .Concat(PngChunk("tIME", new byte[] { 0x07, 0xEA, 12, 23, 10, 0, 0 }))
                .Concat(clean[ihdrEnd..]).ToArray();
            var (stripped, error) = PromoMedia.StripMetadata(dirty, ".png");
            Assert.Null(error);
            Assert.Equal(clean, stripped);
            Assert.Equal((640, 480), PromoMedia.Dimensions(stripped!, ".png"));
        }

        [Fact]
        public void Png_avec_rotation_EXIF_refuse()
        {
            var clean = Encode(640, 480, SKEncodedImageFormat.Png);
            var dirty = clean[..33].Concat(PngChunk("eXIf", Tiff(6))).Concat(clean[33..]).ToArray();
            Assert.StartsWith("L’image porte une rotation", PromoMedia.StripMetadata(dirty, ".png").Error);
        }

        // ------------------------------------------------------------------ WebP

        private static byte[] RiffChunk(string type, byte[] data)
        {
            var pad = data.Length & 1;
            var b = new byte[8 + data.Length + pad];
            Encoding.ASCII.GetBytes(type).CopyTo(b, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)data.Length);
            data.CopyTo(b, 8);
            return b;
        }

        [Fact]
        public void WebP_EXIF_et_XMP_retires_drapeaux_et_taille_RIFF_corriges_pixels_intacts()
        {
            var simple = Encode(900, 600, SKEncodedImageFormat.Webp, 80);
            Assert.Equal((900, 600), PromoMedia.Dimensions(simple, ".webp"));
            var bitstream = simple[12..];   // chunk « VP8 » ou « VP8L » tel quel
            var vp8x = new byte[10];
            vp8x[0] = 0x08 | 0x04;
            vp8x[4] = (900 - 1) & 0xFF; vp8x[5] = (900 - 1) >> 8; vp8x[7] = (600 - 1) & 0xFF; vp8x[8] = (600 - 1) >> 8;
            var body = Encoding.ASCII.GetBytes("WEBP").Concat(RiffChunk("VP8X", vp8x)).Concat(bitstream)
                .Concat(RiffChunk("EXIF", Tiff(1))).Concat(RiffChunk("XMP ", Encoding.ASCII.GetBytes($"<x:xmpmeta>{MarqueurFactice}</x:xmpmeta>"))).ToArray();
            var dirty = Encoding.ASCII.GetBytes("RIFF").Concat(BitConverter.GetBytes((uint)body.Length)).Concat(body).ToArray();
            Assert.True(Contains(dirty, MarqueurFactice));

            var (stripped, error) = PromoMedia.StripMetadata(dirty, ".webp");
            Assert.Null(error);
            Assert.False(Contains(stripped!, MarqueurFactice));
            Assert.Equal(0, stripped![20] & 0x0C);                                                       // drapeaux EXIF/XMP
            Assert.Equal((uint)(stripped.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(stripped.AsSpan(4)));
            Assert.True(stripped.AsSpan().IndexOf(bitstream) > 0);                                       // flux d'image inchangé
            Assert.Equal((900, 600), PromoMedia.Dimensions(stripped, ".webp"));
            Assert.Equal(Pixels(simple), Pixels(stripped));
        }

        [Fact]
        public void WebP_sans_perte_dimensions_lues()
        {
            var lossless = Encode(1001, 603, SKEncodedImageFormat.Webp, 100);
            Assert.Equal((1001, 603), PromoMedia.Dimensions(lossless, ".webp"));
        }

        // ------------------------------------------------------------------ MP4 : marque et dimensions

        private static byte[] Box(string type, params byte[][] content)
        {
            var data = content.SelectMany(c => c).ToArray();
            var b = new byte[8 + data.Length];
            BinaryPrimitives.WriteUInt32BigEndian(b, (uint)b.Length);
            Encoding.ASCII.GetBytes(type).CopyTo(b, 4);
            data.CopyTo(b, 8);
            return b;
        }

        private static byte[] Ftyp(string major, params string[] compatible)
            => Box("ftyp", Encoding.ASCII.GetBytes(major), new byte[4], Encoding.ASCII.GetBytes(string.Concat(compatible)));

        private static byte[] Tkhd(int width, int height, bool rotate90 = false, bool version1 = false)
        {
            var d = new byte[version1 ? 96 : 84];
            d[0] = version1 ? (byte)1 : (byte)0;
            var m = version1 ? 52 : 40;
            var (a, b, c, dd) = rotate90 ? (0, 0x10000, -0x10000, 0) : (0x10000, 0, 0, 0x10000);
            BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(m), a);
            BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(m + 4), b);
            BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(m + 12), c);
            BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(m + 16), dd);
            BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(m + 32), 0x40000000);
            var w = version1 ? 88 : 76;
            BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(w), (uint)width << 16);
            BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(w + 4), (uint)height << 16);
            return Box("tkhd", d);
        }

        private static byte[] Mp4(string major, byte[] tkhd, params string[] compatible)
            => Ftyp(major, compatible).Concat(Box("moov", Box("trak", tkhd), Box("trak", Tkhd(0, 0)))).Concat(Box("mdat", new byte[64])).ToArray();

        [Theory]
        [InlineData("isom")] [InlineData("iso2")] [InlineData("mp41")] [InlineData("mp42")] [InlineData("avc1")] [InlineData("dash")]
        public void Mp4_marques_acceptees(string brand)
        {
            var file = Mp4(brand, Tkhd(1920, 1080), "isom");
            Assert.Equal(".mp4", PromotionRules.DetectMedia(file));
            Assert.Null(PromoMedia.FtypRefusal(file));
            Assert.Equal((1920, 1080), PromoMedia.Dimensions(file, ".mp4"));
        }

        [Theory]
        [InlineData("heic", "Format HEIC refusé", "mif1", "heic")]
        [InlineData("mif1", "Format HEIC refusé", "mif1", "heic")]
        [InlineData("avif", "Format AVIF refusé", "avif", "mif1", "miaf")]
        [InlineData("mif1", "Format AVIF refusé", "avif", "miaf")]
        [InlineData("qt  ", "Vidéo MOV (QuickTime) refusée", "qt  ")]
        [InlineData("abcd", "Fichier MP4 non reconnu (marque « abcd »)", "abcd")]
        public void Heic_avif_mov_et_marque_inconnue_refuses(string major, string message, params string[] compatible)
        {
            var file = Mp4(major, Tkhd(1920, 1080), compatible);
            Assert.Null(PromotionRules.DetectMedia(file));
            Assert.StartsWith(message, PromoMedia.FtypRefusal(file));
            var check = PromotionsController.CheckUpload(file, major == "qt  ", null);
            Assert.StartsWith(message, check.Error);
        }

        [Fact]
        public void Mp4_tourne_de_90_degres_et_tkhd_version_1()
        {
            Assert.Equal((1080, 1920), PromoMedia.Dimensions(Mp4("isom", Tkhd(1920, 1080, rotate90: true)), ".mp4"));
            Assert.Equal((1280, 720), PromoMedia.Dimensions(Mp4("mp42", Tkhd(1280, 720, version1: true)), ".mp4"));
            Assert.Null(PromoMedia.Dimensions(Ftyp("isom").Concat(Box("mdat", new byte[16])).ToArray(), ".mp4"));
        }

        // ------------------------------------------------------------------ WebM

        private static byte[] Ebml(long id, byte[] data, bool unknownSize = false)
        {
            var idBytes = BitConverter.GetBytes(id).Reverse().SkipWhile(x => x == 0).ToArray();
            var size = unknownSize ? new byte[] { 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF } : new byte[] { 0x10, (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length };
            return idBytes.Concat(size).Concat(data).ToArray();
        }

        [Fact]
        public void WebM_dimensions_lues_dans_la_piste_video()
        {
            var video = Ebml(0xE0, Ebml(0xB0, new byte[] { 0x05, 0x00 }).Concat(Ebml(0xBA, new byte[] { 0x02, 0xD0 })).ToArray());
            var tracks = Ebml(0x1654AE6B, Ebml(0xAE, Ebml(0xD7, new byte[] { 1 }).Concat(video).ToArray()));
            var file = Ebml(0x1A45DFA3, Ebml(0x4282, Encoding.ASCII.GetBytes("webm")))
                .Concat(Ebml(0x18538067, Ebml(0x1549A966, new byte[] { 0x2A, 0xD7, 0xB1, 0x83, 0x0F, 0x42, 0x40 }).Concat(tracks).Concat(Ebml(0x1F43B675, new byte[8])).ToArray(), unknownSize: true))
                .ToArray();
            Assert.Equal(".webm", PromotionRules.DetectMedia(file));
            Assert.Equal((1280, 720), PromoMedia.Dimensions(file, ".webm"));
        }

        // ------------------------------------------------------------------ largeur minimale (fichier ET navigateur)

        [Fact]
        public void Largeur_minimale_lue_dans_le_fichier_et_dans_la_largeur_du_navigateur()
        {
            var small = Encode(599, 400, SKEncodedImageFormat.Jpeg);
            Assert.Equal("Visuel trop petit (599 px de large) : 600 px au moins, 1920 conseillés.", PromotionsController.CheckUpload(small, false, 1920).Error);   // le navigateur ment
            var ok = Encode(600, 400, SKEncodedImageFormat.Jpeg);
            var accepted = PromotionsController.CheckUpload(ok, false, null);
            Assert.Null(accepted.Error);
            Assert.Equal((600, 400), accepted.Size);
            Assert.Equal("Visuel trop petit (500 px de large) : 600 px au moins, 1920 conseillés.", PromotionsController.CheckUpload(ok, false, 500).Error);
        }

        [Fact]
        public void Video_sans_dimensions_lisibles_garde_la_largeur_du_navigateur()
        {
            var noTkhd = Ftyp("isom", "isom").Concat(Box("mdat", new byte[32])).ToArray();
            Assert.Equal("Visuel trop petit (480 px de large) : 600 px au moins, 1920 conseillés.", PromotionsController.CheckUpload(noTkhd, true, 480).Error);
            Assert.Equal("Dimensions du visuel inconnues : renvoyez le fichier.", PromotionsController.CheckUpload(noTkhd, true, null).Error);
            var accepted = PromotionsController.CheckUpload(noTkhd, true, 1920);
            Assert.Null(accepted.Error);
            Assert.Null(accepted.Size);
            var small = Mp4("isom", Tkhd(480, 270));
            Assert.StartsWith("Visuel trop petit (480 px", PromotionsController.CheckUpload(small, true, 1920).Error);   // fichier lu : il prime
        }

        [Fact]
        public void Image_envoyee_enregistree_sans_metadonnees()
        {
            var dirty = JpegWithMetadata(Encode(800, 450, SKEncodedImageFormat.Jpeg), 1);
            var check = PromotionsController.CheckUpload(dirty, false, 800);
            Assert.Null(check.Error);
            Assert.Equal(".jpg", check.Extension);
            Assert.False(Contains(check.Bytes!, MarqueurFactice));
        }
    }
}
