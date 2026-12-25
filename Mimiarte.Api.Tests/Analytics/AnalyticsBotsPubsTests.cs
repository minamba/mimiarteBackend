using System;
using Mimiarte.Domain.Analytics;
using Xunit;

namespace Mimiarte.Api.Tests.Analytics
{
    /// <summary>
    /// Robots des pubs Meta (Min's, 25/12/2026 04:40 : « on peut pas eviter de compter les visite de bot ? ») :
    /// agents Meta et aperçus de liens, headless par Sec-CH-UA, rafale de visites d'un même lien utm.
    /// </summary>
    public class AnalyticsBotsPubsTests
    {
        // Vrais clients (dont les navigateurs intégrés des applications, qui ouvrent les pubs) : jamais des robots.
        private static readonly string[] Humans =
        {
            "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 Instagram 357.0.0.25.101 (iPhone15,2; iOS 18_1; fr_FR; fr; scale=3.00; 1179x2556; 664233022)",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 [FBAN/FBIOS;FBAV/490.0.0.40.107;FBBV/663541399;FBDV/iPhone15,2;FBMD/iPhone;FBSN/iOS;FBSV/18.1;FBSS/3;FBID/phone;FBLC/fr_FR;FBOP/5;FBRV/0]",
            "Mozilla/5.0 (Linux; Android 14; SM-S918B Build/UP1A.231005.007; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/131.0.6778.39 Mobile Safari/537.36 [FB_IAB/FB4A;FBAV/490.0.0.38.109;]",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 [Pinterest/iOS]",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 Snapchat/13.20.0 (like Safari/8618.1.15.10.15, panda)",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 [LinkedInApp]/9.30.1",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0",
        };

        public static TheoryData<string> HumanData() { var d = new TheoryData<string>(); foreach (var h in Humans) d.Add(h); return d; }

        public static TheoryData<string> PreviewBots => new()
        {
            "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)",
            "facebookexternalhit/1.1;line-poker/1.0",
            "Facebot",
            "facebookcatalog/1.0",
            "meta-externalagent/1.1 (+https://developers.facebook.com/docs/sharing/webmasters/crawler)",
            "meta-externalfetcher/1.1 (+https://developers.facebook.com/docs/sharing/webmasters/crawler)",
            "Twitterbot/1.0",
            "Slackbot-LinkExpanding 1.0 (+https://api.slack.com/robots)",
            "Slack-ImgProxy (+https://api.slack.com/robots)",
            "LinkedInBot/1.0 (compatible; Mozilla/5.0; Apache-HttpClient +http://www.linkedin.com)",
            "WhatsApp/2.23.20 A",
            "TelegramBot (like TwitterBot)",
            "Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)",
            "Mozilla/5.0 (Windows NT 6.1; WOW64) SkypeUriPreview Preview/0.5",
            "Pinterestbot/1.0 (+http://www.pinterest.com/bot.html)",
            "Mozilla/5.0 (compatible; Google-InspectionTool/1.0;)",
            "AdsBot-Google (+http://www.google.com/adsbot.html)",
            "Mediapartners-Google",
            "Mozilla/5.0 (compatible; GoogleOther)",
            "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36",
            "Bluesky Cardyb/1.1",
            "Iframely/1.3.1 (+https://iframely.com/docs/about)",
        };

        [Theory]
        [MemberData(nameof(HumanData))]
        public void Vrai_navigateur_jamais_pris_pour_un_robot(string ua)
        {
            Assert.False(AnalyticsBotSignatures.IsBot(ua, "\"Chromium\";v=\"131\", \"Google Chrome\";v=\"131\""));
            Assert.Null(AnalyticsBotSignatures.Reason(ua, null));
            // et l'ancien filtre ne les prend pas non plus (rien n'est changé dans AnalyticsExclusion)
            Assert.False(AnalyticsExclusion.IsBotUserAgent(ua));
        }

        [Theory]
        [MemberData(nameof(PreviewBots))]
        public void Agents_Meta_et_apercus_de_liens_ecartes(string ua) =>
            Assert.Equal(AnalyticsExclusion.Robot, AnalyticsBotSignatures.Reason(ua, null));

        [Fact]
        public void Headless_annonce_seulement_dans_Sec_CH_UA_ecarte()
        {
            const string chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
            Assert.True(AnalyticsBotSignatures.IsBot(chrome, "\"HeadlessChrome\";v=\"131\", \"Chromium\";v=\"131\""));
            Assert.False(AnalyticsBotSignatures.IsBot(chrome, "\"Google Chrome\";v=\"131\", \"Chromium\";v=\"131\""));
            Assert.False(AnalyticsBotSignatures.IsBot(chrome, null));
            Assert.False(AnalyticsBotSignatures.IsBot(null, null));
        }

