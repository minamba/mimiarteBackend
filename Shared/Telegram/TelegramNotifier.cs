using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mimiarte.Telegram
{
    /// <summary>
    /// Groupes Telegram de l'équipe (choix de l'utilisateur, 2026-12-16), un bot par groupe :
    /// Mail (formulaire de contact, nouveaux e-mails des boîtes), Users (tout ce qui concerne les clients),
    /// Orders (nouvelles commandes), Reviews (nouveaux avis), Alerts (le moindre problème : commandes, API, technique).
    /// </summary>
    public static class TelegramChannels
    {
        public const string Mail = "Mail";
        public const string Users = "Users";
        public const string Orders = "Orders";
        public const string Reviews = "Reviews";
        public const string Alerts = "Alerts";
    }

    /// <summary>Section « Telegram » des appsettings. Les tokens sont des SECRETS (jamais dans un fichier commité).</summary>
    public class TelegramOptions
    {
        public const string SectionName = "Telegram";
        public bool Enabled { get; set; } = true;
        /// <summary>Préfixe des messages hors production (ex. « [DEV] »), pour distinguer les essais.</summary>
        public string? Prefix { get; set; }
        /// <summary>Adresse de l'admin pour les liens des messages (ex. https://mimiarte.com).</summary>
        public string? SiteUrl { get; set; }
        public Dictionary<string, TelegramChannel> Channels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public class TelegramChannel
    {
        public string? BotToken { get; set; }
        public string? ChatId { get; set; }
        public bool IsConfigured => !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(ChatId);
    }

    public interface ITelegramNotifier
    {
        /// <summary>
        /// Met un message en file (jamais bloquant, jamais d'exception). <paramref name="html"/> : HTML Telegram (b, i, a, code).
        /// <paramref name="dedupKey"/> : un même problème n'est envoyé qu'une fois par <paramref name="dedupWindow"/> (1 h par défaut) ;
        /// les répétitions sont comptées et annoncées au message suivant.
        /// </summary>
        void Notify(string channel, string html, string? dedupKey = null, TimeSpan? dedupWindow = null);
    }

    /// <summary>Mise en forme des messages (échappement HTML, lignes « libellé : valeur »).</summary>
    public static class Tg
    {
        // Seuls &, < et > sont réservés par le HTML de Telegram (les accents restent tels quels) ; " pour les attributs href.
        public static string E(string? s) => (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        public static string Title(string emoji, string title) => $"{emoji} <b>{E(title)}</b>";
        public static string Line(string label, string? value) => string.IsNullOrWhiteSpace(value) ? string.Empty : $"\n<b>{E(label)} :</b> {E(value)}";
        public static string Link(string label, string? url) => string.IsNullOrWhiteSpace(url) ? string.Empty : $"\n<a href=\"{E(url)}\">{E(label)}</a>";
        public static string Block(string? text, int max = 700)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var t = text.Trim();
            if (t.Length > max) t = t[..max] + "…";
            return $"\n\n<i>{E(t)}</i>";
        }
        public static string Date(DateTime? utc)
        {
            if (utc == null) return string.Empty;
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Romance Standard Time" : "Europe/Paris");
                return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc), tz).ToString("dd/MM/yyyy à HH:mm");
            }
            catch { return utc.Value.ToString("dd/MM/yyyy HH:mm") + " UTC"; }
        }
        public static string Money(long cents, string currency = "EUR")
            => string.Format(System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), "{0:N2} {1}", cents / 100m, currency == "EUR" ? "€" : currency);
    }

    /// <summary>File d'envoi + tâche de fond : les requêtes du site n'attendent jamais Telegram.</summary>
    public sealed class TelegramNotifier : BackgroundService, ITelegramNotifier
    {
        private sealed record Message(string Channel, string Html);

        // Client HTTP dédié, sans journalisation (évite qu'une erreur Telegram ne déclenche… une alerte Telegram).
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
        private readonly Channel<Message> _queue = Channel.CreateBounded<Message>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
        private readonly ConcurrentDictionary<string, (DateTime Until, int Skipped)> _dedup = new();
        private readonly IOptionsMonitor<TelegramOptions> _options;
        private readonly ILogger<TelegramNotifier> _logger;

        public TelegramNotifier(IOptionsMonitor<TelegramOptions> options, ILogger<TelegramNotifier> logger)
        {
            _options = options;
            _logger = logger;
        }

        public void Notify(string channel, string html, string? dedupKey = null, TimeSpan? dedupWindow = null)
        {
            try
            {
                var o = _options.CurrentValue;
                if (!o.Enabled || !o.Channels.TryGetValue(channel, out var c) || !c.IsConfigured) return;
                if (dedupKey != null)
                {
                    var key = $"{channel}|{dedupKey}";
                    var now = DateTime.UtcNow;
                    if (_dedup.TryGetValue(key, out var d) && d.Until > now)
                    {
                        _dedup[key] = (d.Until, d.Skipped + 1);
                        return;
                    }
                    if (d.Skipped > 0) html += $"\n\n<i>(répété {d.Skipped} fois depuis le dernier message)</i>";
                    _dedup[key] = (now + (dedupWindow ?? TimeSpan.FromHours(1)), 0);
                }
                if (!string.IsNullOrWhiteSpace(o.Prefix)) html = $"{Tg.E(o.Prefix)} {html}";
                if (html.Length > 4000) html = html[..4000] + "…";
                _queue.Writer.TryWrite(new Message(channel, html));
            }
            catch
            {
                // Une notification ne doit jamais casser le site.
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await foreach (var m in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    var c = _options.CurrentValue.Channels.GetValueOrDefault(m.Channel);
                    if (c is not { IsConfigured: true }) continue;
                    using var res = await Http.PostAsJsonAsync($"https://api.telegram.org/bot{c.BotToken}/sendMessage", new
                    {
                        chat_id = c.ChatId, text = m.Html, parse_mode = "HTML", disable_web_page_preview = true,
                    }, stoppingToken);
                    if ((int)res.StatusCode == 429) await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);   // limite Telegram
                    else if (!res.IsSuccessStatusCode)
                        // Jamais le token dans le journal ; niveau Warning (pas Error) pour ne pas boucler sur le relais d'erreurs.
                        _logger.LogWarning("Telegram ({Channel}) a refusé un message : HTTP {Code}.", m.Channel, (int)res.StatusCode);
                    await Task.Delay(TimeSpan.FromMilliseconds(400), stoppingToken);   // ~1 message par seconde et par groupe au plus
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    _logger.LogWarning("Envoi Telegram ({Channel}) impossible : {Message}", m.Channel, ex.Message);
                }
            }
        }
    }

    /// <summary>
    /// Relais des ERREURS du journal vers le groupe Alerts (« le moindre problème technique ») : toute erreur journalisée
    /// par le site (tâche de fond, API externe, envoi d'e-mail, exception non gérée…) part dans Telegram, une fois par heure
    /// et par type d'erreur. Les messages de Telegram lui-même sont exclus (pas de boucle).
    /// </summary>
    public sealed class TelegramErrorLoggerProvider : ILoggerProvider
    {
        private readonly IServiceProvider _services;
        private readonly string _app;
        public TelegramErrorLoggerProvider(IServiceProvider services, string app) { _services = services; _app = app; }
        public ILogger CreateLogger(string categoryName) => new TelegramErrorLogger(_services, _app, categoryName);
        public void Dispose() { }

        private sealed class TelegramErrorLogger : ILogger
        {
            private readonly IServiceProvider _services;
            private readonly string _app;
            private readonly string _category;
            public TelegramErrorLogger(IServiceProvider services, string app, string category) { _services = services; _app = app; _category = category; }
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error && !_category.StartsWith("Mimiarte.Telegram", StringComparison.Ordinal);

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                try
                {
                    var notifier = _services.GetService(typeof(ITelegramNotifier)) as ITelegramNotifier;
                    if (notifier == null) return;
                    var message = formatter(state, exception);
                    var source = _category.Split('.').LastOrDefault() ?? _category;
                    var html = Tg.Title(logLevel == LogLevel.Critical ? "🛑" : "⚠️", $"Erreur technique · {_app}")
                        + Tg.Line("Où", source)
                        + Tg.Line("Quand", Tg.Date(DateTime.UtcNow))
                        + Tg.Block(message, 900)
                        + (exception != null ? $"\n<code>{Tg.E($"{exception.GetType().Name} : {exception.Message}"[..Math.Min(400, exception.GetType().Name.Length + 3 + exception.Message.Length)])}</code>" : string.Empty);
                    notifier.Notify(TelegramChannels.Alerts, html, dedupKey: $"err|{_category}|{exception?.GetType().Name}|{(message.Length > 80 ? message[..80] : message)}");
                }
                catch
                {
                    // jamais d'exception depuis le journal
                }
            }
        }
    }
}
