using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Api.Services.Social;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;
using Xunit;

namespace Mimiarte.Api.Tests.Social
{
    public class InstagramClientTests
    {
        [Fact]
        public async Task Get_jeton_en_entete_Bearer_jamais_dans_l_url_appsecret_proof_et_version()
        {
            var h = new FakeHandler { Body = "{\"id\":\"1784\"}" };
            var c = new InstagramGraphClient(new HttpClient(h), Opt.Of(o => o.AppSecret = "SECRET"));
            await c.GetAsync("1784", new Dictionary<string, string> { ["fields"] = "username", ["access_token"] = "INTRUS" }, default);
            var r = h.Requests.Single();
            Assert.StartsWith("https://graph.facebook.com/v27.0/1784?", r.Url);
            Assert.Equal("Bearer JETON-TEST", r.Authorization);
            Assert.DoesNotContain("access_token", r.Url);                   // B006 : ni le jeton ni un access_token passé par erreur
            Assert.DoesNotContain("JETON", r.Url);
            Assert.DoesNotContain("INTRUS", r.Url);
            Assert.Contains("appsecret_proof=" + InstagramGraphClient.AppSecretProof("JETON-TEST", "SECRET"), r.Url);
        }

        [Fact]
        public async Task Post_envoie_un_formulaire_jeton_en_entete_ni_url_ni_corps()
        {
            var h = new FakeHandler { Body = "{\"id\":\"c1\"}" };
            var c = new InstagramGraphClient(new HttpClient(h), Opt.Of());
            await c.PostAsync("1784/media", new Dictionary<string, string> { ["image_url"] = "https://x.com/a.jpg" }, default);
            var r = h.Requests.Single();
            Assert.Equal("Bearer JETON-TEST", r.Authorization);
            Assert.DoesNotContain("JETON", r.Url);
            Assert.DoesNotContain("JETON", r.Body);
            Assert.DoesNotContain("access_token", r.Body);
            Assert.Contains("image_url=", r.Body);
        }

        [Theory]
        [InlineData("https://scontent-cdg4-1.cdninstagram.com/v/t51/a.jpg", true)]
        [InlineData("https://scontent.xx.fbcdn.net/v/a.jpg", true)]
        [InlineData("https://fbcdn.net/a.jpg", true)]
        [InlineData("http://scontent.cdninstagram.com/a.jpg", false)]       // HTTP refusé
        [InlineData("https://fbcdn.net.exemple.com/a.jpg", false)]         // faux suffixe
        [InlineData("https://evilfbcdn.net/a.jpg", false)]                 // pas un sous-domaine
        [InlineData("https://metadata.internal/latest/meta-data", false)]
        [InlineData("https://mimiarte.com/a.jpg", false)]
        public void Miniatures_seulement_depuis_les_CDN_de_Meta(string url, bool ok) =>
            Assert.Equal(ok, SocialServiceCollectionExtensions.IsAllowedThumbnailUrl(url));

        [Fact]
        public async Task Erreur_Meta_garde_le_message_exact_et_le_code()
        {
            var h = new FakeHandler
            {
                Status = HttpStatusCode.BadRequest,
                Body = "{\"error\":{\"message\":\"Invalid OAuth access token.\",\"type\":\"OAuthException\",\"code\":190,\"error_subcode\":463}}",
            };
            var c = new InstagramGraphClient(new HttpClient(h), Opt.Of());
            var e = await Assert.ThrowsAsync<MetaApiException>(() => c.GetAsync("1784", new Dictionary<string, string>(), default));
            Assert.Equal(190, e.Code);
            Assert.Equal("Meta 400 (code 190, sous-code 463) : Invalid OAuth access token.", e.Display);
        }