        // ---------- Rafale ----------

        private static readonly DateTime T0 = new(2026, 12, 24, 17, 59, 0, DateTimeKind.Utc);
        private static readonly string Pub = AnalyticsBurstGuard.Key("meta", "paid", "cbo-fr")!;

        [Fact]
        public void Cle_utm_normalisee_et_absente_sans_utm()
        {
            Assert.Equal(AnalyticsBurstGuard.Key("Meta ", "PAID", "CBO-FR"), Pub);
            Assert.Null(AnalyticsBurstGuard.Key(null, " ", ""));
        }

        [Fact]
        public void Rafale_de_13_visiteurs_en_moins_d_une_minute_9_ecartes()
        {
            var g = new AnalyticsBurstGuard();
            var reasons = new string?[13];
            for (var i = 0; i < 13; i++) reasons[i] = g.Check(true, Pub, $"v{i}", T0.AddSeconds(i * 4));
            for (var i = 0; i < AnalyticsBurstGuard.Threshold - 1; i++) Assert.Null(reasons[i]);
            for (var i = AnalyticsBurstGuard.Threshold - 1; i < 13; i++) Assert.Equal(AnalyticsExclusion.Robot, reasons[i]);
        }

        [Fact]
        public void Quatre_visiteurs_en_une_minute_tous_comptes() // seuil : 5
        {
            var g = new AnalyticsBurstGuard();
            for (var i = 0; i < 4; i++) Assert.Null(g.Check(true, Pub, $"v{i}", T0.AddSeconds(i * 10)));
        }

        [Fact]
        public void Visites_espacees_de_plus_d_une_minute_au_total_comptees()
        {
            var g = new AnalyticsBurstGuard();
            // 10 visiteurs, un toutes les 16 s : jamais 5 dans la même fenêtre de 60 s
            for (var i = 0; i < 10; i++) Assert.Null(g.Check(true, Pub, $"v{i}", T0.AddSeconds(i * 16)));
        }

        [Fact]
        public void Meme_visiteur_qui_recharge_n_est_pas_une_rafale()
        {
            var g = new AnalyticsBurstGuard();
            for (var i = 0; i < 10; i++) Assert.Null(g.Check(true, Pub, "v1", T0.AddSeconds(i)));
        }

        [Fact]
        public void Campagnes_differentes_comptees_separement_et_sans_utm_jamais_concerne()
        {
            var g = new AnalyticsBurstGuard();
            for (var i = 0; i < 8; i++)
            {
                var key = AnalyticsBurstGuard.Key("meta", "paid", $"campagne-{i % 2}");
                Assert.Null(g.Check(true, key, $"v{i}", T0.AddSeconds(i)));      // 4 par campagne
                Assert.Null(g.Check(true, null, $"d{i}", T0.AddSeconds(i)));     // visites directes
            }
        }

        [Fact]
        public void Visiteur_de_rafale_reste_ecarte_sur_ses_autres_pages_puis_compte_s_il_interagit()
        {
            var g = new AnalyticsBurstGuard();
            for (var i = 0; i < 5; i++) g.Check(true, Pub, $"v{i}", T0.AddSeconds(i));
            // page suivante du robot, sans utm, 2 minutes après
            Assert.Equal(AnalyticsExclusion.Robot, g.Check(true, null, "v4", T0.AddMinutes(2)));
            // une interaction (événement) n'est jamais écartée et lève le repérage
            Assert.Null(g.Check(false, null, "v4", T0.AddMinutes(3)));
            Assert.Null(g.Check(true, null, "v4", T0.AddMinutes(4)));
            // et le repérage expire de lui-même (30 min)
            for (var i = 10; i < 15; i++) g.Check(true, Pub, $"v{i}", T0.AddHours(1).AddSeconds(i));
            Assert.Equal(AnalyticsExclusion.Robot, g.Check(true, null, "v14", T0.AddHours(1).AddMinutes(29)));
            Assert.Null(g.Check(true, null, "v14", T0.AddHours(1).AddMinutes(31)));
        }

        [Fact]
        public void Apres_la_rafale_la_campagne_redevient_comptee()
        {
            var g = new AnalyticsBurstGuard();
            for (var i = 0; i < 8; i++) g.Check(true, Pub, $"v{i}", T0.AddSeconds(i));
            Assert.Null(g.Check(true, Pub, "humain", T0.AddMinutes(5)));
        }
    }
}
