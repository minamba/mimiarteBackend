using Microsoft.Extensions.Caching.Memory;
using Mimiarte.Api.Services.Social;
using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;
using Mimiarte.Security;
using Xunit;

namespace Mimiarte.Api.Tests.Social
{
    /// <summary>Ajouts de Min's du 22/12/2026 : états, réseaux, étiquettes, CSV, génération en masse, relevés, heure conseillée.</summary>
    public class SocialPlanningTests
    {
        private readonly Clock _clock = new();
        private readonly InMemorySocialPostStore _store = new();
        private SocialPlanningService Svc() => new(_store, Opt.Of(), _clock.Fn);
        private DateTime Demain(int h = 18) => SocialRules.UtcToParis(_clock.Now).Date.AddDays(1).AddHours(h);

        private SocialPostInput Idee(string net = SocialNetworks.Instagram, SocialPostKind k = SocialPostKind.Reel, string? media = null,
            string? label = null) =>
            new(k, Demain(), 12, media is null ? Array.Empty<string>() : new[] { media }, "Légende", "#art", net, "Reel Alluvions", label,
                "Slimane", "IG-07", "Objectif : portée");

        [Fact]
        public void Droits_reseaux_visibles_d_office_pour_le_super_admin_seulement()
        {
            Assert.Contains(AdminPermissions.Reseaux, AdminPermissions.AllKeys);
            Assert.Contains(AdminPermissions.ReseauxValidation, AdminPermissions.AllKeys);
            Assert.DoesNotContain(AdminPermissions.Reseaux, AdminPermissions.DefaultAdminKeys);
            Assert.DoesNotContain(AdminPermissions.ReseauxValidation, AdminPermissions.DefaultAdminKeys);
            Assert.Contains(AdminPermissions.ReseauxValidation, SystemRoles.EffectivePermissions(SystemRoles.SuperAdmin, null));
            Assert.DoesNotContain(AdminPermissions.Reseaux, SystemRoles.EffectivePermissions(SystemRoles.Admin, null));
        }

        [Fact]
        public void Mode_essai_par_defaut() => Assert.False(new InstagramOptions().IsRealPublishing);

        [Fact]
        public async Task Idee_sans_media_puis_Pret_exige_le_media_et_le_droit_de_Mins()
        {
            var svc = Svc();
            var r = await svc.CreateAsync(Idee(), "slimane", default);
            Assert.True(r.Ok, r.Message);
            var id = r.Value!.Id;
            Assert.Equal(SocialPostStatus.Draft, r.Value.Status);
            Assert.Equal("Slimane", r.Value.Owner); Assert.Equal("IG-07", r.Value.Reference);
            Assert.True((await svc.SetStatusAsync(id, SocialPostStatus.PendingApproval, "slimane", false, null, null, null, default)).Ok);
            // Sans le droit reseaux-validation : refus, même si tout est prêt.
            Assert.Equal("DROIT_MANQUANT", (await svc.SetStatusAsync(id, SocialPostStatus.Approved, "slimane", false, null, null, null, default)).Code);
            // Avec le droit mais sans média : refus.
            Assert.Equal("MEDIAS_INVALIDES", (await svc.SetStatusAsync(id, SocialPostStatus.Approved, "mins", true, null, null, await svc.ShownHashAsync(id), default)).Code);
            var upd = await svc.UpdateAsync(id, Idee(media: "https://mimiarte.com/media/r.mp4"), "slimane", default);
            Assert.True(upd.Ok, upd.Message);
            Assert.Equal(SocialPostStatus.PendingApproval, upd.Value!.Status);
            var ok = await svc.SetStatusAsync(id, SocialPostStatus.Approved, "mins", true, null, null, await svc.ShownHashAsync(id), default);
            Assert.True(ok.Ok, ok.Message);
            Assert.Equal("mins", ok.Value!.ApprovedBy);
        }

