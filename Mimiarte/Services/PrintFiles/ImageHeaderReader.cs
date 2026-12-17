namespace Mimiarte.Api.Services.PrintFiles
{
    /// <summary>
    /// Lit le format et les dimensions réelles d'une image dans son en-tête (JPEG, PNG, TIFF), sans la décoder :
    /// rapide même pour un fichier de 100 Mo, et indépendant de ce que déclare le navigateur.
    /// </summary>
    public static class ImageHeaderReader
    {
        public record ImageInfo(string Extension, string ContentType, int Width, int Height);

        /// <summary>Null si le fichier n'est pas une image JPEG, PNG ou TIFF lisible. Le flux doit permettre Seek.</summary>
        public static ImageInfo? Read(Stream stream)
        {
            if (!stream.CanSeek) throw new ArgumentException("Le flux doit permettre le déplacement (Seek).", nameof(stream));
            stream.Position = 0;
            var head = new byte[8];
            if (stream.Read(head, 0, 8) < 8) return null;

            try
            {
                if (head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47) return ReadPng(stream);
                if (head[0] == 0xFF && head[1] == 0xD8) return ReadJpeg(stream);
                if ((head[0] == 0x49 && head[1] == 0x49 && head[2] == 0x2A && head[3] == 0x00)
                    || (head[0] == 0x4D && head[1] == 0x4D && head[2] == 0x00 && head[3] == 0x2A))
                    return ReadTiff(stream, littleEndian: head[0] == 0x49);
            }
            catch (EndOfStreamException) { }
            catch (IOException) { }
            return null;
        }

        // PNG : bloc IHDR juste après la signature (largeur et hauteur sur 4 octets, poids fort en premier).
        private static ImageInfo? ReadPng(Stream s)
        {
            s.Position = 16;
            var w = ReadUInt32(s, littleEndian: false);
            var h = ReadUInt32(s, littleEndian: false);
            return Valid(".png", "image/png", w, h);
        }

        // JPEG : on parcourt les segments jusqu'au marqueur SOF (début d'image) qui contient les dimensions.
        private static ImageInfo? ReadJpeg(Stream s)
        {
            s.Position = 2;
            while (s.Position < s.Length)
            {
                int b;
                do { b = s.ReadByte(); } while (b != 0xFF && b != -1);       // cherche un marqueur
                do { b = s.ReadByte(); } while (b == 0xFF);                   // octets de remplissage
                if (b == -1 || b == 0xD9 || b == 0xDA) return null;          // fin d'image / début des données : pas de SOF
                if (b == 0x01 || (b >= 0xD0 && b <= 0xD7)) continue;         // marqueurs sans longueur
                var length = ReadUInt16(s, littleEndian: false);
                if (length < 2) return null;
                var isSof = b >= 0xC0 && b <= 0xCF && b != 0xC4 && b != 0xC8 && b != 0xCC;
                if (isSof)
                {
                    s.ReadByte();                                             // précision
                    var h = ReadUInt16(s, littleEndian: false);
                    var w = ReadUInt16(s, littleEndian: false);
                    return Valid(".jpg", "image/jpeg", w, h);
                }
                s.Position += length - 2;
            }
            return null;
        }

        // TIFF : première IFD, balises 256 (largeur) et 257 (hauteur).
        private static ImageInfo? ReadTiff(Stream s, bool littleEndian)
        {
            s.Position = 4;
            var ifd = ReadUInt32(s, littleEndian);
            if (ifd >= s.Length) return null;
            s.Position = ifd;
            var count = ReadUInt16(s, littleEndian);
            long w = 0, h = 0;
            for (var i = 0; i < count && (w == 0 || h == 0); i++)
            {
                var tag = ReadUInt16(s, littleEndian);
                var type = ReadUInt16(s, littleEndian);
                ReadUInt32(s, littleEndian);                                  // nombre de valeurs
                var value = type == 3 ? ReadUInt16(s, littleEndian) : ReadUInt32(s, littleEndian);
                if (type == 3) ReadUInt16(s, littleEndian);                   // complète les 4 octets de valeur
                if (tag == 256) w = value;
                else if (tag == 257) h = value;
            }
            return Valid(".tif", "image/tiff", w, h);
        }

        private static ImageInfo? Valid(string ext, string type, long w, long h)
            => w is > 0 and < 100_000 && h is > 0 and < 100_000 ? new ImageInfo(ext, type, (int)w, (int)h) : null;

        private static int ReadUInt16(Stream s, bool littleEndian)
        {
            var a = s.ReadByte(); var b = s.ReadByte();
            if (a < 0 || b < 0) throw new EndOfStreamException();
            return littleEndian ? a | (b << 8) : (a << 8) | b;
        }

        private static long ReadUInt32(Stream s, bool littleEndian)
        {
            var bytes = new byte[4];
            if (s.Read(bytes, 0, 4) < 4) throw new EndOfStreamException();
            if (!littleEndian) Array.Reverse(bytes);
            return BitConverter.ToUInt32(bytes, 0);
        }
    }
}