        [Fact]
        public void Sans_jeton_non_configure_et_jeton_lu_dans_le_fichier_secret()
        {
            var o = new InstagramOptions { IgUserId = "1784" };
            Assert.False(new InstagramGraphClient(new HttpClient(), Microsoft.Extensions.Options.Options.Create(o)).IsConfigured);
            o.AccessTokenFile = "/secret/meta";
            Assert.Equal("JETON-FICHIER", o.ResolveToken(_ => "JETON-FICHIER\n"));
            var env = new InstagramOptions().WithEnvironment(n => n == "META_ACCESS_TOKEN" ? "J" : n == "IG_USER_ID" ? "42" : null);
            Assert.Equal("42", env.IgUserId);
            Assert.Equal("J", env.ResolveToken());
        }
    }

    public class InstagramStatsTests
    {
        private static FakeGraph StatsGraph() => new()
        {
            Respond = (m, path, a) => path switch
            {
                "1784" => FakeGraph.J("{\"username\":\"mimiarte\",\"followers_count\":1200,\"follows_count\":10,\"media_count\":3}"),
                "1784/insights" when a["metric"] == "follower_count" =>
                    FakeGraph.J("{\"data\":[{\"name\":\"follower_count\",\"values\":[{\"value\":3},{\"value\":4}]}]}"),
                "1784/insights" => FakeGraph.J("{\"data\":[{\"name\":\"reach\",\"total_value\":{\"value\":5000}},{\"name\":\"views\",\"total_value\":{\"value\":9000}},{\"name\":\"profile_views\",\"total_value\":{\"value\":80}}]}"),
                "1784/media" => FakeGraph.J("{\"data\":[{\"id\":\"m1\",\"media_type\":\"VIDEO\",\"media_product_type\":\"REELS\",\"permalink\":\"https://www.instagram.com/reel/x/\",\"like_count\":12,\"comments_count\":2,\"timestamp\":\"2026-12-20T10:00:00+0000\"}]}"),
                "m1/insights" => FakeGraph.J("{\"data\":[{\"name\":\"reach\",\"values\":[{\"value\":700}]},{\"name\":\"views\",\"values\":[{\"value\":1500}]},{\"name\":\"saved\",\"values\":[{\"value\":9}]},{\"name\":\"shares\",\"values\":[{\"value\":4}]},{\"name\":\"likes\",\"values\":[{\"value\":12}]}]}"),
                _ => new System.Text.Json.Nodes.JsonObject(),
            },
        };

        [Fact]
        public async Task Non_configure_renvoie_l_ecran_connexion_sans_appel()
        {
            var g = new FakeGraph { IsConfigured = false };
            var s = new InstagramStatsService(g, new MemoryCache(new MemoryCacheOptions()), Opt.Of());
            var r = await s.GetOverviewAsync(7, false, default);
            Assert.False(r.Configured);
            Assert.Null(r.Error);
            Assert.Empty(g.Calls);
        }

        [Fact]
        public async Task Stats_du_compte_et_des_posts_puis_cache()
        {
            var g = StatsGraph();
            var s = new InstagramStatsService(g, new MemoryCache(new MemoryCacheOptions()), Opt.Of());
            var r = await s.GetOverviewAsync(28, false, default);
            Assert.Equal(28, r.Days);
            Assert.Equal(1200, r.Profile!.Followers);
            Assert.Equal(5000, r.Totals!.Reach);
            Assert.Equal(9000, r.Totals.Views);
            Assert.Equal(7, r.Totals.FollowerGrowth);
            var m = Assert.Single(r.Media);
            Assert.Equal(1500, m.Views); Assert.Equal(9, m.Saves); Assert.Equal(4, m.Shares); Assert.Equal(700, m.Reach);
            var insights = g.Calls.First(c => c.Path == "1784/insights");
            Assert.Equal("total_value", insights.Args["metric_type"]);
            Assert.DoesNotContain("impressions", insights.Args["metric"]); // retirée par Meta (21/04/2025)

            var n = g.Calls.Count;
            await s.GetOverviewAsync(28, false, default);
            Assert.Equal(n, g.Calls.Count);                                 // servi par le cache
            await s.GetOverviewAsync(28, true, default);
            Assert.True(g.Calls.Count > n);                                 // « Actualiser » force la relecture
        }

