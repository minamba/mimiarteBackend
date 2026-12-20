using System.Text;

namespace Mimiarte.Domain.Fulfillment
{
    /// <summary>Ce qu'on lit dans un JPEG (contenu réel, pas l'extension).</summary>
    public sealed record JpegInfo(int Width, int Height, int BitsPerSample, int Components, bool HasIccProfile, string? IccDescription);

    /// <summary>
    /// Règles de dépôt d'un fichier signé (lot B, 20/12/2026), fonctions pures : lecture du JPEG et contrôles.
    /// Le fichier signé est le HD non signé avec le M posé : JPEG RGB 8 bits, sRGB, ≤ 100 Mo, mêmes pixels que le HD.
    /// </summary>
    public static class SignedFileRules
    {
        public const long MaxBytes = 100L * 1024 * 1024;

        /// <summary>Lit l'en-tête d'un JPEG (SOF, profil ICC). Null si ce n'est pas un JPEG lisible.</summary>
        public static JpegInfo? ReadJpeg(Stream s)
        {
            if (s.ReadByte() != 0xFF || s.ReadByte() != 0xD8) return null;
            var icc = new List<(int Seq, byte[] Data)>();
            while (true)
            {
                int b;
                do { b = s.ReadByte(); } while (b == 0xFF);   // octets de remplissage
                if (b < 0) return null;
                var marker = b;
                if (marker == 0xD9 || marker == 0xDA) return null;   // fin ou données avant tout SOF
                if (marker is >= 0xD0 and <= 0xD7 or 0x01) continue;
                var len = (s.ReadByte() << 8) | s.ReadByte();
                if (len < 2) return null;
                var data = new byte[len - 2];
                if (ReadExactly(s, data) < data.Length) return null;

                if (marker == 0xE2 && data.Length > 14 && Encoding.ASCII.GetString(data, 0, 12) == "ICC_PROFILE\0")
                    icc.Add((data[12], data[14..]));

                // SOF0..SOF15 sauf DHT (C4), JPG (C8), DAC (CC)
                if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
                {
                    if (data.Length < 6) return null;
                    var bits = data[0];
                    var height = (data[1] << 8) | data[2];
                    var width = (data[3] << 8) | data[4];
                    var components = data[5];
                    // Le profil ICC est placé avant le SOF (APP2) : tout est lu à ce stade.
                    byte[]? profile = icc.Count == 0 ? null : icc.OrderBy(c => c.Seq).SelectMany(c => c.Data).ToArray();
                    return new JpegInfo(width, height, bits, components, profile != null, profile == null ? null : IccDescription(profile));
                }
            }
        }

        private static int ReadExactly(Stream s, byte[] buffer)
        {
            var total = 0;
            while (total < buffer.Length)
            {
                var n = s.Read(buffer, total, buffer.Length - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        /// <summary>Texte de la balise « desc » d'un profil ICC (v2 : « desc » ASCII ; v4 : « mluc » UTF-16BE).</summary>
        public static string? IccDescription(byte[] p)
        {
            if (p.Length < 132) return null;
            var count = BigEndian(p, 128);
            for (var i = 0; i < count && 132 + i * 12 + 12 <= p.Length; i++)
            {
                var at = 132 + i * 12;
                if (Encoding.ASCII.GetString(p, at, 4) != "desc") continue;
                var offset = BigEndian(p, at + 4);
                var size = BigEndian(p, at + 8);
                if (offset < 0 || size < 12 || offset + size > p.Length) return null;
                var type = Encoding.ASCII.GetString(p, offset, 4);
                if (type == "desc")
                {
                    var n = BigEndian(p, offset + 8);
                    if (n <= 0 || offset + 12 + n > p.Length) return null;
                    return Encoding.ASCII.GetString(p, offset + 12, n).TrimEnd('\0');
                }
                if (type == "mluc")
                {
                    var records = BigEndian(p, offset + 8);
                    if (records <= 0) return null;
                    var len = BigEndian(p, offset + 16 + 4);
                    var start = BigEndian(p, offset + 16 + 8);
                    if (len <= 0 || offset + start + len > p.Length) return null;
                    return Encoding.BigEndianUnicode.GetString(p, offset + start, len).TrimEnd('\0');
                }
                return null;
            }
            return null;
        }

        private static int BigEndian(byte[] p, int at)
            => at + 4 > p.Length ? -1 : (p[at] << 24) | (p[at + 1] << 16) | (p[at + 2] << 8) | p[at + 3];

        /// <summary>
        /// Contrôle d'un dépôt. Renvoie le message de refus précis, ou null si le fichier est accepté.
        /// </summary>
        public static string? Check(string tranche, JpegInfo? jpeg, long bytes, string sha256, int? hdWidth, int? hdHeight, string? hdSha256)
        {
            if (!SignatureTranche.IsValid(tranche)) return $"Tranche « {tranche} » inconnue : P, M ou G.";
            if (hdWidth is not > 0 || hdHeight is not > 0) return "Cette œuvre n’a pas de fichier HD : déposez d’abord le HD non signé.";
            if (bytes > MaxBytes) return "Le fichier dépasse 100 Mo (limite du fournisseur d’impression).";
            if (jpeg == null) return "Ce fichier n’est pas un JPEG (type lu dans le contenu).";
            if (jpeg.BitsPerSample != 8 || jpeg.Components != 3)
                return $"Le JPEG doit être en RGB 8 bits (lu : {jpeg.Components} composante(s), {jpeg.BitsPerSample} bits).";
            if (jpeg.HasIccProfile && (jpeg.IccDescription == null || !jpeg.IccDescription.Contains("sRGB", StringComparison.Ordinal)))
                return $"Profil couleur refusé (« {jpeg.IccDescription ?? "illisible"} ») : le fichier doit être en sRGB.";
            if (jpeg.Width != hdWidth || jpeg.Height != hdHeight)
                return $"Dimensions {jpeg.Width} × {jpeg.Height} différentes du HD ({hdWidth} × {hdHeight}) : le fichier signé doit être le HD avec le M posé, à la même taille.";
            if (hdSha256 != null && string.Equals(sha256, hdSha256, StringComparison.OrdinalIgnoreCase))
                return "Ce fichier est le HD non signé (même empreinte) : déposez la version signée.";
            return null;
        }
    }
}
