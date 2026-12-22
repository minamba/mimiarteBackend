using Mimiarte.Domain.Social;
using Xunit;

namespace Mimiarte.Api.Tests.Social
{
    public class SocialRulesTests
    {
        private static readonly string[] NoHosts = Array.Empty<string>();
        private static SocialPostInput In(SocialPostKind k, params string[] urls) =>
            new(k, new DateTime(2026, 12, 24, 18, 0, 0), null, urls, "Légende", "#art #mimiarte");

        [Fact]
        public void Paris_hiver_moins_une_heure_ete_moins_deux()
        {
            Assert.Equal(new DateTime(2026, 12, 24, 17, 0, 0), SocialRules.ParisToUtc(new DateTime(2026, 12, 24, 18, 0, 0)));
            Assert.Equal(new DateTime(2027, 7, 1, 16, 0, 0), SocialRules.ParisToUtc(new DateTime(2027, 7, 1, 18, 0, 0)));
        }

        [Theory]
        [InlineData(SocialPostKind.Post, "https://mimiarte.com/a.jpg", true)]
        [InlineData(SocialPostKind.Post, "https://mimiarte.com/a.png", false)]   // JPEG seulement
        [InlineData(SocialPostKind.Post, "http://mimiarte.com/a.jpg", false)]    // HTTPS obligatoire
        [InlineData(SocialPostKind.Reel, "https://mimiarte.com/r.mp4", true)]
        [InlineData(SocialPostKind.Reel, "https://mimiarte.com/r.jpg", false)]
        [InlineData(SocialPostKind.Story, "https://mimiarte.com/s.jpg", true)]
        public void Validation_des_medias(SocialPostKind k, string url, bool ok) =>
            Assert.Equal(ok, SocialRules.Validate(In(k, url), NoHosts).Ok);

        [Fact]
        public void Carrousel_de_2_a_10_medias()
        {
            Assert.False(SocialRules.Validate(In(SocialPostKind.Carousel, "https://x.com/1.jpg"), NoHosts).Ok);
            Assert.True(SocialRules.Validate(In(SocialPostKind.Carousel, "https://x.com/1.jpg", "https://x.com/2.mp4"), NoHosts).Ok);
            var eleven = Enumerable.Range(1, 11).Select(i => $"https://x.com/{i}.jpg").ToArray();
            Assert.False(SocialRules.Validate(In(SocialPostKind.Carousel, eleven), NoHosts).Ok);
        }

        [Fact]
        public void Hotes_autorises_et_sous_domaines()
        {
            var hosts = new[] { "mimiarte.com" };
            Assert.True(SocialRules.Validate(In(SocialPostKind.Post, "https://media.mimiarte.com/a.jpg"), hosts).Ok);
            var r = SocialRules.Validate(In(SocialPostKind.Post, "https://evilmimiarte.com/a.jpg"), hosts);
            Assert.Equal("MEDIA_HOTE_REFUSE", r.Code);
        }

        [Fact]
        public void Legende_2200_caracteres_et_30_hashtags_au_plus()
        {
            var longue = new SocialPostInput(SocialPostKind.Post, DateTime.Now, null, new[] { "https://x.com/a.jpg" }, new string('a', 2201), "");
            Assert.Equal("LEGENDE_TROP_LONGUE", SocialRules.Validate(longue, NoHosts).Code);
            var tags = string.Join(" ", Enumerable.Range(1, 31).Select(i => "#t" + i));
            var trop = new SocialPostInput(SocialPostKind.Post, DateTime.Now, null, new[] { "https://x.com/a.jpg" }, "x", tags);
            Assert.Equal("TROP_DE_HASHTAGS", SocialRules.Validate(trop, NoHosts).Code);
        }

