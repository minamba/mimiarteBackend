using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Mimiarte.Api.Services.Ai
{
    /// <summary>Résultat d'une tâche kie.ai terminée.</summary>
    public record KieResult(string TaskId, string Url, decimal Credits);

    public class KieException : Exception
    {
        /// <summary>Panne passagère côté kie.ai (service saturé, erreur 500…) : réessayer a un sens. Faux pour clé refusée, crédits épuisés, demande refusée.</summary>
        public bool Retryable { get; }

        public KieException(string message, bool retryable = true) : base(message) => Retryable = retryable;
    }

    /// <summary>
    /// Client de l'API kie.ai (https://docs.kie.ai) :
    /// - POST /api/v1/jobs/createTask puis GET /api/v1/jobs/recordInfo jusqu'à « success » ou « fail » ;
    /// - envoi de fichier (URL publique 24 h) pour l'agrandissement, qui exige une URL ;
    /// - GET /api/v1/chat/credit : solde.
    /// Attention : kie répond HTTP 200 même en cas d'erreur, c'est le champ « code » qui compte.
    /// </summary>
    public class KieClient
    {
        private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(4);
        private readonly HttpClient _http;
        private readonly AiOptions _options;
        private readonly ILogger<KieClient> _logger;

        public KieClient(HttpClient http, IOptionsSnapshot<AiOptions> options, ILogger<KieClient> logger)
        {
            _http = http;
            _options = options.Value;
            _logger = logger;
            _http.Timeout = TimeSpan.FromMinutes(5);   // téléchargements de fichiers HD
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.KieApiKey);

        /// <summary>Génère une image (texte → image) : renvoie l'identifiant de tâche.</summary>
        public Task<string> CreateImageTaskAsync(string model, string prompt, string aspectRatio, string resolution, CancellationToken ct)
            => CreateTaskAsync(new
            {
                model,
                input = new { prompt, aspect_ratio = aspectRatio, resolution, output_format = "jpg" },
            }, ct);

        /// <summary>Agrandit une image (URL publique, 20 Mo max, sortie ≤ 67 Mpx).</summary>
        public Task<string> CreateUpscaleTaskAsync(string imageUrl, int factor, CancellationToken ct)
            => CreateTaskAsync(new
            {
                model = "kie/image-upscale",
                input = new { image_url = imageUrl, upscale_factor = factor.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            }, ct);

        /// <summary>Attend la fin d'une tâche et renvoie l'URL du résultat et les crédits réellement consommés.</summary>
        public async Task<KieResult> WaitAsync(string taskId, TimeSpan timeout, CancellationToken ct)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                using var doc = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Base}/api/v1/jobs/recordInfo?taskId={Uri.EscapeDataString(taskId)}"), ct);
                var data = doc.RootElement.GetProperty("data");
                var state = Str(data, "state");
                if (state == "success")
                {
                    var result = Str(data, "resultJson") ?? throw new KieException("kie.ai : résultat vide.");
                    using var json = JsonDocument.Parse(result);
                    var url = json.RootElement.GetProperty("resultUrls").EnumerateArray().Select(u => u.GetString()).FirstOrDefault(u => !string.IsNullOrEmpty(u))
                        ?? throw new KieException("kie.ai : aucune URL de résultat.");
                    var credits = data.TryGetProperty("creditsConsumed", out var c) && c.TryGetDecimal(out var v) ? v : 0;
                    return new KieResult(taskId, url, credits);
                }
                if (state == "fail")
                    throw new KieException($"kie.ai : échec de la tâche ({Str(data, "failMsg") ?? Str(data, "failCode") ?? "raison inconnue"}).");
                if (DateTime.UtcNow > deadline)
                    throw new KieException("kie.ai : la tâche n'a pas abouti dans le temps imparti.");
                await Task.Delay(PollEvery, ct);
            }
        }

        /// <summary>Envoie un fichier chez kie.ai et renvoie son URL publique (supprimée après 24 h).</summary>
        public async Task<string> UploadAsync(byte[] bytes, string fileName, string contentType, CancellationToken ct)
        {
            // Le serveur de fichiers de kie.ai exige des noms de champs ENTRE GUILLEMETS (name="file").
            // Par défaut, .NET écrit name=file sans guillemets et ajoute filename*= : kie répond alors 500
            // « Content-Disposition header in FormData part is missing a name ». Les en-têtes sont donc écrits à la main.
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = "\"file\"", FileName = $"\"{fileName}\"" };
            form.Add(file);
            form.Add(FormField("uploadPath", "mimiarte"));
            form.Add(FormField("fileName", fileName));
            using var doc = await SendAsync(new HttpRequestMessage(HttpMethod.Post, _options.KieUploadUrl) { Content = form }, ct);
            return Str(doc.RootElement.GetProperty("data"), "downloadUrl") ?? throw new KieException("kie.ai : URL du fichier envoyé absente.");
        }

        /// <summary>Champ texte d'un formulaire, au format attendu par kie.ai : nom entre guillemets, sans Content-Type.</summary>
        private static StringContent FormField(string name, string value)
        {
            var field = new StringContent(value);
            field.Headers.ContentType = null;
            field.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = $"\"{name}\"" };
            return field;
        }

        public async Task<decimal?> GetCreditsAsync(CancellationToken ct)
        {
            try
            {
                using var doc = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Base}/api/v1/chat/credit"), ct);
                return doc.RootElement.GetProperty("data").GetDecimal();
            }
            catch (Exception ex) when (ex is KieException or HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning("Solde kie.ai indisponible : {Message}", ex.Message);
                return null;
            }
        }

        /// <summary>Télécharge un résultat (fichiers kie conservés ~14 jours : on les rapatrie tout de suite).</summary>
        public async Task<byte[]> DownloadAsync(string url, CancellationToken ct)
        {
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) throw new KieException($"kie.ai : téléchargement impossible ({(int)response.StatusCode}).");
            return await response.Content.ReadAsByteArrayAsync(ct);
        }

        // ------------------------------------------------------------------ outils
        private string Base => _options.KieBaseUrl.TrimEnd('/');

        private async Task<string> CreateTaskAsync(object body, CancellationToken ct)
        {
            using var doc = await SendAsync(new HttpRequestMessage(HttpMethod.Post, $"{Base}/api/v1/jobs/createTask") { Content = JsonContent.Create(body) }, ct);
            return Str(doc.RootElement.GetProperty("data"), "taskId") ?? throw new KieException("kie.ai : identifiant de tâche absent.");
        }

        private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!IsConfigured) throw new KieException("Clé kie.ai absente (Ai:KieApiKey).");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.KieApiKey);
            using (request)
            using (var response = await _http.SendAsync(request, ct))
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                JsonDocument doc;
                try { doc = JsonDocument.Parse(text); }
                catch (JsonException) { throw new KieException($"kie.ai : réponse illisible ({(int)response.StatusCode})."); }
                var code = doc.RootElement.TryGetProperty("code", out var c) && c.TryGetInt32(out var v) ? v : (int)response.StatusCode;
                if (code != 200)
                {
                    var msg = Str(doc.RootElement, "msg") ?? "erreur inconnue";
                    // Le détail (« error ») dit la vraie cause : sans lui, une demande mal formée ressemble à une panne passagère.
                    if (Str(doc.RootElement, "error") is { Length: > 0 } detail) msg = $"{msg} : {detail}";
                    doc.Dispose();
                    throw new KieException(code switch
                    {
                        401 => "kie.ai refuse la clé API.",
                        402 => "Crédits kie.ai insuffisants : rechargez votre compte.",
                        422 => $"kie.ai refuse la demande : {msg}",
                        429 => "kie.ai : trop de demandes, réessayez dans un instant.",
                        _ => $"kie.ai momentanément indisponible ({msg}, {code}).",
                    }, retryable: code is not (401 or 402 or 422));
                }
                return doc;
            }
        }

        private static string? Str(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}
