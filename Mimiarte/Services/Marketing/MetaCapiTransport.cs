using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace Mimiarte.Services.Marketing
{
    /// <summary>Résultat d'un envoi, sans aucune donnée personnelle ni jeton (message de Meta masqué et tronqué).</summary>
    public sealed record MetaCapiResult(bool Ok, int StatusCode, int? ErrorCode, int? ErrorSubcode, string? Message, int? EventsReceived)
    {
        /// <summary>Panne probable (réseau, 5xx, 429) : un nouvel essai a un sens. Une 4xx est une demande mal formée.</summary>
        public bool Transient => !Ok && (StatusCode == 0 || StatusCode == 429 || StatusCode >= 500);
        /// <summary>Signature servant à reconnaître « deux échecs identiques d'affilée » (règle erreurs API).</summary>
        public string Signature => $"{StatusCode}/{ErrorCode}/{ErrorSubcode}/{Message}";
    }

    /// <summary>Point d'envoi vers Meta : interface pour pouvoir le remplacer par un faux dans les tests.</summary>
    public interface IMetaCapiTransport
    {
        Task<MetaCapiResult> SendAsync(IReadOnlyList<JsonObject> events, CancellationToken ct);
    }

    /// <summary>
    /// POST https://graph.facebook.com/&lt;version&gt;/&lt;dataset&gt;/events, corps JSON { data, access_token,
    /// test_event_code? }. Le jeton est dans le CORPS (jamais dans l'adresse, que HttpClient journalise).
    /// </summary>
    public sealed class HttpMetaCapiTransport : IMetaCapiTransport
    {
        private static readonly Regex TokenLike = new(@"EAA[A-Za-z0-9]{10,}", RegexOptions.CultureInvariant);
        public const string ClientName = "MetaCapi";
        private readonly IHttpClientFactory _http;
        private readonly IOptionsMonitor<MetaCapiOptions> _options;
        private readonly IMetaCapiTokenProvider _token;

        public HttpMetaCapiTransport(IHttpClientFactory http, IOptionsMonitor<MetaCapiOptions> options, IMetaCapiTokenProvider token)
        {
            _http = http;
            _options = options;
            _token = token;
        }

        public async Task<MetaCapiResult> SendAsync(IReadOnlyList<JsonObject> events, CancellationToken ct)
        {
            var o = _options.CurrentValue;
            var token = _token.Current();
            if (token == null || !o.HasValidDataset) return new MetaCapiResult(false, -1, null, null, "API Conversions non configurée", null);

            var data = new JsonArray();
            foreach (var e in events) data.Add(e.DeepClone());
            var body = new JsonObject { ["data"] = data, ["access_token"] = token };
            if (!string.IsNullOrWhiteSpace(o.TestEventCode)) body["test_event_code"] = o.TestEventCode.Trim();

            try
            {
                using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                var client = _http.CreateClient(ClientName);
                using var resp = await client.PostAsync(o.EventsUri, content, ct).ConfigureAwait(false);
                var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return Parse((int)resp.StatusCode, text, token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return new MetaCapiResult(false, 0, null, null, "délai dépassé", null);
            }
            catch (HttpRequestException ex)
            {
                return new MetaCapiResult(false, 0, null, null, Clean(ex.Message, token), null);
            }
        }

        public static MetaCapiResult Parse(int status, string text, string? token)
        {
            int? code = null, sub = null, received = null;
            string? message = null;
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("events_received", out var r) && r.ValueKind == JsonValueKind.Number) received = r.GetInt32();
                    if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
                    {
                        if (err.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number) code = c.GetInt32();
                        if (err.TryGetProperty("error_subcode", out var s) && s.ValueKind == JsonValueKind.Number) sub = s.GetInt32();
                        if (err.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString();
                    }
                }
            }
            catch (JsonException)
            {
                message = "réponse illisible";
            }
            var ok = status >= 200 && status < 300 && code == null;
            return new MetaCapiResult(ok, status, code, sub, message == null ? null : Clean(message, token), received);
        }

        /// <summary>Masque tout ce qui ressemble à un jeton AVANT de tronquer (leçon « masquer avant de tronquer »).</summary>
        public static string Clean(string message, string? token)
        {
            var m = message;
            if (!string.IsNullOrEmpty(token)) m = m.Replace(token, "[jeton]");
            m = TokenLike.Replace(m, "[jeton]");
            return m.Length > 300 ? m.Substring(0, 300) + "…" : m;
        }
    }
}
