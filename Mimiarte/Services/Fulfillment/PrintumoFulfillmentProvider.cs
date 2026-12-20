using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Fulfillment;

namespace Mimiarte.Api.Services.Fulfillment
{
    /// <summary>
    /// Adaptateur Printumo (https://printumo.com/api-docs, API v1).
    /// - Envoi : POST /api_image_orders (image par URL, type d'impression, taille, cadre, passe-partout, market), réponse 202.
    /// - Suivi : GET /api_image_orders/{id} puis la commande liée dans GET /orders (statut, colis, suivi).
    /// - Notifications : signées HMAC-SHA256 (clé API) dans X-Printumo-Signature ; envoyées UNE seule fois
    ///   (pas de nouvel essai) : la relecture par GetOrderAsync sert de secours. La clé sandbox n'en envoie pas.
    /// Notre identifiant de suivi = api_image_order_id (connu dès l'envoi).
    /// </summary>
    public class PrintumoFulfillmentProvider : IFulfillmentProvider
    {
        public const string ProviderName = "printumo";
        private const int MaxOrderPages = 5;   // recherche de la commande liée dans les commandes récentes

        private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

        private readonly HttpClient _http;
        private readonly PrintumoOptions _options;
        private readonly ILogger<PrintumoFulfillmentProvider> _logger;

        public PrintumoFulfillmentProvider(HttpClient http, IOptionsSnapshot<FulfillmentOptions> options, ILogger<PrintumoFulfillmentProvider> logger)
        {
            _http = http;
            _options = options.Value.Printumo;
            _logger = logger;
            _http.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/') + "/");
            _http.Timeout = TimeSpan.FromSeconds(30);
            if (!string.IsNullOrWhiteSpace(_options.ApiKey))
                _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }

        public string Name => ProviderName;
        public string DisplayName => "Printumo";
        public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey);

        public bool Supports(PrintSpec spec) => TryMap(spec, out _, out _);

        // ------------------------------------------------------------------ envoi
        public async Task<FulfillmentSubmitResult> SubmitAsync(FulfillmentOrderRequest request, CancellationToken ct = default)
        {
            EnsureConfigured();
            var wrapping = CanvasWrapping(request.Items);
            var lines = request.Items.Select(item =>
            {
                if (!TryMap(item.Spec, out var line, out var missing))
                    throw new FulfillmentException($"Produit non disponible chez Printumo ({item.Spec}) : {missing}.");
                line["image_url"] = item.ImageUrl;
                line["quantity"] = item.Quantity;
                if (wrapping != null && IsCanvas(item.Spec)) line["canvas_wrapping"] = wrapping;
                return line;
            }).ToList();

            var a = request.Address;
            var body = new Dictionary<string, object?>
            {
                ["line_items"] = lines,
                ["shipping_address"] = new Dictionary<string, object?>
                {
                    ["email"] = a.Email,
                    ["first_name"] = a.FirstName,
                    ["last_name"] = a.LastName,
                    ["company_name"] = a.Company,
                    ["address1"] = a.Line1,
                    ["address2"] = a.Line2,
                    ["city"] = a.City,
                    ["postcode"] = a.PostalCode,
                    ["country_code"] = a.CountryCode.ToUpperInvariant(),
                    ["phone_number"] = a.Phone,
                },
            };
            if (!string.IsNullOrWhiteSpace(request.WebhookUrl)) body["webhook_url"] = request.WebhookUrl;

            using var response = await _http.PostAsJsonAsync("api_image_orders", body, Json, ct);
            using var doc = await ReadAsync(response, $"commande {request.Reference}", ct);
            // Réponse réelle : {"success":true,"data":{"id":731,"status":"completed",…}} ;
            // la documentation montre aussi {"api_image_order_id":…} à la racine : les deux sont acceptés.
            var root = doc.RootElement;
            var payload = Data(root);
            var id = Str(root, "api_image_order_id") ?? Str(payload, "api_image_order_id") ?? Str(payload, "id")
                ?? throw new FulfillmentException("Réponse Printumo inattendue : identifiant de commande absent.");

            var warnings = new List<string>();
            if ((root.TryGetProperty("warnings", out var w) || payload.TryGetProperty("warnings", out w)) && w.ValueKind == JsonValueKind.Array)
                foreach (var item in w.EnumerateArray())
                    warnings.Add(item.ValueKind == JsonValueKind.String ? item.GetString()! : Str(item, "message") ?? Str(item, "code") ?? item.ToString());

            _logger.LogInformation("Commande {Reference} transmise à Printumo ({Id}).", request.Reference, id);
            var status = Str(payload, "status") is { } st ? MapImageOrderStatus(st) : FulfillmentStatus.Submitted;
            return new FulfillmentSubmitResult(Name, id, status, warnings);
        }