        [Fact]
        public async Task Erreur_Meta_affichee_et_pas_mise_en_cache()
        {
            var g = new FakeGraph { Respond = (_, _, _) => throw new MetaApiException("Unsupported get request.", 400, 100) };
            var s = new InstagramStatsService(g, new MemoryCache(new MemoryCacheOptions()), Opt.Of());
            var r = await s.GetOverviewAsync(7, false, default);
            Assert.True(r.Configured);
            Assert.Equal("Meta 400 (code 100) : Unsupported get request.", r.Error);
            await s.GetOverviewAsync(7, false, default);
            Assert.Equal(2, g.Calls.Count);
        }
    }

    public class InstagramPublishingTests
    {
        private readonly Clock _clock = new();
        private readonly InMemorySocialPostStore _store = new();

        private async Task<int> ScheduledPost(SocialPostKind kind, params string[] urls)
        {
            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            var created = await svc.CreateAsync(new SocialPostInput(kind,
                SocialRules.UtcToParis(_clock.Now.AddMinutes(10)), 7, urls, "Alluvions", "#art"), "souleymane", default);
            Assert.True(created.Ok, created.Message);
            var id = created.Value!.Id;
            Assert.True((await svc.SubmitAsync(id, "souleymane", default)).Ok);
            Assert.True((await svc.ApproveShownAsync(id, "mins")).Ok);
            Assert.True((await svc.ScheduleAsync(id, "souleymane", default)).Ok);
            return id;
        }

        private SocialPublishingRun Run(FakeGraph g, Action<InstagramOptions>? set = null) =>
            new(_store, new InstagramPublisher(g, Opt.Of(set), (_, _) => Task.CompletedTask), _clock.Fn);

        private static FakeGraph HappyGraph(params string[] statuses)
        {
            var queue = new Queue<string>(statuses.Length == 0 ? new[] { "FINISHED" } : statuses);
            var n = 0;
            return new FakeGraph
            {
                Respond = (m, path, a) => (m, path) switch
                {
                    ("GET", "1784/content_publishing_limit") => FakeGraph.J("{\"data\":[{\"quota_usage\":2,\"config\":{\"quota_total\":100}}]}"),
                    ("POST", "1784/media") => FakeGraph.J($"{{\"id\":\"c{++n}\"}}"),
                    ("POST", "1784/media_publish") => FakeGraph.J("{\"id\":\"m99\"}"),
                    ("GET", "m99") => FakeGraph.J("{\"permalink\":\"https://www.instagram.com/p/abc/\"}"),
                    ("GET", _) when a.ContainsKey("fields") && a["fields"].StartsWith("status_code") =>
                        FakeGraph.J($"{{\"status_code\":\"{(queue.Count > 1 ? queue.Dequeue() : queue.Peek())}\"}}"),
                    _ => new System.Text.Json.Nodes.JsonObject(),
                },
            };
        }

        [Fact]
        public async Task Rien_avant_l_heure_puis_image_publiee_avec_son_lien()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var g = HappyGraph("IN_PROGRESS", "FINISHED");
            Assert.Equal(0, await Run(g).RunOnceAsync(default));
            Assert.Empty(g.Calls);

            _clock.Now = _clock.Now.AddMinutes(10);
            Assert.Equal(1, await Run(g).RunOnceAsync(default));
            var p = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Published, p.Status);
            Assert.Equal("https://www.instagram.com/p/abc/", p.Permalink);
            var create = g.Calls.Single(c => c.Path == "1784/media");
            Assert.Equal("https://mimiarte.com/a.jpg", create.Args["image_url"]);
            Assert.Equal("Alluvions\n\n#art", create.Args["caption"]);
            Assert.Equal("c1", g.Calls.Single(c => c.Path == "1784/media_publish").Args["creation_id"]);
            Assert.Equal(2, g.Calls.Count(c => c.Path == "c1"));          // IN_PROGRESS puis FINISHED

