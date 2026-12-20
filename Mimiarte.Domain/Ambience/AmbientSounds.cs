namespace Mimiarte.Domain.Ambience
{
    /// <summary>
    /// Son d'ambiance importé dans l'admin (« Son d'ambiance », demande de l'utilisateur 20/12/2026) : fond sonore sans
    /// paroles ni instrument, joué en boucle dans l'exposition des collections auxquelles il est attribué. Une collection
    /// sans son attribué garde l'ambiance par défaut des expositions (générée dans le navigateur).
    /// </summary>
    public sealed class AmbientSoundRecord
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>Adresse publique du fichier, ex. « /media/ambiances/3f…a1.mp3 » (nom = sha256 du contenu).</summary>
        public string FilePath { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long Bytes { get; set; }
        public string Sha256 { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Formats audio acceptés, reconnus à leurs premiers octets (jamais à l'extension annoncée).</summary>
    public static class AudioFormats
    {
        /// <summary>25 Mo : une boucle d'ambiance de plusieurs minutes en MP3 / OGG tient largement.</summary>
        public const long MaxBytes = 25L * 1024 * 1024;
        public const int MaxNameLength = 120;

        /// <summary>(extension, type MIME) du fichier, ou null s'il n'est pas un fichier audio accepté.</summary>
        public static (string Extension, string ContentType)? Detect(ReadOnlySpan<byte> b)
        {
            if (b.Length < 12) return null;
            if (b[0] == (byte)'I' && b[1] == (byte)'D' && b[2] == (byte)'3') return ("mp3", "audio/mpeg");
            if (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0) return ("mp3", "audio/mpeg");               // trame MPEG sans balise ID3
            if (b[0] == (byte)'O' && b[1] == (byte)'g' && b[2] == (byte)'g' && b[3] == (byte)'S') return ("ogg", "audio/ogg");
            if (b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F'
                && b[8] == (byte)'W' && b[9] == (byte)'A' && b[10] == (byte)'V' && b[11] == (byte)'E') return ("wav", "audio/wav");
            if (b[0] == (byte)'f' && b[1] == (byte)'L' && b[2] == (byte)'a' && b[3] == (byte)'C') return ("flac", "audio/flac");
            if (b[4] == (byte)'f' && b[5] == (byte)'t' && b[6] == (byte)'y' && b[7] == (byte)'p') return ("m4a", "audio/mp4");
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return ("webm", "audio/webm");
            return null;
        }

        /// <summary>Nom affiché : espaces resserrés, 120 caractères au plus ; vide → null.</summary>
        public static string? CleanName(string? name)
        {
            var s = string.Join(' ', (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (s.Length == 0) return null;
            return s.Length > MaxNameLength ? s[..MaxNameLength] : s;
        }
    }
}