        [Fact]
        public void Anti_doublon_meme_media_meme_jour_de_Paris()
        {
            var a = new SocialPost { Id = 1, MediaUrls = { "https://x.com/a.jpg" }, ScheduledAtUtc = new DateTime(2026, 12, 24, 8, 0, 0) };
            var b = new SocialPost { Id = 2, MediaUrls = { "https://x.com/a.jpg" }, ScheduledAtUtc = new DateTime(2026, 12, 24, 20, 0, 0) };
            Assert.Equal("DOUBLON", SocialRules.CheckDuplicate(b, new[] { a }).Code);
            // 23:30 UTC le 24 = 00:30 à Paris le 25 : autre jour.
            b.ScheduledAtUtc = new DateTime(2026, 12, 24, 23, 30, 0);
            Assert.True(SocialRules.CheckDuplicate(b, new[] { a }).Ok);
            // Un échec abandonné ne bloque pas.
            b.ScheduledAtUtc = a.ScheduledAtUtc; a.Status = SocialPostStatus.Failed;
            Assert.True(SocialRules.CheckDuplicate(b, new[] { a }).Ok);
        }

        [Fact]
        public void Circuit_complet_et_validation_perimee_apres_modification()
        {
            var now = new DateTime(2026, 12, 22, 17, 0, 0);
            var p = new SocialPost { MediaUrls = { "https://x.com/a.jpg" }, ScheduledAtUtc = now.AddDays(1) };
            Assert.False(SocialRules.Schedule(p, now, true).Ok);                 // brouillon : pas programmable
            Assert.False(SocialRules.Approve(p, "mins", now, NoHosts).Ok);          // pas encore à valider
            Assert.True(SocialRules.Submit(p).Ok);
            Assert.True(SocialRules.Approve(p, "mins", now, NoHosts).Ok);
            Assert.Equal(SocialPostStatus.Approved, p.Status);
            p.Caption = "changée";
            Assert.Equal("VALIDATION_PERIMEE", SocialRules.Schedule(p, now, true).Code);
            SocialRules.AfterContentEdit(p);
            Assert.Equal(SocialPostStatus.Draft, p.Status);
            Assert.Null(p.ApprovedHash);
        }

        [Fact]
        public void Publication_seulement_si_programme_valide_et_echu()
        {
            var now = new DateTime(2026, 12, 22, 17, 0, 0);
            var p = new SocialPost { MediaUrls = { "https://x.com/a.jpg" }, ScheduledAtUtc = now.AddMinutes(5), Status = SocialPostStatus.PendingApproval };
            SocialRules.Approve(p, "mins", now, NoHosts);
            Assert.True(SocialRules.Schedule(p, now, true).Ok);
            Assert.False(SocialRules.MayPublish(p, now));                  // pas encore l'heure
            Assert.True(SocialRules.MayPublish(p, now.AddMinutes(5)));
            p.Hashtags = "#ajout";                                         // contenu changé en douce
            Assert.False(SocialRules.MayPublish(p, now.AddMinutes(5)));
        }

        [Fact]
        public void Deux_echecs_identiques_bloquent_la_relance()
        {
            var now = new DateTime(2026, 12, 22, 17, 0, 0);
            var p = new SocialPost { MediaUrls = { "https://x.com/a.jpg" }, ScheduledAtUtc = now.AddMinutes(-1), Status = SocialPostStatus.PendingApproval };
            SocialRules.Approve(p, "mins", now, NoHosts);
            SocialRules.MarkFailed(p, "Meta 400 : Invalid image");
            Assert.True(SocialRules.Retry(p, now).Ok);
            Assert.True(p.ScheduledAtUtc > now);                           // heure passée décalée d'une minute
            SocialRules.MarkFailed(p, "Meta 400 : Invalid image");
            Assert.Equal("DEUX_ECHECS_IDENTIQUES", SocialRules.Retry(p, now).Code);
        }

        [Fact]
        public void Refus_exige_un_motif()
        {
            var p = new SocialPost { Status = SocialPostStatus.PendingApproval };
            Assert.Equal("MOTIF_REQUIS", SocialRules.Reject(p, " ").Code);
            Assert.True(SocialRules.Reject(p, "image floue").Ok);
            Assert.Equal(SocialPostStatus.Draft, p.Status);
        }
    }
}