            Assert.Equal(0, await Run(g).RunOnceAsync(default));          // idempotent : pas de 2e publication
            Assert.Single(g.Calls, c => c.Path == "1784/media_publish");
        }

        [Fact]
        public async Task Reel_avec_share_to_feed_et_carrousel_avec_enfants()
        {
            await ScheduledPost(SocialPostKind.Reel, "https://mimiarte.com/r.mp4");
            await ScheduledPost(SocialPostKind.Carousel, "https://mimiarte.com/1.jpg", "https://mimiarte.com/2.jpg");
            var g = HappyGraph();
            _clock.Now = _clock.Now.AddMinutes(11);
            Assert.Equal(2, await Run(g).RunOnceAsync(default));
            var creates = g.Calls.Where(c => c.Path == "1784/media").Select(c => c.Args).ToList();
            Assert.Contains(creates, a => a.TryGetValue("media_type", out var t) && t == "REELS"
                && a["video_url"] == "https://mimiarte.com/r.mp4" && a["share_to_feed"] == "true");
            Assert.Equal(2, creates.Count(a => a.TryGetValue("is_carousel_item", out var v) && v == "true"));
            var parent = creates.Single(a => a.TryGetValue("media_type", out var t) && t == "CAROUSEL");
            Assert.Equal(2, parent["children"].Split(',').Length);
        }

        [Fact]
        public async Task Mode_essai_n_appelle_jamais_Meta()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var g = HappyGraph();
            _clock.Now = _clock.Now.AddMinutes(10);
            await Run(g, o => o.PublishMode = "essai").RunOnceAsync(default);
            Assert.Empty(g.Calls);
            var p = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Approved, p.Status);
            Assert.Contains((await _store.ListEventsAsync(id, default)), e => e.Detail.StartsWith("ESSAI"));
        }

        [Fact]
        public async Task Conteneur_en_erreur_donne_echec_avec_message()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var g = HappyGraph("ERROR");
            _clock.Now = _clock.Now.AddMinutes(10);
            await Run(g).RunOnceAsync(default);
            var p = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Failed, p.Status);
            Assert.Equal("Conteneur c1 : status_code ERROR.", p.LastError);
            Assert.Null(p.ContainerId);                                    // conteneur en erreur : jamais réutilisé
            Assert.DoesNotContain(g.Calls, c => c.Path == "1784/media_publish");
        }

        [Fact]
        public async Task Erreur_Meta_exacte_puis_deux_echecs_identiques_arretent()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var g = new FakeGraph
            {
                Respond = (m, path, _) => path == "1784/media"
                    ? throw new MetaApiException("Only photo or video can be accepted as media type.", 400, 9004, 2207052)
                    : FakeGraph.J("{\"data\":[]}"),
            };
            _clock.Now = _clock.Now.AddMinutes(10);
            await Run(g).RunOnceAsync(default);
            var p = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Failed, p.Status);
            Assert.Equal("Meta 400 (code 9004, sous-code 2207052) : Only photo or video can be accepted as media type.", p.LastError);

            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            Assert.True((await svc.RetryAsync(id, "souleymane", default)).Ok);
            _clock.Now = _clock.Now.AddMinutes(2);
            await Run(g).RunOnceAsync(default);
            Assert.Equal("DEUX_ECHECS_IDENTIQUES", (await svc.RetryAsync(id, "souleymane", default)).Code);
        }

        [Fact]
        public async Task Limite_de_publication_atteinte_aucun_conteneur()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var g = new FakeGraph { Respond = (_, _, _) => FakeGraph.J("{\"data\":[{\"quota_usage\":100,\"config\":{\"quota_total\":100}}]}") };
            _clock.Now = _clock.Now.AddMinutes(10);
            await Run(g).RunOnceAsync(default);
            Assert.Equal("Limite Meta atteinte : 100/100 publications sur 24 h.", (await _store.GetAsync(id, default))!.LastError);
            Assert.DoesNotContain(g.Calls, c => c.Path == "1784/media");
        }

        [Fact]
        public async Task Publication_interrompue_jamais_republiee_a_l_aveugle()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            _clock.Now = _clock.Now.AddMinutes(10);
            Assert.True(await _store.TryMoveAsync(id, SocialPostStatus.Scheduled, SocialPostStatus.Publishing, _clock.Now, default));
            _clock.Now = _clock.Now.AddMinutes(20);                       // redémarrage pendant la publication
            var g = HappyGraph();
            await Run(g).RunOnceAsync(default);
            var p = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Failed, p.Status);
            Assert.StartsWith("Publication interrompue", p.LastError);
            Assert.Empty(g.Calls);
        }

        [Fact]
        public async Task Modifier_un_post_programme_le_sort_de_la_file()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            var r = await svc.UpdateAsync(id, new SocialPostInput(SocialPostKind.Post,
                SocialRules.UtcToParis(_clock.Now.AddMinutes(10)), 7, new[] { "https://mimiarte.com/a.jpg" }, "Autre légende", "#art"), "slimane", default);
            Assert.Equal(SocialPostStatus.Draft, r.Value!.Status);
            _clock.Now = _clock.Now.AddMinutes(10);
            var g = HappyGraph();
            await Run(g).RunOnceAsync(default);
            Assert.Empty(g.Calls);
        }

        // ---------------------------------------------------------------- B005 (Omar) : concurrence

        private SocialPostInput Edit(string caption) => new(SocialPostKind.Post,
            SocialRules.UtcToParis(_clock.Now.AddMinutes(10)), 7, new[] { "https://mimiarte.com/a.jpg" }, caption, "#art");

        [Fact]
        public async Task B005_legende_lue_en_programme_ecrite_apres_la_prise_refusee_ETAT_CHANGE()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            // L'admin lit le post « Programmé » ; la tâche le prend juste avant que l'admin écrive la légende B.
            _store.BeforeNextUpdate = async () =>
                Assert.True(await _store.TryMoveAsync(id, SocialPostStatus.Scheduled, SocialPostStatus.Publishing, _clock.Now, default));
            var r = await svc.UpdateAsync(id, Edit("Légende B jamais validée"), "slimane", default);
            Assert.Equal("ETAT_CHANGE", r.Code);                             // WHERE status = Programmé : 0 ligne écrite
            var p = (await _store.GetAsync(id, default))!;
            Assert.Equal("Alluvions", p.Caption);                           // la légende B n'a jamais été écrite
            Assert.Equal(SocialPostStatus.Publishing, p.Status);
            Assert.Equal(p.ApprovedHash, p.ContentHash());                  // la tâche publiera le contenu validé, rien d'autre
        }

        [Fact]
        public async Task B005_modification_refusee_pendant_la_publication_Meta_ne_recoit_que_le_contenu_valide()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            _clock.Now = _clock.Now.AddMinutes(10);
            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            ServiceResult<SocialPost>? admin = null;
            // Juste après la prise exclusive : l'admin tente d'enregistrer une nouvelle légende.
            _store.AfterNextTake = async _ => admin = await svc.UpdateAsync(id, Edit("Légende B jamais validée"), "slimane", default);
            var g = HappyGraph();
            Assert.Equal(1, await Run(g).RunOnceAsync(default));
            Assert.NotNull(admin);
            Assert.False(admin!.Ok);                                         // « En cours » ne se modifie pas
            var create = g.Calls.Single(c => c.Path == "1784/media");
            Assert.Equal("Alluvions\n\n#art", create.Args["caption"]);       // Meta n'a reçu que le contenu validé
            Assert.DoesNotContain(g.Calls, c => c.Args.Values.Any(v => v.Contains("Légende B")));
        }

        [Fact]
        public async Task B005_legende_modifiee_pendant_la_publication_le_faux_Meta_ne_recoit_rien()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            _clock.Now = _clock.Now.AddMinutes(10);
            // Écriture concurrente déjà passée (même sans condition) : légende B, état laissé « En cours ».
            _store.AfterNextTake = async pid =>
            {
                var p = (await _store.GetAsync(pid, default))!;
                p.Caption = "Légende B jamais validée";
                _store.ForceWrite(p);
            };
            var g = HappyGraph();
            Assert.Equal(0, await Run(g).RunOnceAsync(default));
            Assert.Empty(g.Calls);
            var after = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Failed, after.Status);
            Assert.Equal("Publication abandonnée sans appel à Meta : le contenu n'est plus celui validé par Min's.", after.LastError);
        }

        [Fact]
        public async Task B005_post_repasse_en_idee_apres_la_prise_abandon_sans_Meta_ni_Publie()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            _clock.Now = _clock.Now.AddMinutes(10);
            _store.AfterNextTake = async pid =>
            {
                var p = (await _store.GetAsync(pid, default))!;
                p.Caption = "Légende B"; p.Status = SocialPostStatus.Draft; p.ApprovedHash = null; p.ApprovedAtUtc = null;
                _store.ForceWrite(p);                                       // l'ancien UpdateAsync sans condition
            };
            var g = HappyGraph();
            await Run(g).RunOnceAsync(default);
            Assert.Empty(g.Calls);
            var after = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Draft, after.Status);             // jamais « Publié » écrit par-dessus
            Assert.Contains(await _store.ListEventsAsync(id, default), e => e.Detail.StartsWith("Publication abandonnée sans appel à Meta"));
        }

        [Fact]
        public async Task B005_heure_repoussee_pendant_la_prise_retour_en_file_sans_Meta()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            _clock.Now = _clock.Now.AddMinutes(10);
            var later = _clock.Now.AddHours(2);
            _store.AfterNextTake = async pid =>
            {
                var p = (await _store.GetAsync(pid, default))!;
                p.ScheduledAtUtc = later;                                   // seule l'heure change : validation gardée
                _store.ForceWrite(p);
            };
            var g = HappyGraph();
            Assert.Equal(0, await Run(g).RunOnceAsync(default));
            Assert.Empty(g.Calls);
            var after = (await _store.GetAsync(id, default))!;
            Assert.Equal(SocialPostStatus.Scheduled, after.Status);
            Assert.Equal(later, after.ScheduledAtUtc);
        }

        [Fact]
        public async Task B005_transition_refusee_si_l_etat_change_entre_controle_et_ecriture()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            // La tâche prend le post entre la lecture (Programmé) et l'écriture de « Déprogrammer ».
            _store.BeforeNextUpdate = async () =>
                Assert.True(await _store.TryMoveAsync(id, SocialPostStatus.Scheduled, SocialPostStatus.Publishing, _clock.Now, default));
            var r = await svc.UnscheduleAsync(id, "slimane", default);
            Assert.Equal("ETAT_CHANGE", r.Code);
            Assert.Equal(SocialPostStatus.Publishing, (await _store.GetAsync(id, default))!.Status);
        }

        [Fact]
        public async Task B005_publie_a_la_main_refuse_si_le_contenu_n_est_plus_celui_valide()
        {
            var id = await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var p = (await _store.GetAsync(id, default))!;
            p.Caption = "Légende B"; _store.ForceWrite(p);                  // état Programmé, empreinte périmée
            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            var r = await svc.SetStatusAsync(id, SocialPostStatus.Published, "slimane", false, "https://www.instagram.com/p/x/", null, null, default);
            Assert.Equal("VALIDATION_PERIMEE", r.Code);
        }

        [Fact]
        public async Task Doublon_refuse_a_la_creation()
        {
            await ScheduledPost(SocialPostKind.Post, "https://mimiarte.com/a.jpg");
            var svc = new SocialPlanningService(_store, Opt.Of(), _clock.Fn);
            var r = await svc.CreateAsync(new SocialPostInput(SocialPostKind.Post, SocialRules.UtcToParis(_clock.Now.AddHours(3)),
                null, new[] { "https://mimiarte.com/a.jpg" }, "", ""), "slimane", default);
            Assert.Equal("DOUBLON", r.Code);
        }
    }
}
