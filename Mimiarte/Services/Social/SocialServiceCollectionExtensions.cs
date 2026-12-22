using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Services.Social
{
    /// <summary>
    /// Enregistrement de l'onglet Réseaux. Dans Program.cs : <c>builder.Services.AddSocialNetworks(builder.Configuration);</c>
    /// et <c>AddScoped&lt;ISocialPostStore, Mimiarte.Dal.Repositories.SocialPostRepository&gt;()</c>.
    /// </summary>
    public static class SocialServiceCollectionExtensions
    {
        public const string ThumbnailClient = "social-thumbnails";
        public const long MaxThumbnailBytes = 2 * 1024 * 1024;

        public static IServiceCollection AddSocialNetworks(this IServiceCollection services, IConfiguration config)
        {
            services.AddOptions<InstagramOptions>()
                .Bind(config.GetSection(InstagramOptions.Section))
                .PostConfigure(o => o.WithEnvironment(Environment.GetEnvironmentVariable));
            services.AddOptions<SocialServiceKeyOptions>()
                .Bind(config.GetSection(SocialServiceKeyOptions.Section))
                .PostConfigure(o => o.Key ??= string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SOCIAL_SERVICE_KEY"))
                    ? null : Environment.GetEnvironmentVariable("SOCIAL_SERVICE_KEY")!.Trim());
            services.AddMemoryCache();
            // Jeton dans l'en-tête Authorization : valeur masquée si les en-têtes sont journalisés (niveau Trace, .NET 8).
            services.AddHttpClient<IInstagramGraph, InstagramGraphClient>(c => c.Timeout = TimeSpan.FromSeconds(30))
                .RedactLoggedHeaders(new[] { "Authorization" });
            // Miniatures : CDN de Meta seulement, sans redirection (défense en profondeur, remarque d'Omar).
            services.AddHttpClient(ThumbnailClient, c => c.Timeout = TimeSpan.FromSeconds(20))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            services.AddScoped<InstagramStatsService>(sp =>
            {
                var http = sp.GetRequiredService<IHttpClientFactory>();
                return new InstagramStatsService(sp.GetRequiredService<IInstagramGraph>(), sp.GetRequiredService<IMemoryCache>(),
                    sp.GetRequiredService<IOptions<InstagramOptions>>(), null, sp.GetRequiredService<ISocialPostStore>(),
                    (url, ct) => DownloadThumbnailAsync(http.CreateClient(ThumbnailClient), url, ct));
            });
            services.AddScoped<InstagramPublisher>(sp => new InstagramPublisher(
                sp.GetRequiredService<IInstagramGraph>(), sp.GetRequiredService<IOptions<InstagramOptions>>()));
            services.AddScoped<SocialPlanningService>(sp => new SocialPlanningService(
                sp.GetRequiredService<ISocialPostStore>(), sp.GetRequiredService<IOptions<InstagramOptions>>()));
            services.AddScoped<SocialPublishingRun>(sp => new SocialPublishingRun(
                sp.GetRequiredService<ISocialPostStore>(), sp.GetRequiredService<InstagramPublisher>()));
            services.AddScoped<ISocialConnector, InstagramConnector>();
            foreach (var n in new[] { SocialNetworks.Facebook, SocialNetworks.X, SocialNetworks.YouTube, SocialNetworks.TikTok })
                services.AddScoped<ISocialConnector>(_ => new EmptyConnector(n));
            services.AddHostedService<SocialPublishingWorker>();
            services.AddHostedService<SocialSnapshotWorker>();
            return services;
        }

        /// <summary>Domaines des CDN de Meta d'où viennent les miniatures (sous-domaines compris).</summary>
        public static readonly string[] ThumbnailHosts = { "cdninstagram.com", "fbcdn.net" };

        /// <summary>HTTPS ET hôte = un CDN de Meta (ou un de ses sous-domaines) ; « fbcdn.net.exemple.com » est refusé.</summary>
        public static bool IsAllowedThumbnailUrl(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
            && ThumbnailHosts.Any(h => u.IdnHost.Equals(h, StringComparison.OrdinalIgnoreCase)
                || u.IdnHost.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

        /// <summary>Miniature d'une story (CDN Meta, HTTPS) : image seulement, 2 Mo au plus ; null en cas d'échec.</summary>
        internal static async Task<(byte[] Bytes, string Type)?> DownloadThumbnailAsync(HttpClient http, string url, CancellationToken ct)
        {
            if (!IsAllowedThumbnailUrl(url)) return null;
            var u = new Uri(url);
            try
            {
                using var res = await http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct);
                var type = res.Content.Headers.ContentType?.MediaType;
                if (!res.IsSuccessStatusCode || type is null || !type.StartsWith("image/")) return null;
                if (res.Content.Headers.ContentLength > MaxThumbnailBytes) return null;
                var bytes = await res.Content.ReadAsByteArrayAsync(ct);
                return bytes.Length is > 0 and <= (int)MaxThumbnailBytes ? (bytes, type) : null;
            }
            catch (HttpRequestException) { return null; }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return null; }
        }
    }

    /// <summary>
    /// Clé de service de l'équipe (lecture et écriture du planning sans compte admin). Jamais dans le dépôt :
    /// variable SOCIAL_SERVICE_KEY sur le serveur. Absente = API de service fermée (401).
    /// </summary>
    public sealed class SocialServiceKeyOptions
    {
        public const string Section = "Social:Service";
        public string? Key { get; set; }
        public const int MinLength = 32;

        public bool IsValid(string? presented)
        {
            if (string.IsNullOrEmpty(Key) || Key.Length < MinLength || string.IsNullOrEmpty(presented)) return false;
            var a = System.Text.Encoding.UTF8.GetBytes(Key);
            var b = System.Text.Encoding.UTF8.GetBytes(presented);
            return a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
        }
    }
}
