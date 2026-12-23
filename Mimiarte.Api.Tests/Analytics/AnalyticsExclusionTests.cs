using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Analytics;
using Mimiarte.Domain.Analytics;
using Mimiarte.Domain.Repositories;
using Moq;

namespace Mimiarte.Api.Tests.Analytics
{
    /// <summary>
    /// Fréquentation sans robots ni équipe (23/12/2026) : banc des user-agents, heuristique simple, et preuve que la
    /// page vue exclue part dans le compteur à part (Kind « exclu ») au lieu d'être comptée ou effacée.
    /// </summary>
    public class AnalyticsExclusionTests
    {
        // Vrais navigateurs, dont ceux des publicités Meta (navigateur intégré Instagram / Facebook) : toujours comptés.
        public const string ChromeAndroid = "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";
        public const string SafariIphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1";
        public const string InstagramIphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 Instagram 357.0.0.25.101 (iPhone15,2; iOS 18_1; fr_FR; fr; scale=3.00; 1179x2556; 664233022)";
        public const string FacebookIphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 [FBAN/FBIOS;FBAV/490.0.0.40.107;FBBV/663541399;FBDV/iPhone15,2;FBMD/iPhone;FBSN/iOS;FBSV/18.1;FBSS/3;FBID/phone;FBLC/fr_FR;FBOP/5;FBRV/0]";
        public const string FacebookAndroid = "Mozilla/5.0 (Linux; Android 14; SM-S918B Build/UP1A.231005.007; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/131.0.6778.39 Mobile Safari/537.36 [FB_IAB/FB4A;FBAV/490.0.0.38.109;]";
        public const string FirefoxWindows = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0";
        public const string EdgeMac = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0";

        public static TheoryData<string> Humans => new() { ChromeAndroid, SafariIphone, InstagramIphone, FacebookIphone, FacebookAndroid, FirefoxWindows, EdgeMac };

        public static TheoryData<string> Bots => new()
        {
            "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)",
            "facebookcatalog/1.0",
            "meta-externalagent/1.1 (+https://developers.facebook.com/docs/sharing/webmasters/crawler)",
            "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)",
            "Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X Build/MMB29P) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.6778.69 Mobile Safari/537.36 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)",
            "Mozilla/5.0 (compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm)",
            "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Chrome-Lighthouse",
            "Mozilla/5.0 (compatible; AhrefsBot/7.0; +http://ahrefs.com/robot/)",
            "Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; GPTBot/1.2; +https://openai.com/gptbot)",
            "WhatsApp/2.24 A (iPhone) link preview",
            "TelegramBot (like TwitterBot)",
            "curl/8.4.0 (x86_64-pc-linux-gnu)",
            "python-requests/2.31.0 something",
            "Mozilla/5.0",
            "",
        };

        private static AnalyticsExclusion.Signals Human(string ua = ChromeAndroid) =>
            new(ua, HasAcceptLanguage: true, StaffUser: false, StaffDevice: false, Automated: false, IsPage: true,
                ScreenWidth: 390, Language: "fr-FR", Path: "/artworks/le-figuier");

        [Theory]
        [MemberData(nameof(Humans))]
        public void Vrai_navigateur_compte(string ua) => Assert.Null(AnalyticsExclusion.Reason(Human(ua)));

        [Theory]
        [MemberData(nameof(Bots))]
        public void Robot_connu_exclu(string ua) => Assert.Equal(AnalyticsExclusion.Robot, AnalyticsExclusion.Reason(Human(ua)));

        [Fact]
        public void Navigateur_pilote_exclu_meme_avec_un_user_agent_ordinaire() =>
            Assert.Equal(AnalyticsExclusion.Robot, AnalyticsExclusion.Reason(Human(EdgeMac) with { Automated = true }));

        [Fact]
        public void Sans_Accept_Language_exclu() =>
            Assert.Equal(AnalyticsExclusion.Robot, AnalyticsExclusion.Reason(Human(EdgeMac) with { HasAcceptLanguage = false }));

