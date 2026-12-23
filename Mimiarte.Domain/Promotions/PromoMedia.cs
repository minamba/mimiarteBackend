using System.Buffers.Binary;
using System.Text;

namespace Mimiarte.Domain.Promotions
{
    /// <summary>
    /// Lecture des fichiers des visuels promo PAR LEUR CONTENU (jamais par le nom ni par ce que dit le navigateur) :
    /// marque ftyp d'un MP4, dimensions réelles (images et vidéos), et retrait des métadonnées des images (EXIF, GPS, XMP,
    /// IPTC, commentaires) SANS toucher aux pixels compressés (R051 : aucune recompression).
    /// </summary>
    public static class PromoMedia
    {
        /// <summary>Marques principales ftyp acceptées comme vidéo MP4 lisible par les navigateurs.</summary>
        public static readonly IReadOnlyList<string> Mp4Brands = new[] { "isom", "iso2", "iso3", "iso4", "iso5", "iso6", "mp41", "mp42", "avc1", "dash", "M4V " };

        private static readonly string[] HeicBrands = { "heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1" };
        private static readonly string[] AvifBrands = { "avif", "avis" };

        /// <summary>Marques ftyp (principale puis compatibles) d'un fichier ISO BMFF ; vide si ce n'en est pas un.</summary>
        public static IReadOnlyList<string> FtypBrands(ReadOnlySpan<byte> h)
        {
            if (h.Length < 16 || h[4] != (byte)'f' || h[5] != (byte)'t' || h[6] != (byte)'y' || h[7] != (byte)'p') return Array.Empty<string>();
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(h), (uint)h.Length);
            var brands = new List<string> { Encoding.ASCII.GetString(h.Slice(8, 4)) };
            for (var i = 16; i + 4 <= size; i += 4) brands.Add(Encoding.ASCII.GetString(h.Slice(i, 4)));
            return brands;
        }

        /// <summary>Vrai MP4 : boîte ftyp dont la marque principale est une marque MP4 connue (pas HEIC, AVIF ni MOV).</summary>
        public static bool IsMp4(ReadOnlySpan<byte> h) => FtypBrands(h) is { Count: > 0 } b && Mp4Brands.Contains(b[0]);

        /// <summary>Message exact pour un fichier ISO BMFF refusé (HEIC, AVIF, MOV, marque inconnue) ; null sinon.</summary>
        public static string? FtypRefusal(ReadOnlySpan<byte> h)
        {
            var brands = FtypBrands(h);
            if (brands.Count == 0 || Mp4Brands.Contains(brands[0])) return null;
            if (brands.Any(b => AvifBrands.Contains(b))) return "Format AVIF refusé : exportez l’image en JPEG ou WebP.";
            if (brands.Any(b => HeicBrands.Contains(b))) return "Format HEIC refusé : exportez l’image en JPEG ou WebP (iPhone : Réglages › Appareil photo › Formats › « Le plus compatible »).";
            if (brands[0] == "qt  ") return "Vidéo MOV (QuickTime) refusée : exportez-la en MP4 (H.264) ou WebM.";
            return $"Fichier MP4 non reconnu (marque « {brands[0].Trim()} ») : exportez la vidéo en MP4 (H.264) ou WebM.";
        }

        // ================================================================== dimensions

        /// <summary>Largeur et hauteur AFFICHÉES (orientation EXIF d'un JPEG, rotation d'une piste MP4 comprises) ; null = illisibles.</summary>
        public static (int Width, int Height)? Dimensions(ReadOnlySpan<byte> b, string extension)
        {
            try
            {
                return extension switch
                {
                    ".jpg" => JpegDimensions(b),
                    ".png" => b.Length >= 24 && b[12] == 'I' && b[13] == 'H' && b[14] == 'D' && b[15] == 'R'
                        ? Positive((int)BinaryPrimitives.ReadUInt32BigEndian(b[16..]), (int)BinaryPrimitives.ReadUInt32BigEndian(b[20..])) : null,
                    ".webp" => WebpDimensions(b),
                    ".mp4" => Mp4Dimensions(b),
                    ".webm" => WebmDimensions(b),
                    _ => null,
                };
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException) { return null; }
        }

