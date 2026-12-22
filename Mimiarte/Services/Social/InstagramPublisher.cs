using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Services.Social
{
    /// <summary>Résultat d'une publication Instagram.</summary>
    public sealed record PublishOutcome(bool Ok, bool DryRun, string? MediaId, string? Permalink, string? ContainerId, string? Error);

    /// <summary>
    /// Publication Instagram en deux temps (doc Meta « Content Publishing ») :
    /// conteneur (image_url | REELS + video_url + share_to_feed | STORIES | CAROUSEL + children)
    /// → attendre status_code FINISHED → media_publish (creation_id) → permalink.
    /// En mode « essai » : contrôles faits, AUCUN appel à Meta.
    /// </summary>
    public sealed class InstagramPublisher
    {
        private readonly IInstagramGraph _graph;
        private readonly InstagramOptions _o;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;

        public InstagramPublisher(IInstagramGraph graph, IOptions<InstagramOptions> o, Func<TimeSpan, CancellationToken, Task>? delay = null)
        { _graph = graph; _o = o.Value; _delay = delay ?? Task.Delay; }

        public async Task<PublishOutcome> PublishAsync(SocialPost post, Func<string, Task> log, CancellationToken ct)
        {
            if (!_o.IsRealPublishing)
            {
                await log($"ESSAI : rien n'est envoyé à Meta ({post.Kind}, {post.MediaUrls.Count} média(s), légende {post.FullCaption().Length} car.).");
                return new PublishOutcome(true, true, null, null, null, null);
            }
            if (!_graph.IsConfigured)
                return new PublishOutcome(false, false, null, null, null, "Connexion Instagram non configurée (IG_USER_ID, META_ACCESS_TOKEN).");

            var id = _graph.IgUserId!;
            string? container = post.ContainerId;
            try
            {
                var limit = await _graph.GetAsync(id + "/content_publishing_limit",
                    new Dictionary<string, string> { ["fields"] = "quota_usage,config" }, ct);
                var row = (limit["data"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
                var used = (int?)row?["quota_usage"]; var total = (int?)row?["config"]?["quota_total"];
                if (used is not null && total is not null && used >= total)
                    return new PublishOutcome(false, false, null, null, null, $"Limite Meta atteinte : {used}/{total} publications sur 24 h.");

                if (container is null)
                {
                    container = await CreateContainerAsync(id, post, ct);
                    await log("Conteneur créé : " + container);
                }
                var status = await WaitFinishedAsync(container, ct);
                if (status != "FINISHED")
                    // Conteneur en erreur ou expiré : on ne le réutilisera pas ; encore en cours : gardé pour la relance.
                    return new PublishOutcome(false, false, null, null, status.StartsWith("IN_PROGRESS") ? container : null,
                        $"Conteneur {container} : status_code {status}.");

                var pub = await _graph.PostAsync(id + "/media_publish", new Dictionary<string, string> { ["creation_id"] = container }, ct);
                var mediaId = (string?)pub["id"] ?? throw new MetaApiException("media_publish sans id", 200);
                await log("Publié : média " + mediaId);
                string? link = null;
                try { link = (string?)(await _graph.GetAsync(mediaId, new Dictionary<string, string> { ["fields"] = "permalink" }, ct))["permalink"]; }
                catch (MetaApiException e) { await log("Lien du post non lu : " + e.Display); }
                return new PublishOutcome(true, false, mediaId, link, container, null);
            }
            catch (MetaApiException e)
            {
                return new PublishOutcome(false, false, null, null, container, e.Display);
            }
        }

        private async Task<string> CreateContainerAsync(string id, SocialPost post, CancellationToken ct)
        {
            var caption = post.FullCaption();
            switch (post.Kind)
            {
                case SocialPostKind.Carousel:
                    var children = new List<string>();
                    foreach (var url in post.MediaUrls)
                    {
                        var f = new Dictionary<string, string> { ["is_carousel_item"] = "true" };
                        AddMedia(f, url, video: IsVideo(url), videoType: "VIDEO");
                        var c = await _graph.PostAsync(id + "/media", f, ct);
                        var cid = (string)c["id"]!;
                        // Une vidéo d'un carrousel doit être FINISHED avant le conteneur parent.
                        if (IsVideo(url) && await WaitFinishedAsync(cid, ct) != "FINISHED")
                            throw new MetaApiException($"élément de carrousel {cid} non prêt", 200);
                        children.Add(cid);
                    }
                    return Id(await _graph.PostAsync(id + "/media", new Dictionary<string, string>
                    { ["media_type"] = "CAROUSEL", ["children"] = string.Join(",", children), ["caption"] = caption }, ct));
                case SocialPostKind.Reel:
                    return Id(await _graph.PostAsync(id + "/media", new Dictionary<string, string>
                    { ["media_type"] = "REELS", ["video_url"] = post.MediaUrls[0], ["caption"] = caption, ["share_to_feed"] = "true" }, ct));
                case SocialPostKind.Story:
                    var s = new Dictionary<string, string> { ["media_type"] = "STORIES" };
                    AddMedia(s, post.MediaUrls[0], IsVideo(post.MediaUrls[0]), videoType: null);
                    return Id(await _graph.PostAsync(id + "/media", s, ct));
                default:
                    return Id(await _graph.PostAsync(id + "/media", new Dictionary<string, string>
                    { ["image_url"] = post.MediaUrls[0], ["caption"] = caption }, ct));
            }
        }

        private static void AddMedia(Dictionary<string, string> f, string url, bool video, string? videoType)
        {
            if (video) { f["video_url"] = url; if (videoType is not null) f["media_type"] = videoType; }
            else f["image_url"] = url;
        }

        private static bool IsVideo(string url)
        {
            var p = new Uri(url).AbsolutePath.ToLowerInvariant();
            return p.EndsWith(".mp4") || p.EndsWith(".mov");
        }

        private static string Id(JsonObject o) => (string?)o["id"] ?? throw new MetaApiException("conteneur sans id", 200);

        /// <summary>Interroge status_code toutes les N s (30 par défaut), 5 min au plus (doc Meta).</summary>
        private async Task<string> WaitFinishedAsync(string container, CancellationToken ct)
        {
            var waited = 0;
            while (true)
            {
                var s = await _graph.GetAsync(container, new Dictionary<string, string> { ["fields"] = "status_code,status" }, ct);
                var code = (string?)s["status_code"] ?? "INCONNU";
                if (code is "FINISHED" or "PUBLISHED") return "FINISHED";
                if (code is "ERROR" or "EXPIRED") return code + ((string?)s["status"] is { } detail ? " (" + detail + ")" : "");
                if (waited >= _o.ContainerPollMaxSeconds) return "IN_PROGRESS après " + waited + " s";
                await _delay(TimeSpan.FromSeconds(_o.ContainerPollSeconds), ct);
                waited += _o.ContainerPollSeconds;
            }
        }
    }
}