        [Fact]
        public async Task Changer_l_heure_garde_la_validation_changer_la_legende_la_perd()
        {
            var svc = Svc();
            var id = (await svc.CreateAsync(Idee(media: "https://mimiarte.com/media/r.mp4"), "slimane", default)).Value!.Id;
            await svc.SubmitAsync(id, "slimane", default);
            await svc.ApproveShownAsync(id, "mins");
            var moved = await svc.MoveAsync(id, Demain(20), "slimane", default);
            Assert.True(moved.Ok, moved.Message);
            Assert.Equal(SocialPostStatus.Approved, moved.Value!.Status);
            var sch = await svc.ScheduleAsync(id, "slimane", default, Demain(12).AddMinutes(30));
            Assert.True(sch.Ok, sch.Message);
            Assert.Equal(SocialRules.ParisToUtc(Demain(12).AddMinutes(30)), sch.Value!.ScheduledAtUtc);
            var edit = Idee(media: "https://mimiarte.com/media/r.mp4") with { Caption = "autre texte", ScheduledAtParis = Demain(12) };
            var e = await svc.UpdateAsync(id, edit, "slimane", default);
            Assert.Equal(SocialPostStatus.Draft, e.Value!.Status);
            Assert.Null(e.Value.ApprovedHash);
        }

        [Fact]
        public async Task Reseau_non_connecte_idees_et_prevu_mais_jamais_programme()
        {
            var svc = Svc();
            var r = await svc.CreateAsync(Idee(SocialNetworks.YouTube, SocialPostKind.Short, "https://mimiarte.com/media/s.mp4"), "slimane", default);
            Assert.True(r.Ok, r.Message);
            var id = r.Value!.Id;
            await svc.SubmitAsync(id, "slimane", default);
            Assert.True((await svc.ApproveShownAsync(id, "mins")).Ok);
            Assert.Equal("RESEAU_NON_CONNECTE", (await svc.ScheduleAsync(id, "slimane", default)).Code);
            // Publié à la main avec son lien : permis (contenu validé).
            var pub = await svc.SetStatusAsync(id, SocialPostStatus.Published, "slimane", false, "https://youtube.com/shorts/abc", null, null, default);
            Assert.True(pub.Ok, pub.Message);
            Assert.Equal("https://youtube.com/shorts/abc", pub.Value!.Permalink);
        }

        [Fact]
        public void Formats_selon_le_reseau()
        {
            Assert.Equal("FORMAT_INCOMPATIBLE", SocialRules.Validate(Idee(SocialNetworks.Instagram, SocialPostKind.Tweet), Array.Empty<string>()).Code);
            Assert.True(SocialRules.Validate(Idee(SocialNetworks.X, SocialPostKind.Tweet), Array.Empty<string>()).Ok);
            Assert.Equal(new[] { SocialPostKind.Post, SocialPostKind.Reel, SocialPostKind.Carousel, SocialPostKind.Story },
                SocialNetworks.Find("instagram")!.Kinds);
            Assert.Equal("RESEAU_INVALIDE", SocialRules.Validate(Idee("myspace"), Array.Empty<string>()).Code);
        }

        [Fact]
        public async Task Publie_interdit_sans_validation_et_annulation()
        {
            var svc = Svc();
            var id = (await svc.CreateAsync(Idee(), "slimane", default)).Value!.Id;
            Assert.Equal("ETAT_INVALIDE", (await svc.SetStatusAsync(id, SocialPostStatus.Published, "slimane", false, null, null, null, default)).Code);
            Assert.Equal(SocialPostStatus.Cancelled, (await svc.SetStatusAsync(id, SocialPostStatus.Cancelled, "slimane", false, null, null, null, default)).Value!.Status);
            Assert.Equal(SocialPostStatus.Draft, (await svc.SetStatusAsync(id, SocialPostStatus.Draft, "slimane", false, null, null, null, default)).Value!.Status);
            Assert.Equal("ETAT_INVALIDE", (await svc.CreateAsync(Idee(), "x", default, SocialPostStatus.Approved)).Code);
        }