        private static (int, int)? Positive(int w, int h) => w > 0 && h > 0 ? (w, h) : null;

        private static (int, int)? JpegDimensions(ReadOnlySpan<byte> b)
        {
            (int, int)? size = null;
            var orientation = 1;
            foreach (var s in JpegSegments(b))
            {
                if (s.Marker == 0xE1 && JpegOrientation(b.Slice(s.Start, s.Length)) is { } o) orientation = o;
                if (s.Marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC && s.Length >= 7)
                {
                    var p = b.Slice(s.Start, s.Length);
                    size = Positive(BinaryPrimitives.ReadUInt16BigEndian(p[3..]), BinaryPrimitives.ReadUInt16BigEndian(p[1..]));
                    break;
                }
            }
            return size is { } z && orientation is >= 5 and <= 8 ? (z.Item2, z.Item1) : size;
        }

        private static (int, int)? WebpDimensions(ReadOnlySpan<byte> b)
        {
            if (b.Length < 30) return null;
            var kind = Encoding.ASCII.GetString(b.Slice(12, 4));
            var d = b[20..];
            return kind switch
            {
                "VP8X" => Positive(1 + (d[4] | d[5] << 8 | d[6] << 16), 1 + (d[7] | d[8] << 8 | d[9] << 16)),
                "VP8 " when d[3] == 0x9D && d[4] == 0x01 && d[5] == 0x2A => Positive(BinaryPrimitives.ReadUInt16LittleEndian(d[6..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(d[8..]) & 0x3FFF),
                "VP8L" when d[0] == 0x2F => Positive(1 + ((d[1] | d[2] << 8) & 0x3FFF), 1 + ((d[2] >> 6 | d[3] << 2 | d[4] << 10) & 0x3FFF)),
                _ => null,
            };
        }

        /// <summary>MP4 : la plus grande piste (tkhd largeur × hauteur, en virgule fixe 16.16), tournée de 90° si sa matrice l'indique.</summary>
        private static (int, int)? Mp4Dimensions(ReadOnlySpan<byte> b)
        {
            (int, int)? best = null;
            void Walk(ReadOnlySpan<byte> box, int depth, ref (int, int)? found)
            {
                var i = 0;
                while (i + 8 <= box.Length)
                {
                    long size = BinaryPrimitives.ReadUInt32BigEndian(box[i..]);
                    var type = Encoding.ASCII.GetString(box.Slice(i + 4, 4));
                    var header = 8;
                    if (size == 1 && i + 16 <= box.Length) { size = (long)BinaryPrimitives.ReadUInt64BigEndian(box[(i + 8)..]); header = 16; }
                    else if (size == 0) size = box.Length - i;
                    if (size < header || i + size > box.Length) return;
                    var data = box.Slice(i + header, (int)size - header);
                    if (depth < 3 && type is "moov" or "trak") Walk(data, depth + 1, ref found);
                    else if (type == "tkhd" && data.Length >= 84)
                    {
                        var v1 = data[0] == 1;
                        var m = v1 ? 52 : 40;
                        var wOff = v1 ? 88 : 76;
                        if (data.Length >= wOff + 8)
                        {
                            var w = (int)(BinaryPrimitives.ReadUInt32BigEndian(data[wOff..]) >> 16);
                            var h = (int)(BinaryPrimitives.ReadUInt32BigEndian(data[(wOff + 4)..]) >> 16);
                            var a = BinaryPrimitives.ReadInt32BigEndian(data[m..]);
                            var d = BinaryPrimitives.ReadInt32BigEndian(data[(m + 16)..]);
                            if (a == 0 && d == 0) (w, h) = (h, w);   // rotation de 90° ou 270°
                            if (w > 0 && h > 0 && (found is null || w * (long)h > found.Value.Item1 * (long)found.Value.Item2)) found = (w, h);
                        }
                    }
                    i += (int)size;
                }
            }
            Walk(b, 0, ref best);
            return best;
        }

        /// <summary>WebM (EBML) : Segment › Tracks › TrackEntry › Video › PixelWidth / PixelHeight.</summary>
        private static (int, int)? WebmDimensions(ReadOnlySpan<byte> b)
        {
            int? w = null, h = null;
            void Walk(ReadOnlySpan<byte> s, ref int? pw, ref int? ph)
            {
                var i = 0;
                while (i < s.Length && (pw is null || ph is null))
                {
                    if (!ReadVint(s, i, keepMarker: true, out var id, out var idLen)) return;
                    if (!ReadVint(s, i + idLen, keepMarker: false, out var size, out var sizeLen)) return;
                    var start = i + idLen + sizeLen;
                    var unknown = size == (1L << (7 * sizeLen)) - 1;
                    var len = unknown || start + size > s.Length ? s.Length - start : (int)size;
                    var data = s.Slice(start, len);
                    switch (id)
                    {
                        case 0x18538067: case 0x1654AE6B: case 0xAE: case 0xE0: Walk(data, ref pw, ref ph); break;   // Segment, Tracks, TrackEntry, Video
                        case 0xB0: pw = (int)ReadUInt(data); break;
                        case 0xBA: ph = (int)ReadUInt(data); break;
                        case 0x1F43B675: return;   // Cluster : les pistes sont avant
                    }
                    i = start + len;
                }
            }
            Walk(b, ref w, ref h);
            return w is { } x && h is { } y ? Positive(x, y) : null;
        }

        private static bool ReadVint(ReadOnlySpan<byte> s, int i, bool keepMarker, out long value, out int length)
        {
            value = 0; length = 0;
            if (i >= s.Length || s[i] == 0) return false;
            length = 1;
            while ((s[i] & (0x80 >> (length - 1))) == 0) length++;
            if (length > 8 || i + length > s.Length) return false;
            value = keepMarker ? s[i] : s[i] & (0xFF >> length);
            for (var k = 1; k < length; k++) value = value << 8 | s[i + k];
            return true;
        }

        private static long ReadUInt(ReadOnlySpan<byte> d) { long v = 0; foreach (var x in d[..Math.Min(8, d.Length)]) v = v << 8 | x; return v; }

        // ================================================================== métadonnées

        /// <summary>
        /// Image sans métadonnées, pixels compressés intacts. JPEG : EXIF, XMP, IPTC, commentaires et données après la fin
        /// d'image retirés ; profil ICC, JFIF et Adobe gardés ; l'orientation EXIF seule est réécrite (sinon la photo tournerait).
        /// PNG : tEXt, zTXt, iTXt, eXIf, tIME retirés. WebP : EXIF et XMP retirés. Error = message exact (fichier refusé).
        /// </summary>
        public static (byte[]? Bytes, string? Error) StripMetadata(byte[] b, string extension)
        {
            try
            {
                return extension switch
                {
                    ".jpg" => StripJpeg(b),
                    ".png" => StripPng(b),
                    ".webp" => StripWebp(b),
                    _ => (b, null),
                };
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or ArgumentException)
            {
                return (null, "Image illisible (fichier tronqué ou abîmé) : exportez-la de nouveau.");
            }
        }

        private const string Rotated = "L’image porte une rotation dans ses métadonnées : exportez-la déjà à l’endroit (rotation appliquée), puis renvoyez-la.";

        /// <summary>Segment JPEG : Pos = son marqueur FF xx ; Start/Length = contenu (sans marqueur ni longueur) ; End = fin, données d'image comprises.</summary>
        private readonly record struct Segment(byte Marker, int Pos, int Start, int Length, int End);

        /// <summary>Segments d'un JPEG jusqu'à EOI (Start/Length = contenu sans marqueur ni longueur ; End = fin, données d'image comprises).</summary>
        private static List<Segment> JpegSegments(ReadOnlySpan<byte> b)
        {
            var list = new List<Segment>();
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) throw new ArgumentException("JPEG sans SOI");
            var i = 2;
            while (i + 1 < b.Length)
            {
                if (b[i] != 0xFF) throw new ArgumentException("marqueur JPEG attendu");
                var marker = b[i + 1];
                if (marker == 0xFF) { i++; continue; }                    // octets de remplissage
                if (marker == 0xD9) { list.Add(new Segment(marker, i, i + 2, 0, i + 2)); return list; }
                if (marker is 0x01 or >= 0xD0 and <= 0xD7) { list.Add(new Segment(marker, i, i + 2, 0, i + 2)); i += 2; continue; }
                var len = BinaryPrimitives.ReadUInt16BigEndian(b[(i + 2)..]);
                if (len < 2 || i + 2 + len > b.Length) throw new ArgumentException("segment JPEG tronqué");
                var end = i + 2 + len;
                if (marker == 0xDA)
                {
                    // Données compressées : jusqu'au prochain marqueur qui n'est ni un octet échappé (FF 00) ni un RSTn.
                    while (end + 1 < b.Length && !(b[end] == 0xFF && b[end + 1] != 0x00 && b[end + 1] is not (>= 0xD0 and <= 0xD7) && b[end + 1] != 0xFF)) end++;
                    if (end + 1 >= b.Length) throw new ArgumentException("JPEG sans fin d'image");
                }
                list.Add(new Segment(marker, i, i + 4, len - 2, end));
                i = end;
            }
            throw new ArgumentException("JPEG sans fin d'image");
        }

        /// <summary>Orientation EXIF (1 à 8) d'un contenu APP1 « Exif\0\0 » ; null si absente.</summary>
        private static int? JpegOrientation(ReadOnlySpan<byte> app1)
            => app1.Length > 6 && app1[..6].SequenceEqual("Exif\0\0"u8) ? TiffOrientation(app1[6..]) : null;

        private static int? TiffOrientation(ReadOnlySpan<byte> t)
        {
            if (t.Length < 8) return null;
            var le = t[0] == 'I' && t[1] == 'I';
            if (!le && !(t[0] == 'M' && t[1] == 'M')) return null;
            var ifd = (int)U32(t, le, 4);
            if (ifd < 8 || ifd + 2 > t.Length) return null;
            var count = U16(t, le, ifd);
            for (var k = 0; k < count; k++)
            {
                var e = ifd + 2 + 12 * k;
                if (e + 12 > t.Length) return null;
                if (U16(t, le, e) == 0x0112 && U16(t, le, e + 2) == 3) { var v = U16(t, le, e + 8); return v is >= 1 and <= 8 ? v : null; }
            }
            return null;
        }

        private static uint U32(ReadOnlySpan<byte> t, bool le, int o) => le ? BinaryPrimitives.ReadUInt32LittleEndian(t[o..]) : BinaryPrimitives.ReadUInt32BigEndian(t[o..]);
        private static ushort U16(ReadOnlySpan<byte> t, bool le, int o) => le ? BinaryPrimitives.ReadUInt16LittleEndian(t[o..]) : BinaryPrimitives.ReadUInt16BigEndian(t[o..]);

        /// <summary>TIFF minimal (petit-boutiste) : une seule entrée, l'orientation.</summary>
        private static byte[] MinimalTiff(int orientation)
            => new byte[] { (byte)'I', (byte)'I', 0x2A, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0 };

        private static (byte[]?, string?) StripJpeg(byte[] b)
        {
            var segments = JpegSegments(b);
            var orientation = segments.Where(s => s.Marker == 0xE1).Select(s => JpegOrientation(b.AsSpan(s.Start, s.Length))).FirstOrDefault(o => o != null) ?? 1;
            using var o = new MemoryStream(b.Length);
            o.Write(b, 0, 2);   // SOI
            var wroteOrientation = orientation == 1;
            foreach (var s in segments)
            {
                var keep = s.Marker switch
                {
                    0xE0 or 0xEE => true,                                                                  // JFIF, Adobe (couleurs)
                    0xE2 => b.AsSpan(s.Start, s.Length).StartsWith("ICC_PROFILE\0"u8),                     // profil ICC seul (pas MPF)
                    >= 0xE1 and <= 0xEF => false,                                                          // EXIF, XMP, IPTC, autres APPn
                    0xFE => false,                                                                         // commentaire
                    _ => true,
                };
                if (!wroteOrientation && s.Marker != 0xE0)
                {
                    var tiff = MinimalTiff(orientation);
                    var len = 2 + 6 + tiff.Length;
                    o.Write(new byte[] { 0xFF, 0xE1, (byte)(len >> 8), (byte)len });
                    o.Write("Exif\0\0"u8);
                    o.Write(tiff);
                    wroteOrientation = true;
                }
                if (keep) o.Write(b, s.Pos, s.End - s.Pos);
                if (s.Marker == 0xD9) break;   // tout ce qui suit la fin d'image (vignettes MPF, traînes) est retiré
            }
            return (o.ToArray(), null);
        }

        private static readonly string[] PngMetadata = { "tEXt", "zTXt", "iTXt", "eXIf", "tIME" };

        private static (byte[]?, string?) StripPng(byte[] b)
        {
            if (b.Length < 8) throw new ArgumentException("PNG trop court");
            using var o = new MemoryStream(b.Length);
            o.Write(b, 0, 8);
            var i = 8;
            while (i + 12 <= b.Length)
            {
                var len = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i));
                if (len < 0 || i + 12 + (long)len > b.Length) throw new ArgumentException("bloc PNG tronqué");
                var type = Encoding.ASCII.GetString(b, i + 4, 4);
                if (type == "eXIf" && TiffOrientation(b.AsSpan(i + 8, len)) is >= 2) return (null, Rotated);
                if (!PngMetadata.Contains(type)) o.Write(b, i, 12 + len);
                i += 12 + len;
                if (type == "IEND") break;
            }
            return (o.ToArray(), null);
        }

        private static (byte[]?, string?) StripWebp(byte[] b)
        {
            if (b.Length < 20 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WEBP") throw new ArgumentException("WebP illisible");
            var riffEnd = (int)Math.Min(8L + BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)), b.Length);
            using var o = new MemoryStream(b.Length);
            o.Write(b, 0, 12);
            var i = 12;
            var vp8x = -1;
            while (i + 8 <= riffEnd)
            {
                var type = Encoding.ASCII.GetString(b, i, 4);
                var len = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 4));
                var total = 8 + len + (len & 1);
                if (len < 0 || i + 8 + (long)len > riffEnd) throw new ArgumentException("bloc WebP tronqué");
                if (type == "EXIF")
                {
                    var t = b.AsSpan(i + 8, len);
                    if (t.StartsWith("Exif\0\0"u8)) t = t[6..];
                    if (TiffOrientation(t) is >= 2) return (null, Rotated);
                }
                if (type is not ("EXIF" or "XMP "))
                {
                    if (type == "VP8X") vp8x = (int)o.Position;
                    o.Write(b, i, Math.Min(total, riffEnd - i));
                }
                i += total;
            }
            var result = o.ToArray();
            if (vp8x >= 0) result[vp8x + 8] &= unchecked((byte)~0x0C);   // drapeaux EXIF (0x08) et XMP (0x04) retirés
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)(result.Length - 8));
            return (result, null);
        }
    }
}
