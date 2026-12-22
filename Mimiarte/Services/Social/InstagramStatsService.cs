using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Services.Social
{
    public sealed record InstagramProfile(string? Username, string? Name, string? ProfilePictureUrl,
        long? Followers, long? Follows, long? MediaCount);

    /// <summary>Totaux sur la période (null = métrique non renvoyée par Meta).</summary>
    public sealed record InstagramTotals(long? Reach, long? Views, long? ProfileViews, long? AccountsEngaged,
        long? TotalInteractions, long? Likes, long? Comments, long? Shares, long? Saves, long? FollowerGrowth);

    public sealed record InstagramMediaStats(string Id, string? Caption, string? MediaType, string? ProductType,
        string? Permalink, DateTime? Timestamp, string? ThumbnailUrl, long? Likes, long? Comments, long? Saves,
        long? Shares, long? Reach, long? Views, long? Interactions, string? InsightsError,
        double? AvgWatchTimeMs = null, double? SkipRate = null, DateTime? SnapshotAtUtc = null, bool HasLocalThumbnail = false);

    /// <summary>Un point de la courbe « Abonnés jour par jour ».</summary>
    public sealed record FollowerPoint(DateOnly Day, long Followers);

    /// <summary>Réponse de l'écran Statistiques. <c>Configured=false</c> : « Connexion Instagram à faire ».</summary>
    public sealed record InstagramOverview(bool Configured, int Days, DateTime? FetchedAtUtc,
        InstagramProfile? Profile, InstagramTotals? Totals, IReadOnlyList<InstagramMediaStats> Media,
        string? Error, string? Note, IReadOnlyList<FollowerPoint>? Followers = null, long? GainedSinceFirst = null,
        DateOnly? FirstSnapshotDay = null);

    /// <summary>
    /// Statistiques Instagram lues côté serveur, en cache (1 h par défaut) pour respecter les limites de Meta.
    /// « Impressions » n'existe plus chez Meta depuis le 21/04/2025 : remplacée par « Vues » (views).
    /// </summary>
    public sealed class InstagramStatsService
    {
        public const string NoteImpressions = "« Impressions » a été retirée par Meta le 21/04/2025 ; la mesure qui la remplace est « Vues ».";
        private static readonly string[] AccountMetrics =
            { "reach", "views", "profile_views", "accounts_engaged", "total_interactions", "likes", "comments", "shares", "saves" };

        private readonly IInstagramGraph _graph;
        private readonly IMemoryCache _cache;
        private readonly InstagramOptions _o;
        private readonly Func<DateTime> _now;
        private readonly ISocialPostStore? _store;
        private readonly Func<string, CancellationToken, Task<(byte[] Bytes, string Type)?>>? _download;

        public InstagramStatsService(IInstagramGraph graph, IMemoryCache cache, IOptions<InstagramOptions> o, Func<DateTime>? now = null,
            ISocialPostStore? store = null, Func<string, CancellationToken, Task<(byte[] Bytes, string Type)?>>? download = null)
        { _graph = graph; _cache = cache; _o = o.Value; _now = now ?? (() => DateTime.UtcNow); _store = store; _download = download; }

        /// <summary>Vide le cache (bouton « Actualiser »).</summary>
        public void ClearCache() { _cache.Remove("ig-overview-7"); _cache.Remove("ig-overview-28"); }

        public static int NormalizeDays(int days) => days >= 28 ? 28 : 7;

        public async Task<InstagramOverview> GetOverviewAsync(int days, bool refresh, CancellationToken ct)
        {
            days = NormalizeDays(days);
            if (!_graph.IsConfigured)
                return new InstagramOverview(false, days, null, null, null, Array.Empty<InstagramMediaStats>(), null, null);

            var key = "ig-overview-" + days;
            if (!refresh && _cache.TryGetValue(key, out InstagramOverview? cached) && cached is not null) return cached;

            InstagramOverview result;
            try
            {
                result = await FetchAsync(days, ct);
                _cache.Set(key, result, TimeSpan.FromMinutes(Math.Max(1, _o.StatsCacheMinutes)));
            }
            catch (MetaApiException e)
            {
                // Message exact de Meta affiché, jamais mis en cache (on retentera au prochain affichage).
                result = new InstagramOverview(true, days, _now(), null, null, Array.Empty<InstagramMediaStats>(), e.Display, NoteImpressions);
            }
            return await WithHistoryAsync(result, ct);
        }

        private async Task<InstagramOverview> FetchAsync(int days, CancellationToken ct)
        {
            var id = _graph.IgUserId!;
            var p = await _graph.GetAsync(id, new Dictionary<string, string>
            { ["fields"] = "username,name,profile_picture_url,followers_count,follows_count,media_count" }, ct);
            var profile = new InstagramProfile((string?)p["username"], (string?)p["name"], (string?)p["profile_picture_url"],
                L(p["followers_count"]), L(p["follows_count"]), L(p["media_count"]));

            var until = _now();
            var since = until.AddDays(-days);
            var q = new Dictionary<string, string>
            {
                ["metric"] = string.Join(",", AccountMetrics), ["period"] = "day", ["metric_type"] = "total_value",
                ["since"] = InstagramGraphClient.Ts(since), ["until"] = InstagramGraphClient.Ts(until),
            };
            var ins = await _graph.GetAsync(id + "/insights", q, ct);
            var tot = ReadTotals(ins);

            // Abonnés gagnés : follower_count (série par jour, 30 derniers jours au plus, hors jour en cours).
            long? growth = null;
            try
            {
                var fc = await _graph.GetAsync(id + "/insights", new Dictionary<string, string>
                {
                    ["metric"] = "follower_count", ["period"] = "day",
                    ["since"] = InstagramGraphClient.Ts(since), ["until"] = InstagramGraphClient.Ts(until.Date),
                }, ct);
                growth = (fc["data"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?["values"] is JsonArray vals
                    ? vals.OfType<JsonObject>().Sum(v => L(v["value"]) ?? 0) : null;
            }
            catch (MetaApiException) { /* métrique facultative (moins de 100 abonnés : non fournie par Meta) */ }

            var totals = new InstagramTotals(tot.GetValueOrDefault("reach"), tot.GetValueOrDefault("views"),
                tot.GetValueOrDefault("profile_views"), tot.GetValueOrDefault("accounts_engaged"),
                tot.GetValueOrDefault("total_interactions"), tot.GetValueOrDefault("likes"), tot.GetValueOrDefault("comments"),
                tot.GetValueOrDefault("shares"), tot.GetValueOrDefault("saves"), growth);

            var m = await _graph.GetAsync(id + "/media", new Dictionary<string, string>
            {
                ["fields"] = "id,caption,media_type,media_product_type,permalink,timestamp,thumbnail_url,media_url,like_count,comments_count",
                ["limit"] = "25",
            }, ct);
            var media = new List<InstagramMediaStats>();
            foreach (var item in (m["data"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
                media.Add(await MediaStatsAsync(item, ct));

            return new InstagramOverview(true, days, _now(), profile, totals, media, null, NoteImpressions);
        }

        private async Task<InstagramMediaStats> MediaStatsAsync(JsonObject item, CancellationToken ct)
        {
            var mid = (string)item["id"]!;
            var product = (string?)item["media_product_type"];
            var type = (string?)item["media_type"];
            var metrics = product == "STORY" ? StoryMetrics : product == "REELS" ? ReelMetrics : PostMetrics;
            Dictionary<string, long?> v = new();
            string? err = null;
            try { v = ReadValues(await _graph.GetAsync(mid + "/insights", new Dictionary<string, string> { ["metric"] = metrics }, ct)); }
            catch (MetaApiException e) when (product == "REELS")
            {
                // Métriques propres aux Reels refusées (version, ancienneté) : on retente sans elles, message gardé.
                try { v = ReadValues(await _graph.GetAsync(mid + "/insights", new Dictionary<string, string> { ["metric"] = PostMetrics }, ct)); err = null; }
                catch (MetaApiException e2) { err = e2.Display; }
                if (err is null && v.Count > 0) err = null; else err ??= e.Display;
            }
            catch (MetaApiException e) { err = e.Display; }
            DateTime? ts = DateTime.TryParse((string?)item["timestamp"], null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d : null;
            return new InstagramMediaStats(mid, (string?)item["caption"], type, product, (string?)item["permalink"], ts,
                (string?)item["thumbnail_url"] ?? (type == "VIDEO" ? null : (string?)item["media_url"]),
                v.GetValueOrDefault("likes") ?? L(item["like_count"]), v.GetValueOrDefault("comments") ?? L(item["comments_count"]),
                v.GetValueOrDefault("saved"), v.GetValueOrDefault("shares"), v.GetValueOrDefault("reach"),
                v.GetValueOrDefault("views"), v.GetValueOrDefault("total_interactions"), err,
                v.GetValueOrDefault("ig_reels_avg_watch_time"), SkipRate(v.GetValueOrDefault("reels_skip_rate")));
        }

        public const string StoryMetrics = "reach,views,shares,total_interactions,replies";
        public const string PostMetrics = "reach,views,saved,shares,total_interactions,likes,comments";
        /// <summary>Reels : en plus, durée moyenne de visionnage (ms) et taux de passage (reels_skip_rate, en %).</summary>
        public const string ReelMetrics = PostMetrics + ",ig_reels_avg_watch_time,reels_skip_rate";

        private static double? SkipRate(long? v) => v is null ? null : v.Value;

        // ------------------------------------------------------------------ relevés (courbe, stories)

        /// <summary>Ajoute la courbe des abonnés relevés et les stories gardées en base (expirées chez Meta).</summary>
        private async Task<InstagramOverview> WithHistoryAsync(InstagramOverview r, CancellationToken ct)
        {
            if (_store is null || !r.Configured) return r;
            var snaps = await _store.ListFollowerSnapshotsAsync(SocialNetworks.Instagram, ct);
            var points = snaps.Select(x => new FollowerPoint(x.Day, x.Followers)).ToList();
            long? gained = points.Count >= 1 ? points[^1].Followers - points[0].Followers : null;
            var media = r.Media.ToList();
            var live = media.Select(m => m.Id).ToHashSet();
            var saved = await _store.ListMediaSnapshotsAsync(SocialNetworks.Instagram, ct);
            foreach (var s in saved)
            {
                var i = media.FindIndex(m => m.Id == s.MediaId);
                if (i >= 0) { media[i] = media[i] with { SnapshotAtUtc = s.TakenAtUtc, HasLocalThumbnail = s.ThumbnailType is not null }; continue; }
                if (s.ProductType != "STORY") continue;                     // posts et Reels : l'API les donne toujours
                media.Add(FromSnapshot(s));
            }
            media = media.OrderByDescending(m => m.Timestamp ?? DateTime.MinValue).ToList();
            return r with { Media = media, Followers = points, GainedSinceFirst = gained, FirstSnapshotDay = points.FirstOrDefault()?.Day };
        }

        private static InstagramMediaStats FromSnapshot(SocialMediaSnapshot s)
        {
            var m = System.Text.Json.Nodes.JsonNode.Parse(s.MetricsJson) as JsonObject ?? new JsonObject();
            long? G(string k) => L(m[k]);
            return new InstagramMediaStats(s.MediaId, s.Caption, s.MediaType, s.ProductType, s.Permalink, s.PublishedAtUtc, null,
                G("likes"), G("comments"), G("saved"), G("shares"), G("reach"), G("views"), G("total_interactions"), null,
                null, null, s.TakenAtUtc, s.ThumbnailType is not null);
        }

        /// <summary>
        /// Relevé (tâche de fond, toutes les heures) : abonnés du jour, puis chaque story en cours (stats + miniature
        /// gardées en base pour rester affichées après 24 h). Renvoie le nombre de stories relevées.
        /// </summary>
        public async Task<int> SnapshotAsync(CancellationToken ct)
        {
            if (_store is null || !_graph.IsConfigured) return 0;
            var id = _graph.IgUserId!;
            var now = _now();
            var p = await _graph.GetAsync(id, new Dictionary<string, string> { ["fields"] = "followers_count" }, ct);
            if (L(p["followers_count"]) is long f)
                await _store.UpsertFollowerSnapshotAsync(new SocialFollowerSnapshot(SocialNetworks.Instagram,
                    SocialRules.ParisDay(now), f, now), ct);

            var st = await _graph.GetAsync(id + "/stories", new Dictionary<string, string>
                { ["fields"] = "id,caption,media_type,media_product_type,permalink,timestamp,thumbnail_url,media_url" }, ct);
            int n = 0;
            foreach (var item in (st["data"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
            {
                var stats = await MediaStatsAsync(item, ct);
                var metrics = new JsonObject
                {
                    ["reach"] = stats.Reach, ["views"] = stats.Views, ["shares"] = stats.Shares,
                    ["total_interactions"] = stats.Interactions, ["likes"] = stats.Likes, ["comments"] = stats.Comments,
                };
                (byte[] Bytes, string Type)? thumb = null;
                var url = (string?)item["thumbnail_url"] ?? (string?)item["media_url"];
                if (_download is not null && url is not null && (await _store.GetMediaSnapshotAsync(SocialNetworks.Instagram, stats.Id, ct))?.ThumbnailType is null)
                    thumb = await _download(url, ct);
                await _store.UpsertMediaSnapshotAsync(new SocialMediaSnapshot(SocialNetworks.Instagram, stats.Id, "STORY",
                    stats.MediaType, stats.Caption, stats.Permalink, stats.Timestamp, metrics.ToJsonString(),
                    thumb?.Bytes, thumb?.Type, now), ct);
                n++;
            }
            return n;
        }

        /// <summary>« Heure conseillée » : online_followers (si fourni par Meta) + performance de nos posts passés.</summary>
        public async Task<(IReadOnlyList<BestSlot> Slots, string? Note)> BestTimesAsync(CancellationToken ct)
        {
            double[]? online = null; string? note = null;
            var past = new List<PastPerformance>();
            if (_graph.IsConfigured)
            {
                try
                {
                    var j = await _graph.GetAsync(_graph.IgUserId! + "/insights", new Dictionary<string, string>
                        { ["metric"] = "online_followers", ["period"] = "lifetime" }, ct);
                    online = ReadOnlineFollowers(j, _o.OnlineFollowersUtcOffsetHours);
                }
                catch (MetaApiException e) { note = "Abonnés en ligne indisponibles : " + e.Display; }
                var ov = await GetOverviewAsync(28, false, ct);
                past.AddRange(ov.Media.Where(m => m.Timestamp is not null && m.ProductType != "STORY")
                    .Select(m => new PastPerformance(m.Timestamp!.Value, (m.Interactions ?? 0) + 0.1 * (m.Reach ?? 0))));
            }
            else note = "Connexion Instagram à faire : créneaux habituels proposés.";
            return (BestTimeAdvisor.Suggest(_now(), online, past), note);
        }

        /// <summary>
        /// online_followers : data[0].values[0].value = { "0": n, …, "23": n } par heure. Les heures sont ramenées en
        /// heure de Paris avec le décalage réglé (OnlineFollowersUtcOffsetHours, à vérifier sur la page Meta).
        /// </summary>
        internal static double[]? ReadOnlineFollowers(JsonObject json, int utcOffsetHours)
        {
            var values = (json["data"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?["values"] as JsonArray;
            var obj = values?.OfType<JsonObject>().Select(v => v["value"] as JsonObject).LastOrDefault(v => v is not null && v.Count > 0);
            if (obj is null) return null;
            var paris = new double[24];
            var refDay = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);   // hiver : Paris = UTC+1
            foreach (var kv in obj)
            {
                if (!int.TryParse(kv.Key, out var h) || h < 0 || h > 23) continue;
                var utc = refDay.AddHours(h - utcOffsetHours);
                paris[SocialRules.UtcToParis(utc).Hour] += L(kv.Value) ?? 0;
            }
            return paris;
        }

        /// <summary>Lit <c>data[].total_value.value</c> (metric_type=total_value).</summary>
        internal static Dictionary<string, long?> ReadTotals(JsonObject json)
        {
            var d = new Dictionary<string, long?>();
            foreach (var o in (json["data"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
                if ((string?)o["name"] is { } n) d[n] = L(o["total_value"]?["value"]);
            return d;
        }

        /// <summary>Lit <c>data[].values[0].value</c> (insights d'un média).</summary>
        internal static Dictionary<string, long?> ReadValues(JsonObject json)
        {
            var d = new Dictionary<string, long?>();
            foreach (var o in (json["data"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
                if ((string?)o["name"] is { } n)
                    d[n] = L((o["values"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?["value"]) ?? L(o["total_value"]?["value"]);
            return d;
        }

        private static long? L(JsonNode? n)
        {
            if (n is not JsonValue v) return null;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var dbl)) return (long)Math.Round(dbl);
            return null;
        }
    }
}
