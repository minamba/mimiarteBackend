using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Mimiarte.Api.Services.Social
{
    /// <summary>Erreur renvoyée par l'API Meta : on garde le message EXACT (champ error.message) et le code.</summary>
    public sealed class MetaApiException : Exception
    {
        public int? Code { get; }
        public int? Subcode { get; }
        public int HttpStatus { get; }
        public MetaApiException(string message, int httpStatus, int? code = null, int? subcode = null) : base(message)
        { HttpStatus = httpStatus; Code = code; Subcode = subcode; }

        /// <summary>Texte pour l'admin et le journal (jamais de jeton dedans).</summary>
        public string Display => $"Meta {HttpStatus}" + (Code is null ? "" : $" (code {Code}" + (Subcode is null ? ")" : $", sous-code {Subcode})")) + " : " + Message;
    }

    /// <summary>Accès Graph minimal (GET / POST formulaire). Interface pour pouvoir simuler Meta dans les tests.</summary>
    public interface IInstagramGraph
    {
        bool IsConfigured { get; }
        string? IgUserId { get; }
        Task<JsonObject> GetAsync(string path, IDictionary<string, string> query, CancellationToken ct);
        Task<JsonObject> PostAsync(string path, IDictionary<string, string> form, CancellationToken ct);
    }

    /// <summary>
    /// Client Instagram Graph (graph.facebook.com, jeton utilisateur système). Jeton dans l'en-tête
    /// <c>Authorization: Bearer</c> (jamais dans l'URL), appsecret_proof (HMAC-SHA256 du jeton par le secret de l'app)
    /// en paramètre de chaque appel.
    /// </summary>
    public sealed class InstagramGraphClient : IInstagramGraph
    {
        private readonly HttpClient _http;
        private readonly InstagramOptions _o;
        private readonly string? _token;

        public InstagramGraphClient(HttpClient http, IOptions<InstagramOptions> options)
        {
            _http = http;
            _o = options.Value;
            _token = _o.ResolveToken();
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_token) && !string.IsNullOrWhiteSpace(_o.IgUserId);
        public string? IgUserId => _o.IgUserId;

        public Task<JsonObject> GetAsync(string path, IDictionary<string, string> query, CancellationToken ct)
            => SendAsync(HttpMethod.Get, path, query, ct);

        public Task<JsonObject> PostAsync(string path, IDictionary<string, string> form, CancellationToken ct)
            => SendAsync(HttpMethod.Post, path, form, ct);

        public static string AppSecretProof(string token, string secret)
        {
            using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        }

        private async Task<JsonObject> SendAsync(HttpMethod method, string path, IDictionary<string, string> args, CancellationToken ct)
        {
            if (!IsConfigured) throw new InvalidOperationException("Connexion Instagram non configurée.");
            // Jamais de jeton dans l'URL ni dans le corps (B006) : les journaux d'IHttpClientFactory écrivent l'URI.
            // On retire aussi un access_token qu'un appelant passerait par erreur.
            var all = new Dictionary<string, string>(args.Where(kv => kv.Key != "access_token"));
            if (!string.IsNullOrWhiteSpace(_o.AppSecret)) all["appsecret_proof"] = AppSecretProof(_token!, _o.AppSecret!);

            var url = $"{_o.GraphBaseUrl.TrimEnd('/')}/{_o.GraphVersion}/{path.TrimStart('/')}";
            using var req = new HttpRequestMessage(method, method == HttpMethod.Get && all.Count > 0 ? url + "?" + Encode(all) : url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (method != HttpMethod.Get) req.Content = new FormUrlEncodedContent(all);

            using var res = await _http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            JsonObject? json = null;
            try { json = JsonNode.Parse(body) as JsonObject; } catch (JsonException) { }

            if (json?["error"] is JsonObject err)
                throw new MetaApiException(
                    ((string?)err["message"] ?? "erreur sans message")
                        + (err["error_user_msg"] is null ? "" : " / " + (string?)err["error_user_msg"]),
                    (int)res.StatusCode, (int?)err["code"], (int?)err["error_subcode"]);
            if (!res.IsSuccessStatusCode || json is null)
                throw new MetaApiException("réponse inattendue : " + Truncate(body, 300), (int)res.StatusCode);
            return json;
        }

        private static string Encode(IDictionary<string, string> q) =>
            string.Join("&", q.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));

        private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";

        internal static string Ts(DateTime utc) =>
            new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    }
}
