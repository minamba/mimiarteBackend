using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Analytics;
using Mimiarte.Domain.Marketing;

namespace Mimiarte.Services.Marketing
{
    /// <summary>Une commande payée, telle que l'API Conversions la décrit (données brutes, hachées à l'envoi).</summary>
    public sealed record MetaPurchase
    {
        /// <summary>Clé de la commande pour retrouver le contexte du visiteur (la même qu'à <see cref="IMetaCapiTracker.CheckoutStarted"/>).</summary>
        public string OrderKey { get; init; } = "";
        /// <summary>event_id : EXACTEMENT l'eventID du Purchase du pixel (page de confirmation), pour le dédoublonnage.</summary>
        public string EventId { get; init; } = "";
        public string? OrderId { get; init; }
        public decimal Value { get; init; }
        public string Currency { get; init; } = "EUR";
        public IReadOnlyList<string> ContentIds { get; init; } = Array.Empty<string>();
        public int? NumItems { get; init; }
        public DateTimeOffset PaidAt { get; init; }
        public MetaCustomer? Customer { get; init; }
        /// <summary>Paiement de simulation (payment_mode « test ») : jamais envoyé.</summary>
        public bool IsTestPayment { get; init; }
    }

    /// <summary>
    /// Ce que le site appelle. Aucune méthode ne lève d'exception ni n'attend le réseau : elles déposent au plus
    /// un événement dans la file, envoyée en arrière-plan.
    /// </summary>
    public interface IMetaCapiTracker
    {
        /// <summary>Envoi possible (activé, dataset valide, jeton présent).</summary>
        bool IsActive { get; }
        /// <summary>Événement doublé du pixel (ViewContent, AddToCart, InitiateCheckout) : seulement avec consentement, jamais pour un robot.</summary>
        bool TrackBrowserEvent(MetaServerEvent e);
        /// <summary>
        /// À appeler quand la session de paiement est créée, pendant la requête du visiteur : garde son contexte
        /// (consentement, cookies _fbp/_fbc, IP, navigateur, page) jusqu'à la confirmation du paiement.
        /// </summary>
        void CheckoutStarted(string orderKey);
        /// <summary>À appeler quand le paiement est confirmé (webhook Stripe, rapprochement) : Purchase, une seule fois par commande.</summary>
        bool PaymentConfirmed(MetaPurchase purchase);
    }

    public sealed class MetaCapiTracker : IMetaCapiTracker
    {
        private const string ContextPrefix = "meta-capi:contexte:";
        private const string SentPrefix = "meta-capi:envoye:";

        private readonly object _sentLock = new();
        private readonly IOptionsMonitor<MetaCapiOptions> _options;
        private readonly IMetaCapiTokenProvider _token;
        private readonly MetaCapiQueue _queue;
        private readonly IMemoryCache _cache;
        private readonly IHttpContextAccessor _http;
        private readonly ILogger<MetaCapiTracker> _log;

        public MetaCapiTracker(IOptionsMonitor<MetaCapiOptions> options, IMetaCapiTokenProvider token, MetaCapiQueue queue,
            IMemoryCache cache, IHttpContextAccessor http, ILogger<MetaCapiTracker> log)
        {
            _options = options;
            _token = token;
            _queue = queue;
            _cache = cache;
            _http = http;
            _log = log;
        }

        public bool IsActive
        {
            get
            {
                var o = _options.CurrentValue;
                return o.Enabled && o.HasValidDataset && _token.Current() != null;
            }
        }

        public bool TrackBrowserEvent(MetaServerEvent e)
        {
            try
            {
                if (!IsActive || !e.Visitor.MarketingConsent) return false;
                if (!MetaCapiEventNames.FromBrowser.Contains(e.EventName)) return false;
                if (!MetaCapiPayloadBuilder.IsValidEventId(e.EventId)) return false;
                if (AnalyticsBotSignatures.IsBot(e.Visitor.UserAgent, null)) return false; // R084
                return _queue.TryEnqueue(e);
            }
            catch (Exception ex)
            {
                _log.LogWarning("API Conversions : {Name} non déposé ({Type})", e.EventName, ex.GetType().Name);
                return false;
            }
        }

        public void CheckoutStarted(string orderKey)
        {
            try
            {
                // API coupée : on ne garde rien (pas d'IP ni de navigateur en mémoire pour rien).
                if (string.IsNullOrWhiteSpace(orderKey) || !IsActive) return;
                var http = _http.HttpContext;
                if (http == null) return;
                var visitor = MetaVisitorReader.Read(http, _options.CurrentValue.AllowedHosts);
                // Sans consentement, rien n'est gardé : la commande ne sera pas envoyée à Meta par le serveur.
                if (!visitor.MarketingConsent || visitor.IsRobot) return;
                _cache.Set(ContextPrefix + orderKey, visitor.Visitor,
                    TimeSpan.FromHours(Math.Clamp(_options.CurrentValue.ContextHours, 1, 24 * 30)));
            }
            catch (Exception ex)
            {
                _log.LogWarning("API Conversions : contexte de paiement non gardé ({Type})", ex.GetType().Name);
            }
        }