        [Fact]
        public async Task Import_csv_idee_et_prevu_seulement_erreurs_par_ligne()
        {
            var svc = Svc();
            await svc.SaveLabelAsync(new SocialLabel(0, "Exclu", "#C0392B"), default);
            var csv = "date;heure;réseau;type;titre;légende;hashtags;URL du média;référence de l'œuvre;étiquette;état\n"
                + "2026-12-28;12:30;Instagram;Reel;Reel Alluvions;\"Texte; avec point-virgule\";#art;https://mimiarte.com/media/a.mp4;12;Exclu;Prévu\n"
                + "29/12/2026;18h00;IG;Carrousel;Carrousel;;;;;;Idée\n"
                + "2026-12-30;10:00;Instagram;Reel;Refusé;;;;;;Prêt\n"
                + "2026-13-40;10:00;Instagram;Reel;Date fausse;;;;;;\n"
                + "2026-12-31;10:00;Instagram;Tweet;Mauvais format;;;;;;\n";
            var r = await svc.ImportCsvAsync(csv, "slimane", default);
            Assert.Equal(2, r.Created);
            Assert.Equal(3, r.Errors.Count);
            Assert.StartsWith("Ligne 4 :", r.Errors[0]);
            Assert.Contains("Idée ou Prévu", r.Errors[0]);
            Assert.StartsWith("Ligne 5 :", r.Errors[1]);
            Assert.StartsWith("Ligne 6 :", r.Errors[2]);
            var a = await svc.GetAsync(r.Ids[0], default);
            Assert.Equal(SocialPostStatus.PendingApproval, a!.Status);
            Assert.Equal("Texte; avec point-virgule", a.Caption);
            Assert.Equal("Exclu", a.Label);
            Assert.Equal(12, a.ArtworkId);
            Assert.Equal(SocialRules.ParisToUtc(new DateTime(2026, 12, 28, 12, 30, 0)), a.ScheduledAtUtc);
        }

        [Fact]
        public void Csv_colonnes_manquantes()
        {
            var rows = SocialCsv.Parse("date,heure\n2026-12-28,12:00\n");
            var r = Assert.Single(rows);
            Assert.Null(r.Input);
            Assert.Contains("Colonnes manquantes", r.Error);
        }

        [Fact]
        public async Task Generation_en_masse_une_idee_par_oeuvre_reparties_par_jour()
        {
            var svc = Svc();
            var req = new BulkIdeasRequest(new[] { new BulkIdeaItem(1, "Alluvions I"), new BulkIdeaItem(2, "Alluvions II"), new BulkIdeaItem(3, null) },
                SocialNetworks.Instagram, "Reel", Demain(12), 2, null, "Slimane");
            var r = await svc.CreateIdeasAsync(req, "slimane", default);
            Assert.Equal(3, r.Created);
            var posts = await _store.ListAsync(null, null, default);
            Assert.All(posts, p => Assert.Equal(SocialPostStatus.Draft, p.Status));
            Assert.All(posts, p => Assert.Empty(p.MediaUrls));                   // aucune génération payante ici
            Assert.Equal(new int?[] { 1, 2, 3 }, posts.Select(p => p.ArtworkId).ToArray());
            Assert.Equal("Reel · Alluvions I", posts[0].Title);
            Assert.Equal(SocialRules.ParisToUtc(Demain(14)), posts[1].ScheduledAtUtc);     // 2e du jour : +2 h
            Assert.Equal(SocialRules.ParisToUtc(Demain(12).AddDays(1)), posts[2].ScheduledAtUtc);
        }

        [Fact]
        public async Task Etiquettes_controlees()
        {
            var svc = Svc();
            Assert.Equal("ETIQUETTE_ABSENTE", (await svc.CreateAsync(Idee(label: "Coulisses"), "s", default)).Code);
            Assert.True((await svc.SaveLabelAsync(new SocialLabel(0, "Coulisses", "#2E86C1"), default)).Ok);
            Assert.Equal("ETIQUETTE_EXISTE", (await svc.SaveLabelAsync(new SocialLabel(0, "coulisses", "#2E86C1"), default)).Code);
            Assert.Equal("COULEUR_INVALIDE", (await svc.SaveLabelAsync(new SocialLabel(0, "Exclu", "rouge"), default)).Code);
            Assert.True((await svc.CreateAsync(Idee(label: "Coulisses"), "s", default)).Ok);
        }

