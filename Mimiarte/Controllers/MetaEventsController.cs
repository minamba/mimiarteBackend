using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Marketing;
using Mimiarte.Services.Marketing;

namespace Mimiarte.Controllers
{
    /// <summary>Corps de POST /api/meta/events (même event_id que le pixel navigateur).</summary>
    public sealed class MetaBrowserEventRequest
    {
        public string? EventName { get; set; }
        public string? EventId { get; set; }
        public string[]? ContentIds { get; set; }
        public decimal? Value { get; set; }
        public string? Currency { get; set; }
        public int? NumItems { get; set; }
    }

    /// <summary>
    /// Doublage serveur des événements du pixel (ViewContent, AddToCart, InitiateCheckout) pour l'API Conversions.
    /// Répond toujours 202 sans attendre Meta. Rien ne part sans l'en-tête de consentement « X-Meta-Consent: 1 »,
    /// pour un robot, ou si l'API Conversions est coupée. Purchase n'est PAS accepté ici : seul le serveur
    /// l'envoie, à la confirmation du paiement, avec les montants de la commande.
    /// </summary>
    [ApiController]
    [Route("api/meta/events")]
    [AllowAnonymous]
    public sealed class MetaEventsController : ControllerBase
    {
        private const int MaxKeys = 20_000;
        private static readonly ConcurrentDictionary<string, (long Minute, int Count)> Calls = new();
        private static long _lastPurgeMinute;

        private readonly IMetaCapiTracker _tracker;
        private readonly IOptionsMonitor<MetaCapiOptions> _options;

        public MetaEventsController(IMetaCapiTracker tracker, IOptionsMonitor<MetaCapiOptions> options)
        {
            _tracker = tracker;
            _options = options;
        }

        [HttpPost]
        public IActionResult Post([FromBody] MetaBrowserEventRequest? body)
        {
            if (body == null || body.EventName == null || !MetaCapiEventNames.FromBrowser.Contains(body.EventName)
                || !MetaCapiPayloadBuilder.IsValidEventId(body.EventId))
                return BadRequest();
            if (body.Value is < 0 or > 1_000_000) return BadRequest();
            if (body.Currency != null && !string.Equals(body.Currency, "EUR", StringComparison.OrdinalIgnoreCase)) return BadRequest();

            if (!_tracker.IsActive) return Accepted();
            var o = _options.CurrentValue;
            var read = MetaVisitorReader.Read(HttpContext, o.AllowedHosts);
            if (!read.MarketingConsent || read.IsRobot) return Accepted();
            if (!WithinRate(read.Visitor.ClientIp ?? "?", o.BrowserEventsPerMinute, DateTimeOffset.UtcNow)) return Accepted();

            _tracker.TrackBrowserEvent(new MetaServerEvent
            {
                EventName = body.EventName,
                EventId = body.EventId!,
                EventTime = DateTimeOffset.UtcNow,
                Visitor = read.Visitor,
                Value = body.Value,
                Currency = "EUR",
                ContentIds = (body.ContentIds ?? Array.Empty<string>()).Take(50).ToArray(),
                NumItems = body.NumItems is > 0 and < 1000 ? body.NumItems : null,
            });
            return Accepted();
        }

        /// <summary>Plafond simple par adresse et par minute (mémoire du processus).</summary>
        public static bool WithinRate(string key, int perMinute, DateTimeOffset now)
        {
            var minute = now.ToUnixTimeSeconds() / 60;
            var entry = Calls.AddOrUpdate(key, _ => (minute, 1),
                (_, old) => old.Minute == minute ? (minute, old.Count + 1) : (minute, 1));
            if (Calls.Count > MaxKeys)
            {
                // Ménage au plus une fois par minute ; encore trop de clés après : on refuse (inondation).
                if (Interlocked.Exchange(ref _lastPurgeMinute, minute) != minute)
                    foreach (var k in Calls.Where(kv => kv.Value.Minute < minute).Select(kv => kv.Key).ToList())
                        Calls.TryRemove(k, out _);
                if (Calls.Count > MaxKeys) return false;
            }
            return entry.Count <= Math.Max(1, perMinute);
        }
    }
}