        public bool PaymentConfirmed(MetaPurchase p)
        {
            try
            {
                if (p.IsTestPayment || !IsActive || string.IsNullOrWhiteSpace(p.OrderKey)) return false;
                if (!MetaCapiPayloadBuilder.IsValidEventId(p.EventId)) return false;
                if (!_cache.TryGetValue(ContextPrefix + p.OrderKey, out MetaVisitor? visitor) || visitor == null
                    || !visitor.MarketingConsent)
                    return false; // consentement inconnu (ou refusé) : on n'envoie pas
                // Idempotence : webhook rejoué, rapprochement au suivi… un seul Purchase par commande
                // (et Meta dédoublonne de toute façon sur event_id).
                var sentKey = SentPrefix + p.OrderKey;
                lock (_sentLock)
                {
                    if (_cache.TryGetValue(sentKey, out _)) return false;
                    _cache.Set(sentKey, true, TimeSpan.FromDays(7));
                }

                var e = new MetaServerEvent
                {
                    EventName = MetaCapiEventNames.Purchase,
                    EventId = p.EventId,
                    EventTime = p.PaidAt == default ? DateTimeOffset.UtcNow : p.PaidAt,
                    Visitor = visitor,
                    // Données client hachées seulement si Min's l'a autorisé (MetaCapi:SendCustomerData) :
                    // la page de confidentialité promet aujourd'hui « sans nom, e-mail, téléphone ni adresse ».
                    Customer = _options.CurrentValue.SendCustomerData ? p.Customer : null,
                    Value = p.Value,
                    Currency = string.IsNullOrWhiteSpace(p.Currency) ? "EUR" : p.Currency.Trim().ToUpperInvariant(),
                    ContentIds = p.ContentIds,
                    NumItems = p.NumItems,
                    OrderId = p.OrderId,
                };
                return _queue.TryEnqueue(e);
            }
            catch (Exception ex)
            {
                _log.LogWarning("API Conversions : Purchase non déposé ({Type})", ex.GetType().Name);
                return false;
            }
        }
    }

    /// <summary>Lecture du contexte visiteur dans la requête (en-têtes envoyés par le front, cookies du pixel).</summary>
    public static class MetaVisitorReader
    {
        /// <summary>« 1 » seulement si le visiteur a accepté les cookies publicitaires (même règle que le pixel).</summary>
        public const string ConsentHeader = "X-Meta-Consent";
        /// <summary>Adresse de la page où l'événement a lieu (le front l'envoie sans requête ni ancre).</summary>
        public const string SourceUrlHeader = "X-Meta-Source-Url";

        public sealed record Result(MetaVisitor Visitor, bool IsRobot)
        {
            public bool MarketingConsent => Visitor.MarketingConsent;
        }

        public static Result Read(HttpContext http, IEnumerable<string> allowedHosts)
        {
            var req = http.Request;
            var consent = string.Equals(req.Headers[ConsentHeader].ToString().Trim(), "1", StringComparison.Ordinal);
            var ua = req.Headers.UserAgent.ToString();
            if (ua.Length > 512) ua = ua.Substring(0, 512);
            var source = MetaCapiPayloadBuilder.CleanSourceUrl(req.Headers[SourceUrlHeader].ToString(), allowedHosts)
                ?? MetaCapiPayloadBuilder.CleanSourceUrl(req.Headers.Referer.ToString(), allowedHosts);
            var visitor = new MetaVisitor
            {
                MarketingConsent = consent,
                ClientIp = consent ? ClientIp(http) : null,
                UserAgent = consent && ua.Length > 0 ? ua : null,
                Fbp = consent ? req.Cookies["_fbp"] : null,
                Fbc = consent ? req.Cookies["_fbc"] : null,
                SourceUrl = source,
            };
            var robot = AnalyticsBotSignatures.IsBot(ua, req.Headers["Sec-CH-UA"].ToString());
            return new Result(visitor, robot);
        }

        /// <summary>
        /// IP du visiteur : première adresse de X-Forwarded-For (posée par Traefik devant l'API), sinon l'adresse de
        /// la connexion. Une valeur qui n'est pas une adresse IP est ignorée.
        /// </summary>
        public static string? ClientIp(HttpContext http)
        {
            var remote = http.Connection.RemoteIpAddress;
            if (remote != null && remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
            // Comme AnalyticsCollector : les en-têtes ne sont crus que si la connexion vient du réseau local
            // (Traefik, qui remplace X-Forwarded-For et pose X-Real-IP). Sinon, un client pourrait les inventer.
            if (remote == null || IsLocal(remote))
            {
                var real = http.Request.Headers["X-Real-IP"].ToString().Trim();
                if (System.Net.IPAddress.TryParse(real, out var r)) return r.ToString();
                var xff = http.Request.Headers["X-Forwarded-For"].ToString();
                if (!string.IsNullOrWhiteSpace(xff) && System.Net.IPAddress.TryParse(xff.Split(',')[0].Trim(), out var f))
                    return f.ToString();
            }
            return remote?.ToString();
        }

        /// <summary>Boucle locale, réseaux privés IPv4 (10/8, 172.16/12, 192.168/16), IPv6 local (fc00::/7, fe80::/10).</summary>
        public static bool IsLocal(System.Net.IPAddress ip)
        {
            if (System.Net.IPAddress.IsLoopback(ip)) return true;
            var b = ip.GetAddressBytes();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
            return (b[0] & 0xFE) == 0xFC || ip.IsIPv6LinkLocal;
        }
    }
}