        public const string CanvasEdgeColorMissing = "Couleur du bord de toile non réglée (Fulfillment:Printumo:CanvasEdge:Color) : aucune toile n’est envoyée en bord miroir.";

        private static bool IsCanvas(PrintSpec spec) => string.Equals(spec.Support, "toile", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Bord à poser sur chaque ligne toile (null : rien, bord miroir par défaut de Printumo). Style inconnu, ou couleur
        /// unie sans couleur valable alors que la commande contient une toile : refus AVANT tout envoi.
        /// </summary>
        private Dictionary<string, object?>? CanvasWrapping(IReadOnlyList<FulfillmentItem> items)
        {
            var edge = _options.CanvasEdge;
            if (string.IsNullOrWhiteSpace(edge?.Style) || !items.Any(i => IsCanvas(i.Spec))) return null;
            var style = edge.Style.Trim().ToLowerInvariant();
            if (!PrintumoCanvasEdge.Styles.Contains(style))
                throw new FulfillmentException($"Bord de toile inconnu « {edge.Style} » (attendu : {string.Join(", ", PrintumoCanvasEdge.Styles)}).");
            if (style != PrintumoCanvasEdge.SolidColor) return new Dictionary<string, object?> { ["wrap_type"] = style };
            var color = edge.Color?.Trim();
            if (string.IsNullOrEmpty(color)) throw new FulfillmentException(CanvasEdgeColorMissing);
            if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
                throw new FulfillmentException($"Couleur du bord de toile invalide « {color} » (attendu : #RRGGBB).");
            return new Dictionary<string, object?> { ["wrap_type"] = style, ["wrap_color"] = color.ToUpperInvariant() };
        }

        // ------------------------------------------------------------------ suivi
        public async Task<FulfillmentOrderState?> GetOrderAsync(string providerOrderId, CancellationToken ct = default)
        {
            EnsureConfigured();
            using var response = await _http.GetAsync($"api_image_orders/{Uri.EscapeDataString(providerOrderId)}", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            using var doc = await ReadAsync(response, $"suivi {providerOrderId}", ct);
            var root = Data(doc.RootElement);

            var status = Str(root, "status");
            var error = Str(root, "error_message");
            if (!string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
                return new FulfillmentOrderState(Name, providerOrderId, MapImageOrderStatus(status), Array.Empty<FulfillmentShipment>(), error, null, status);

            // Image traitée : la vraie commande existe, on la retrouve pour le statut de fabrication et les colis.
            var orderId = Str(root, "order_id");
            var order = orderId == null ? null : await FindOrderAsync(orderId, ct);
            return order is { } o
                ? FromOrder(providerOrderId, o)
                : new FulfillmentOrderState(Name, providerOrderId, FulfillmentStatus.Accepted, Array.Empty<FulfillmentShipment>(), null, null, status);
        }

        private async Task<JsonElement?> FindOrderAsync(string orderId, CancellationToken ct)
        {
            for (var page = 1; page <= MaxOrderPages; page++)
            {
                using var response = await _http.GetAsync($"orders?page={page}&per_page=100", ct);
                using var doc = await ReadAsync(response, "liste des commandes", ct);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
                var count = 0;
                foreach (var order in data.EnumerateArray())
                {
                    count++;
                    if (Str(order, "id") == orderId) return order.Clone();
                }
                // Dernière page : moins de résultats que demandé, ou pagination qui l'indique.
                if (count < 100) return null;
                if (doc.RootElement.TryGetProperty("pagination", out var p) && Str(p, "next_page") == null) return null;
            }
            _logger.LogWarning("Commande Printumo {OrderId} introuvable dans les {Pages} dernières pages.", orderId, MaxOrderPages);
            return null;
        }

        // ------------------------------------------------------------------ notifications
        public FulfillmentWebhook? ReadWebhook(string rawBody, IReadOnlyDictionary<string, string> headers)
        {
            if (!IsConfigured) return null;
            var signature = Header(headers, "X-Printumo-Signature");
            if (string.IsNullOrWhiteSpace(signature) || !IsValidSignature(rawBody, signature))
            {
                _logger.LogWarning("Notification Printumo rejetée : signature absente ou invalide.");
                return null;
            }

            using var doc = JsonDocument.Parse(rawBody);
            var root = Data(doc.RootElement);
            var topic = Str(root, "topic") ?? Header(headers, "X-Printumo-Topic") ?? "inconnu";
            var id = Str(root, "api_image_order_id");
            if (id == null) return null;

            FulfillmentOrderState state;
            if (root.TryGetProperty("order", out var order) && order.ValueKind == JsonValueKind.Object)
                state = FromOrder(id, order);
            else
                state = new FulfillmentOrderState(Name, id, MapImageOrderStatus(Str(root, "status")),
                    Array.Empty<FulfillmentShipment>(), Str(root, "error_message"), null, Str(root, "status"));

            return new FulfillmentWebhook(Name, id, topic, state);
        }

        /// <summary>HMAC-SHA256 du corps brut avec la clé API, en hexadécimal minuscule, comparé à temps constant.</summary>
        internal bool IsValidSignature(string rawBody, string signature)
        {
            var key = string.IsNullOrWhiteSpace(_options.WebhookKey) ? _options.ApiKey! : _options.WebhookKey;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
            var expected = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));
        }

        // ------------------------------------------------------------------ traductions
        /// <summary>Nos codes produits → identifiants Printumo (configuration « Fulfillment:Printumo »).</summary>
        private bool TryMap(PrintSpec spec, out Dictionary<string, object?> line, out string missing)
        {
            line = new Dictionary<string, object?>();
            if (!_options.Supports.TryGetValue(spec.Support, out var support))
            {
                missing = $"correspondance manquante pour le support « {spec.Support} »";
                return false;
            }

            var problems = new List<string>();
            if (!support.Sizes.TryGetValue(spec.Size, out var size)) problems.Add($"format « {spec.Size} »");
            if (!support.Frames.TryGetValue(spec.Frame, out var frame)) problems.Add($"cadre « {spec.Frame} »");
            int? mat = null;
            if (!string.IsNullOrWhiteSpace(spec.Mat))
            {
                if (support.Mats.TryGetValue(spec.Mat, out var m)) mat = m;
                else problems.Add($"passe-partout « {spec.Mat} »");
            }
            missing = problems.Count == 0 ? string.Empty : $"correspondance manquante ({spec.Support}) pour " + string.Join(", ", problems);
            if (problems.Count > 0) return false;

            line["print_type_id"] = support.PrintTypeId;
            line["market_id"] = support.MarketId;
            line["size_id"] = size;
            line["framing_id"] = frame;
            if (mat != null) line["passepartout_id"] = mat;
            return true;
        }

        private static FulfillmentStatus MapImageOrderStatus(string? status) => status?.ToLowerInvariant() switch
        {
            "pending" or "processing" => FulfillmentStatus.Submitted,
            "completed" => FulfillmentStatus.Accepted,
            "failed" => FulfillmentStatus.Failed,
            _ => FulfillmentStatus.Submitted,
        };

        /// <summary>Statuts de commande Printumo → nos étapes.</summary>
        public static FulfillmentStatus MapOrderStatus(string? status) => status?.ToUpperInvariant() switch
        {
            "PENDING_PAYMENT" or "UNFULFILLED" or "PRINTING_SCHEDULED" => FulfillmentStatus.Accepted,
            "PRINTING_STARTED" or "PRINTED" => FulfillmentStatus.InProduction,
            "PARTIALLY_FULFILLED" or "IN_TRANSIT" => FulfillmentStatus.Shipped,
            "DELIVERED" => FulfillmentStatus.Delivered,
            "CANCELLED" or "PRINTING_CANCELLED" => FulfillmentStatus.Cancelled,
            "PRINTING_SCHEDULING_FAILED" or "PRINTING_ERRORED" => FulfillmentStatus.Failed,
            _ => FulfillmentStatus.Accepted,
        };

        private FulfillmentOrderState FromOrder(string providerOrderId, JsonElement order)
        {
            var shipments = new List<FulfillmentShipment>();
            if (order.TryGetProperty("fulfillments", out var f) && f.ValueKind == JsonValueKind.Array)
                foreach (var s in f.EnumerateArray())
                    shipments.Add(new FulfillmentShipment(Str(s, "carrier"), Str(s, "tracking_number"), Str(s, "tracking_url")));

            // Montant : {"total":{"amount":…,"currency":…}} dans GET /orders, "total_cents" + "total_currency" dans les webhooks.
            FulfillmentMoney? cost = null;
            if (order.TryGetProperty("total", out var total) && total.ValueKind == JsonValueKind.Object
                && total.TryGetProperty("amount", out var amount) && amount.TryGetInt64(out var cents))
                cost = new FulfillmentMoney(cents, Str(total, "currency") ?? "EUR");
            else if (order.TryGetProperty("total_cents", out var tc) && tc.TryGetInt64(out var cents2))
                cost = new FulfillmentMoney(cents2, Str(order, "total_currency") ?? "EUR");

            var raw = Str(order, "status");
            var status = MapOrderStatus(raw);
            // Un colis parti avec un statut encore « imprimé » : on montre l'expédition au client.
            if (shipments.Count > 0 && status is FulfillmentStatus.Accepted or FulfillmentStatus.InProduction) status = FulfillmentStatus.Shipped;
            return new FulfillmentOrderState(Name, providerOrderId, status, shipments, null, cost, raw);
        }

        // ------------------------------------------------------------------ outils
        private void EnsureConfigured()
        {
            if (!IsConfigured)
                throw new FulfillmentException("Printumo n'est pas configuré : clé API absente (Fulfillment:Printumo:ApiKey).");
        }

        /// <summary>Lit la réponse JSON ; en cas d'échec, lève une erreur lisible ({"success":false,"error":…,"errors":[…]}).</summary>
        private async Task<JsonDocument> ReadAsync(HttpResponseMessage response, string what, CancellationToken ct)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode)
                return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);

            string? detail = null;
            try
            {
                using var doc = JsonDocument.Parse(text);
                var parts = new List<string>();
                if (Str(doc.RootElement, "error") is { } e) parts.Add(e);
                if (doc.RootElement.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Array)
                    parts.AddRange(errs.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.ToString()));
                detail = string.Join(" ; ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
            }
            catch (JsonException) { /* réponse non JSON */ }

            _logger.LogWarning("Printumo a répondu {Status} ({What}) : {Detail}", (int)response.StatusCode, what, detail ?? text);
            throw new FulfillmentException((int)response.StatusCode switch
            {
                401 or 403 => "Printumo refuse la clé API (vérifiez la clé et le mode sandbox / live).",
                422 => $"Printumo ne peut pas fabriquer ou livrer cette commande : {detail ?? "combinaison non disponible"}.",
                429 => "Trop de requêtes vers Printumo : réessayez dans un instant.",
                _ => $"Erreur Printumo ({(int)response.StatusCode}) : {detail ?? "réponse inattendue"}.",
            });
        }

        private static string? Str(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
            return v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
                _ => null,
            };
        }

        /// <summary>Contenu utile d'une réponse : « data » si la réponse est enveloppée, sinon la racine.</summary>
        private static JsonElement Data(JsonElement root)
            => root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : root;

        private static string? Header(IReadOnlyDictionary<string, string> headers, string name)
            => headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
    }
}