        [Fact]
        public void Page_sans_ecran_ni_langue_exclue_mais_un_seul_des_deux_suffit()
        {
            Assert.Equal(AnalyticsExclusion.Robot, AnalyticsExclusion.Reason(Human() with { ScreenWidth = null, Language = null }));
            Assert.Equal(AnalyticsExclusion.Robot, AnalyticsExclusion.Reason(Human() with { ScreenWidth = 0, Language = " " }));
            Assert.Null(AnalyticsExclusion.Reason(Human() with { ScreenWidth = null }));
            Assert.Null(AnalyticsExclusion.Reason(Human() with { Language = null }));
            // Un événement ne porte pas toujours ces deux champs : la règle c ne vise que les pages.
            Assert.Null(AnalyticsExclusion.Reason(Human() with { IsPage = false, ScreenWidth = null, Language = null }));
        }

        [Fact]
        public void Equipe_puis_admin_puis_robot()
        {
            Assert.Equal(AnalyticsExclusion.Team, AnalyticsExclusion.Reason(Human() with { StaffDevice = true }));
            Assert.Equal(AnalyticsExclusion.Team, AnalyticsExclusion.Reason(Human() with { StaffUser = true }));
            Assert.Equal(AnalyticsExclusion.Team, AnalyticsExclusion.Reason(Human("curl/8.4.0 (x86_64-pc-linux)") with { StaffDevice = true }));
            Assert.Equal(AnalyticsExclusion.Admin, AnalyticsExclusion.Reason(Human() with { Path = "/admin/frequentation" }));
            Assert.Equal(AnalyticsExclusion.Admin, AnalyticsExclusion.Reason(Human() with { Path = "/admin" }));
            Assert.Equal(AnalyticsExclusion.Admin, AnalyticsExclusion.Reason(Human() with { Path = "/auth/callback" }));
            Assert.Null(AnalyticsExclusion.Reason(Human() with { Path = "/administration-des-ventes" }));
        }

        // ── Collecteur : la page exclue part dans le compteur à part, jamais dans les chiffres ──

        private sealed class Bench
        {
            public readonly List<AnalyticsEvent> Saved = new();
            public readonly AnalyticsCollector Collector;

            public Bench()
            {
                var repo = new Mock<IAnalyticsRepository>();
                repo.Setup(r => r.AddAsync(It.IsAny<AnalyticsEvent>(), It.IsAny<CancellationToken>()))
                    .Callback<AnalyticsEvent, CancellationToken>((e, _) => Saved.Add(e)).Returns(Task.CompletedTask);
                repo.Setup(r => r.GetOrCreateDailySaltAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new byte[32]);
                var services = new ServiceCollection().AddSingleton(repo.Object).BuildServiceProvider();
                var options = Options.Create(new AnalyticsOptions { GeoIpPath = Path.Combine(Path.GetTempPath(), "absent-" + Guid.NewGuid() + ".mmdb") });
                var env = new Mock<IWebHostEnvironment>();
                env.SetupGet(e => e.ContentRootPath).Returns(Path.GetTempPath());
                var geo = new GeoIpService(options, new ConfigurationBuilder().Build(), env.Object, NullLogger<GeoIpService>.Instance);
                Collector = new AnalyticsCollector(repo.Object, new VisitorTracker(services.GetRequiredService<IServiceScopeFactory>()),
                    geo, options, NullLogger<AnalyticsCollector>.Instance);
            }

