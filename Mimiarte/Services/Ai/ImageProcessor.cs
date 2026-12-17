using SkiaSharp;

namespace Mimiarte.Api.Services.Ai
{
    /// <summary>
    /// Traitements d'image côté serveur (SkiaSharp, licence MIT) pour la génération automatique :
    /// - version web : 2 400 px de grand côté au plus, WebP (comme le fait l'admin dans le navigateur) ;
    /// - fichier préparé pour l'agrandissement ×2 : ≤ 16,7 Mpx (sortie ≤ 67 Mpx), JPEG qualité 95 (≤ 20 Mo).
    /// </summary>
    public static class ImageProcessor
    {
        public const int WebMaxSide = 2400;
        public const long UpscaleMaxInputPixels = 16_700_000;   // × 4 (agrandissement ×2) ≤ 67 108 864

        public record Encoded(byte[] Bytes, int Width, int Height);

        public static (int Width, int Height) Size(byte[] bytes)
        {
            using var codec = SKCodec.Create(new SKMemoryStream(bytes)) ?? throw new InvalidOperationException("Image illisible.");
            return (codec.Info.Width, codec.Info.Height);
        }

        public static Encoded WebVersion(byte[] bytes, int quality = 86)
            => Resize(bytes, (w, h) => Math.Min(1.0, (double)WebMaxSide / Math.Max(w, h)), SKEncodedImageFormat.Webp, quality);

        public const long UpscaleMaxOutputPixels = 67_108_864;
        public const int UpscaleMaxSide = 16_384;

        /// <summary>
        /// Plus fort agrandissement possible (×4 ou ×2) pour une image de cette taille, dans les limites de kie.ai
        /// (sortie ≤ 67 Mpx et ≤ 16 384 px par côté). Au-delà de ×2, l'image est d'abord réduite (ForUpscale).
        /// </summary>
        public static int BestUpscaleFactor(int width, int height)
            => (long)width * height * 16 <= UpscaleMaxOutputPixels && Math.Max(width, height) * 4 <= UpscaleMaxSide ? 4 : 2;

        public static Encoded ForUpscale(byte[] bytes)
            => Resize(bytes, (w, h) => Math.Min(1.0, Math.Sqrt((double)UpscaleMaxInputPixels / ((long)w * h))), SKEncodedImageFormat.Jpeg, 95);

        /// <summary>
        /// Recadre au centre aux proportions exactes (largeur / hauteur), sans redimensionner. JPEG qualité 95.
        /// Sert quand le modèle d'image rend des proportions très légèrement différentes de celles demandées.
        /// </summary>
        public static Encoded CropToRatio(byte[] bytes, double ratio)
        {
            using var source = SKBitmap.Decode(bytes) ?? throw new InvalidOperationException("Image illisible.");
            int width = source.Width, height = source.Height;
            if ((double)width / height > ratio) width = (int)Math.Round(height * ratio);
            else height = (int)Math.Round(width / ratio);
            var left = (source.Width - width) / 2;
            var top = (source.Height - height) / 2;

            using var cropped = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
            if (!source.ExtractSubset(cropped, SKRectI.Create(left, top, width, height)))
                throw new InvalidOperationException("Recadrage impossible.");
            using var image = SKImage.FromBitmap(cropped);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95) ?? throw new InvalidOperationException("Encodage impossible.");
            return new Encoded(data.ToArray(), width, height);
        }

        private static Encoded Resize(byte[] bytes, Func<int, int, double> scaleFor, SKEncodedImageFormat format, int quality)
        {
            using var source = SKBitmap.Decode(bytes) ?? throw new InvalidOperationException("Image illisible.");
            var scale = scaleFor(source.Width, source.Height);
            var width = Math.Max(1, (int)Math.Floor(source.Width * scale));
            var height = Math.Max(1, (int)Math.Floor(source.Height * scale));

            SKBitmap target = source;
            if (width != source.Width || height != source.Height)
            {
                target = source.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque),
                    new SKSamplingOptions(SKCubicResampler.Mitchell)) ?? throw new InvalidOperationException("Redimensionnement impossible.");
            }
            try
            {
                using var image = SKImage.FromBitmap(target);
                using var data = image.Encode(format, quality) ?? throw new InvalidOperationException("Encodage impossible.");
                return new Encoded(data.ToArray(), width, height);
            }
            finally
            {
                if (!ReferenceEquals(target, source)) target.Dispose();
            }
        }
    }
}
