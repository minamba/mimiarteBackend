using System;
using System.IO;
using Microsoft.Extensions.Options;

namespace Mimiarte.Services.Marketing
{
    /// <summary>Fournit le jeton de l'API Conversions sans jamais l'écrire nulle part (ni journal, ni erreur).</summary>
    public interface IMetaCapiTokenProvider
    {
        /// <summary>Le jeton, ou null s'il n'y en a pas (l'envoi est alors coupé).</summary>
        string? Current();
    }

    public sealed class MetaCapiTokenProvider : IMetaCapiTokenProvider
    {
        private readonly IOptionsMonitor<MetaCapiOptions> _options;
        private readonly object _lock = new();
        private string? _cachedPath;
        private DateTime _cachedStamp;
        private string? _cachedToken;

        public MetaCapiTokenProvider(IOptionsMonitor<MetaCapiOptions> options) => _options = options;

        public string? Current()
        {
            var o = _options.CurrentValue;
            if (!string.IsNullOrWhiteSpace(o.AccessTokenFile))
            {
                var fromFile = ReadFile(o.AccessTokenFile.Trim());
                if (fromFile != null) return fromFile;
            }
            var env = o.AccessToken?.Trim();
            return string.IsNullOrEmpty(env) ? null : env;
        }

        private string? ReadFile(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return null;
                lock (_lock)
                {
                    if (_cachedPath == path && _cachedStamp == info.LastWriteTimeUtc) return _cachedToken;
                    var text = File.ReadAllText(path).Trim().Trim('"');
                    _cachedPath = path;
                    _cachedStamp = info.LastWriteTimeUtc;
                    _cachedToken = text.Length == 0 || text.Contains('\n') || text.Contains(' ') ? null : text;
                    return _cachedToken;
                }
            }
            catch (Exception)
            {
                return null; // fichier illisible : envoi coupé, sans détail (le chemin peut être journalisé ailleurs)
            }
        }
    }
}
