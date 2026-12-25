using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Marketing;

namespace Mimiarte.Services.Marketing
{
    /// <summary>
    /// File d'attente en mémoire : le paiement et les pages ne font qu'y déposer un événement (instantané, jamais
    /// bloquant). Pleine, elle jette le plus ancien plutôt que de ralentir le site.
    /// </summary>
    public sealed class MetaCapiQueue
    {
        private readonly Channel<MetaServerEvent> _channel;

        public MetaCapiQueue(IOptions<MetaCapiOptions> options)
        {
            var capacity = Math.Clamp(options.Value.QueueCapacity, 10, 100_000);
            _channel = Channel.CreateBounded<MetaServerEvent>(new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            });
        }

        public bool TryEnqueue(MetaServerEvent e) => _channel.Writer.TryWrite(e);
        public ChannelReader<MetaServerEvent> Reader => _channel.Reader;
    }

    /// <summary>
    /// Envoi en arrière-plan, par lots de 50 au plus. Règle des erreurs d'API (Min's, 15/12/2026) : une panne
    /// (réseau, 5xx, 429) est réessayée UNE fois ; une demande refusée (4xx) ne l'est pas ; deux échecs identiques
    /// d'affilée mettent l'envoi en pause 10 minutes, avec le message exact de Meta dans le journal (sans donnée
    /// personnelle ni jeton). Les événements perdus pendant une pause restent couverts par le pixel navigateur.
    /// </summary>
    public sealed class MetaCapiSender : BackgroundService
    {
        public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan PauseAfterRepeatedFailure = TimeSpan.FromMinutes(10);
        private const int BatchSize = 50;

        private readonly MetaCapiQueue _queue;
        private readonly IMetaCapiTransport _transport;
        private readonly ILogger<MetaCapiSender> _log;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly Func<DateTimeOffset> _now;
        private string? _lastFailure;
        private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;

        public MetaCapiSender(MetaCapiQueue queue, IMetaCapiTransport transport, ILogger<MetaCapiSender> log)
            : this(queue, transport, log, (d, ct) => Task.Delay(d, ct), () => DateTimeOffset.UtcNow) { }

        /// <summary>Pour les tests : attente et horloge remplaçables.</summary>
        public static MetaCapiSender ForTests(MetaCapiQueue queue, IMetaCapiTransport transport, ILogger<MetaCapiSender> log,
            Func<TimeSpan, CancellationToken, Task> delay, Func<DateTimeOffset> now) => new(queue, transport, log, delay, now);

        private MetaCapiSender(MetaCapiQueue queue, IMetaCapiTransport transport, ILogger<MetaCapiSender> log,
            Func<TimeSpan, CancellationToken, Task> delay, Func<DateTimeOffset> now)
        {
            _queue = queue;
            _transport = transport;
            _log = log;
            _delay = delay;
            _now = now;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (!await _queue.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false)) return;
                    var batch = new List<MetaServerEvent>();
                    while (batch.Count < BatchSize && _queue.Reader.TryRead(out var e)) batch.Add(e);
                    await SendBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // Jamais de plantage du service : seul le type de l'erreur est journalisé (pas son contenu).
                    _log.LogWarning("API Conversions : erreur interne {Type}, lot abandonné", ex.GetType().Name);
                }
            }
        }

        /// <summary>Un lot : construit, envoie, réessaie une fois si panne. Rend le résultat final (null si rien envoyé).</summary>
        public async Task<MetaCapiResult?> SendBatchAsync(IReadOnlyList<MetaServerEvent> batch, CancellationToken ct)
        {
            if (batch.Count == 0) return null;
            var summary = Summary(batch);
            if (_now() < _pausedUntil)
            {
                _log.LogInformation("API Conversions en pause jusqu'à {Until:HH:mm} UTC : {Summary} non envoyés", _pausedUntil, summary);
                return null;
            }

            var data = new List<JsonObject>();
            foreach (var e in batch)
            {
                try { data.Add(MetaCapiPayloadBuilder.Build(e)); }
                catch (ArgumentException) { _log.LogWarning("API Conversions : événement {Name} écarté (event_id invalide)", e.EventName); }
            }
            if (data.Count == 0) return null;

            var result = await _transport.SendAsync(data, ct).ConfigureAwait(false);
            if (!result.Ok && result.Transient)
            {
                await _delay(RetryDelay, ct).ConfigureAwait(false);
                var second = await _transport.SendAsync(data, ct).ConfigureAwait(false);
                if (!second.Ok && second.Signature == result.Signature) Pause(result, summary, "deux échecs identiques d'affilée");
                result = second;
            }

            if (result.Ok)
            {
                _lastFailure = null;
                _log.LogInformation("API Conversions : {Summary} envoyés, reçus par Meta : {Received}", summary, result.EventsReceived);
            }
            else
            {
                _log.LogWarning("API Conversions : échec {Status} code {Code}/{Subcode} « {Message} » pour {Summary}",
                    result.StatusCode, result.ErrorCode, result.ErrorSubcode, result.Message, summary);
                if (_lastFailure == result.Signature) Pause(result, summary, "même échec que le lot précédent");
                _lastFailure = result.Signature;
            }
            return result;
        }

        private void Pause(MetaCapiResult r, string summary, string why)
        {
            if (_now() < _pausedUntil) return;
            _pausedUntil = _now() + PauseAfterRepeatedFailure;
            _log.LogError("API Conversions mise en pause 10 min ({Why}) : {Status} code {Code}/{Subcode} « {Message} » ({Summary})",
                why, r.StatusCode, r.ErrorCode, r.ErrorSubcode, r.Message, summary);
        }

        public bool IsPaused => _now() < _pausedUntil;

        /// <summary>Ex. « Purchase×1 (MA-2026-0042), ViewContent×3 » : noms et event_id seulement.</summary>
        public static string Summary(IReadOnlyList<MetaServerEvent> batch) =>
            string.Join(", ", batch.GroupBy(e => e.EventName).Select(g =>
                g.Key == MetaCapiEventNames.Purchase
                    ? $"{g.Key}×{g.Count()} ({string.Join(" ", g.Select(e => e.EventId))})"
                    : $"{g.Key}×{g.Count()}"));
    }
}