        [Fact]
        public async Task Releve_des_abonnes_et_story_gardee_apres_expiration()
        {
            var live = true;
            var g = new FakeGraph
            {
                Respond = (_, path, _) => path switch
                {
                    "1784" => FakeGraph.J("{\"username\":\"mimiarteoff\",\"followers_count\":1200}"),
                    "1784/stories" => live
                        ? FakeGraph.J("{\"data\":[{\"id\":\"s1\",\"media_type\":\"IMAGE\",\"media_product_type\":\"STORY\",\"timestamp\":\"2026-12-22T10:00:00+0000\",\"media_url\":\"https://cdn.example/s1.jpg\"}]}")
                        : FakeGraph.J("{\"data\":[]}"),
                    "s1/insights" => FakeGraph.J("{\"data\":[{\"name\":\"reach\",\"values\":[{\"value\":321}]},{\"name\":\"views\",\"values\":[{\"value\":400}]}]}"),
                    _ => new System.Text.Json.Nodes.JsonObject(),
                },
            };
            var downloads = 0;
            var s = new InstagramStatsService(g, new MemoryCache(new MemoryCacheOptions()), Opt.Of(), _clock.Fn, _store,
                (_, _) => { downloads++; return Task.FromResult<(byte[], string)?>((new byte[] { 1, 2, 3 }, "image/jpeg")); });
            Assert.Equal(1, await s.SnapshotAsync(default));
            Assert.Equal(1, await s.SnapshotAsync(default));
            Assert.Equal(1, downloads);                                             // miniature gardée une fois
            _store.Followers[(SocialNetworks.Instagram, new DateOnly(2026, 12, 1))] =
                new SocialFollowerSnapshot(SocialNetworks.Instagram, new DateOnly(2026, 12, 1), 1150, _clock.Now.AddDays(-21));
            live = false;                                                           // story expirée chez Meta
            var r = await s.GetOverviewAsync(28, true, default);
            var story = Assert.Single(r.Media, m => m.Id == "s1");
            Assert.Equal(321, story.Reach);
            Assert.True(story.HasLocalThumbnail);
            Assert.NotNull(story.SnapshotAtUtc);
            Assert.Equal(50, r.GainedSinceFirst);
            Assert.Equal(2, r.Followers!.Count);
        }

        [Fact]
        public void Heure_conseillee_trois_jours_differents_aux_heures_de_pointe()
        {
            var online = new double[24];
            online[19] = 900; online[12] = 500; online[3] = 2000;                   // 3 h du matin : hors plage
            var slots = BestTimeAdvisor.Suggest(_clock.Now, online, Array.Empty<PastPerformance>());
            Assert.Equal(3, slots.Count);
            Assert.All(slots, x => Assert.Equal(19, x.ParisTime.Hour));
            Assert.Equal(3, slots.Select(x => x.ParisTime.Date).Distinct().Count());
            Assert.All(slots, x => Assert.True(SocialRules.ParisToUtc(x.ParisTime) > _clock.Now));
            // Sans aucune statistique : créneaux habituels, jamais d'erreur.
            Assert.Equal(3, BestTimeAdvisor.Suggest(_clock.Now, null, Array.Empty<PastPerformance>()).Count);
        }

        [Fact]
        public void Online_followers_ramenes_en_heure_de_Paris()
        {
            var j = FakeGraph.J("{\"data\":[{\"name\":\"online_followers\",\"values\":[{\"value\":{\"0\":10,\"11\":99}}]}]}");
            var paris = InstagramStatsService.ReadOnlineFollowers(j, 0)!;
            Assert.Equal(99, paris[12]);                                            // 11 h UTC = 12 h à Paris l'hiver
            Assert.Equal(10, paris[1]);
        }

        [Fact]
        public void Cle_de_service_absente_ou_courte_ferme_l_api()
        {
            Assert.False(new SocialServiceKeyOptions().IsValid("x"));
            Assert.False(new SocialServiceKeyOptions { Key = "court" }.IsValid("court"));
            var k = new string('k', 40);
            Assert.True(new SocialServiceKeyOptions { Key = k }.IsValid(k));
            Assert.False(new SocialServiceKeyOptions { Key = k }.IsValid(k + "x"));
        }
    }
}