            public Task<bool> Send(AnalyticsHitRequest hit, string ua, bool acceptLanguage = true, string? role = null)
            {
                var http = new DefaultHttpContext();
                http.Request.Headers.UserAgent = ua;
                if (acceptLanguage) http.Request.Headers.AcceptLanguage = "fr-FR,fr;q=0.9";
                if (role != null) http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, "test"));
                return Collector.RecordAsync(hit, http, CancellationToken.None);
            }
        }

        private static AnalyticsHitRequest Page(string path = "/artworks/le-figuier") =>
            new() { Type = "page", Path = path, Landing = true, ScreenWidth = 390, Language = "fr-FR" };

        [Fact]
        public async Task Visite_humaine_comptee_en_page()
        {
            var b = new Bench();
            Assert.True(await b.Send(Page(), InstagramIphone));
            var e = Assert.Single(b.Saved);
            Assert.Equal(AnalyticsKinds.Page, e.Kind);
            Assert.Equal("le-figuier", e.ArtworkSlug);
            Assert.NotEqual(Guid.Empty, e.SessionId);
        }

        [Theory]
        [InlineData("facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)")]
        [InlineData("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36")]
        public async Task Robot_garde_a_part_et_non_compte(string ua)
        {
            var b = new Bench();
            Assert.False(await b.Send(Page(), ua));
            var e = Assert.Single(b.Saved);
            Assert.Equal(AnalyticsKinds.Excluded, e.Kind);
            Assert.Equal(AnalyticsExclusion.Robot, e.Name);
            Assert.Equal(Guid.Empty, e.SessionId);   // aucune visite ouverte
            Assert.Null(e.ArtworkSlug);              // jamais dans le palmarès des œuvres
            Assert.Null(e.UtmCampaign);
        }

        [Fact]
        public async Task Appareil_equipe_garde_a_part()
        {
            var b = new Bench();
            var hit = Page();
            hit.Staff = true;
            Assert.False(await b.Send(hit, ChromeAndroid));
            Assert.Equal(AnalyticsExclusion.Team, Assert.Single(b.Saved).Name);
        }

        [Fact]
        public async Task Admin_connecte_garde_a_part() =>
            Assert.Equal(AnalyticsExclusion.Team, await OnlyReason(new Bench(), Page(), ChromeAndroid, role: Utils.Roles.Admin));

        [Fact]
        public async Task Page_admin_gardee_a_part() =>
            Assert.Equal(AnalyticsExclusion.Admin, await OnlyReason(new Bench(), Page("/admin/frequentation"), ChromeAndroid));

        [Fact]
        public async Task Navigateur_pilote_et_sans_langue_gardes_a_part()
        {
            var hit = Page();
            hit.Automated = true;
            Assert.Equal(AnalyticsExclusion.Robot, await OnlyReason(new Bench(), hit, EdgeMac));
            Assert.Equal(AnalyticsExclusion.Robot, await OnlyReason(new Bench(), Page(), EdgeMac, acceptLanguage: false));
        }

        [Fact]
        public async Task Evenement_d_un_robot_ignore_sans_rien_ecrire()
        {
            var b = new Bench();
            var hit = new AnalyticsHitRequest { Type = "event", Name = "add_to_cart", Path = "/artworks/le-figuier", Slug = "le-figuier" };
            Assert.False(await b.Send(hit, "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)"));
            Assert.Empty(b.Saved);
        }

        [Fact]
        public async Task Robot_ne_coupe_pas_la_visite_d_un_client()
        {
            var b = new Bench();
            Assert.True(await b.Send(Page("/"), ChromeAndroid));
            Assert.False(await b.Send(Page("/artworks/le-figuier"), "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)"));
            var next = Page("/artworks/le-figuier");
            next.Landing = false;
            Assert.True(await b.Send(next, ChromeAndroid));
            var pages = b.Saved.Where(e => e.Kind == AnalyticsKinds.Page).ToList();
            Assert.Equal(2, pages.Count);
            Assert.Equal(pages[0].SessionId, pages[1].SessionId);
        }

        private static async Task<string?> OnlyReason(Bench b, AnalyticsHitRequest hit, string ua, bool acceptLanguage = true, string? role = null)
        {
            Assert.False(await b.Send(hit, ua, acceptLanguage, role));
            var e = Assert.Single(b.Saved);
            Assert.Equal(AnalyticsKinds.Excluded, e.Kind);
            return e.Name;
        }
    }
}
