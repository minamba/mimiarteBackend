using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mimiarte.Domain.Marketing;
using Mimiarte.Services.Marketing;
using Xunit;

namespace Mimiarte.Api.Tests.Marketing
{
    /// <summary>
    /// API Conversions de Meta (Min's, Telegram 3563, 25/12/2026 : « Oui api conversion ») : hachage, dédoublonnage
    /// (même event_id que le pixel), consentement, Purchase à la confirmation du paiement, envoi jamais bloquant.
    /// </summary>
    public class MetaCapiTests
    {
        private const string Dataset = "1391108556356972";
        private const string Ua = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 Instagram 357.0.0";
        private const string Fbp = "fb.1.1766600000000.1234567890";
        private const string Fbc = "fb.1.1766600000000.IwAR0abcDEF";

        // ---------- Hachage ----------

        [Fact]
        public void Email_normalise_puis_hache_comme_Meta()
        {
            // Vecteur connu : sha256("test@example.com")
            Assert.Equal("973dfe463ec85785f5f95af5ba3906eedb2d931c24e69824a89ea65dba4e813b",
                MetaCapiHashing.Sha256(MetaCapiHashing.NormalizeEmail("  Test@Example.COM ")));
            Assert.Null(MetaCapiHashing.NormalizeEmail("pas-une-adresse"));
            Assert.Null(MetaCapiHashing.Sha256(MetaCapiHashing.NormalizeEmail("   ")));
        }

        [Theory]
        [InlineData("+33 6 12 34 56 78", null, "33612345678")]
        [InlineData("0033 6 12 34 56 78", null, "33612345678")]
        [InlineData("06.12.34.56.78", "FR", "33612345678")]
        [InlineData("0151 2345678", "de", "491512345678")]
        [InlineData("+33 (0)6 12 34 56 78", null, "33612345678")]
        [InlineData("06 12 34 56 78", null, null)]   // national sans pays connu : rien
        [InlineData("06 12 34 56 78", "zz", null)]
        [InlineData("12", "FR", null)]
        public void Telephone_avec_indicatif_et_chiffres_seuls(string phone, string? country, string? expected)
        {
            Assert.Equal(expected, MetaCapiHashing.NormalizePhone(phone, country));
        }

        [Fact]
        public void Nom_ville_code_postal_et_pays_normalises()
        {
            Assert.Equal("jeanpierre", MetaCapiHashing.NormalizeName(" Jean-Pierre "));
            Assert.Equal("75011", MetaCapiHashing.NormalizeZip("75 011"));
            Assert.Equal("fr", MetaCapiHashing.NormalizeCountry("FR"));
            Assert.Null(MetaCapiHashing.NormalizeCountry("France"));
        }

        [Fact]
        public void Charge_utile_hache_les_donnees_client_et_garde_en_clair_ip_navigateur_fbp_fbc()
        {
            var json = MetaCapiPayloadBuilder.Build(PurchaseEvent()).ToJsonString();
            var o = JsonNode.Parse(json)!.AsObject();
            var user = o["user_data"]!.AsObject();

            foreach (var key in new[] { "em", "ph", "fn", "ln", "ct", "zp", "country", "external_id" })
            {
                var h = user[key]!.AsArray().Single()!.GetValue<string>();
                Assert.Matches("^[0-9a-f]{64}$", h);
            }
            Assert.Equal(MetaCapiHashing.Sha256("client@exemple.fr"), user["em"]![0]!.GetValue<string>());
            Assert.Equal(MetaCapiHashing.Sha256("33612345678"), user["ph"]![0]!.GetValue<string>());
            Assert.Equal("2001:db8::7", user["client_ip_address"]!.GetValue<string>());
            Assert.Equal(Ua, user["client_user_agent"]!.GetValue<string>());
            Assert.Equal(Fbp, user["fbp"]!.GetValue<string>());
            Assert.Equal(Fbc, user["fbc"]!.GetValue<string>());

            // Aucune donnée personnelle en clair dans tout le JSON
            foreach (var clear in new[] { "client@exemple.fr", "Client@Exemple.fr", "0612345678", "Camille", "Durand", "Lyon", "69003" })
                Assert.DoesNotContain(clear, json, StringComparison.OrdinalIgnoreCase);

            Assert.Equal("Purchase", o["event_name"]!.GetValue<string>());
            Assert.Equal("website", o["action_source"]!.GetValue<string>());
            Assert.Equal("MA-2026-0042", o["event_id"]!.GetValue<string>());
            Assert.Equal("https://mimiarte.com/commande", o["event_source_url"]!.GetValue<string>());
            var custom = o["custom_data"]!.AsObject();
            Assert.Equal("EUR", custom["currency"]!.GetValue<string>());
            Assert.Equal(213.50m, custom["value"]!.GetValue<decimal>());
            Assert.Equal(new[] { "art-12", "art-7" }, custom["content_ids"]!.AsArray().Select(x => x!.GetValue<string>()));
            Assert.Equal("product", custom["content_type"]!.GetValue<string>());
            Assert.Equal("MA-2026-0042", custom["order_id"]!.GetValue<string>());
        }

        [Fact]
        public void Champs_vides_ou_mal_formes_jamais_envoyes()
        {
            var e = new MetaServerEvent
            {
                EventName = "ViewContent", EventId = "vc-1234567890", EventTime = DateTimeOffset.UtcNow,
                Visitor = new MetaVisitor { MarketingConsent = true, Fbp = "n'importe quoi", Fbc = "" },
                Customer = new MetaCustomer { Email = "", Phone = "  " },
                ContentIds = new[] { "ok-1", "<script>", "" },
            };
            var user = MetaCapiPayloadBuilder.Build(e)["user_data"]!.AsObject();
            Assert.Empty(user);
            var ids = MetaCapiPayloadBuilder.Build(e)["custom_data"]!["content_ids"]!.AsArray();
            Assert.Equal(new[] { "ok-1" }, ids.Select(x => x!.GetValue<string>()));
            Assert.Throws<ArgumentException>(() => MetaCapiPayloadBuilder.Build(e with { EventId = "a b" }));
        }

        [Theory]
        [InlineData("https://mimiarte.com/oeuvres/citronnier?utm_source=fb#x", "https://mimiarte.com/oeuvres/citronnier")]
        [InlineData("https://www.mimiarte.com/oeuvres?jeton=SECRET&commande=MA-1", "https://www.mimiarte.com/oeuvres")]
        [InlineData("https://mimiarte.com/commande/merci?jeton=SECRET", "https://mimiarte.com/")]
        [InlineData("https://mimiarte.com/suivi/AbCdEf0123456789", "https://mimiarte.com/")]
        [InlineData("https://mimiarte.com/en/avis/AbCdEf0123456789", "https://mimiarte.com/")]
        [InlineData("http://mimiarte.com/", null)]
        [InlineData("https://autre-site.example/page", null)]
        [InlineData("pas une url", null)]
        public void Adresse_de_page_sans_jeton_ni_requete(string url, string? expected)
        {
            Assert.Equal(expected, MetaCapiPayloadBuilder.CleanSourceUrl(url, new[] { "mimiarte.com", "www.mimiarte.com" }));
        }

        // ---------- Consentement, dédoublonnage, Purchase ----------

        [Fact]
        public void Sans_consentement_rien_n_est_garde_ni_envoye()
        {
            var kit = new Kit();
            kit.Request(consent: false);
            kit.Tracker.CheckoutStarted("order-42");
            Assert.False(kit.Tracker.PaymentConfirmed(Purchase()));
            Assert.False(kit.Tracker.TrackBrowserEvent(BrowserEvent("ViewContent", consent: false)));
            Assert.Equal(0, kit.QueueCount());
        }

        [Fact]
        public void Consentement_puis_paiement_confirme_donne_un_seul_Purchase_avec_l_event_id_du_pixel()
        {
            var kit = new Kit();
            kit.Request(consent: true);
            kit.Tracker.CheckoutStarted("order-42");
            kit.Http.HttpContext = null; // le webhook Stripe arrive plus tard, sans le navigateur

            Assert.True(kit.Tracker.PaymentConfirmed(Purchase()));
            Assert.False(kit.Tracker.PaymentConfirmed(Purchase())); // webhook rejoué : rien de plus
            Assert.False(kit.Tracker.PaymentConfirmed(Purchase() with { EventId = "MA-2026-0042" })); // rapprochement au suivi

            var events = kit.Drain();
            var p = Assert.Single(events);
            Assert.Equal("Purchase", p.EventName);
            Assert.Equal("MA-2026-0042", p.EventId); // = eventID du pixel sur la page de confirmation
            Assert.Equal(213.50m, p.Value);
            Assert.Equal("EUR", p.Currency);
            Assert.Equal("MA-2026-0042", p.OrderId);
            Assert.Equal(new[] { "art-12", "art-7" }, p.ContentIds);
            Assert.Equal("2001:db8::7", p.Visitor.ClientIp);
            Assert.Equal(Fbp, p.Visitor.Fbp);
            Assert.Equal(Fbc, p.Visitor.Fbc);
            Assert.Equal(Ua, p.Visitor.UserAgent);
            Assert.Equal("https://mimiarte.com/commande", p.Visitor.SourceUrl);
        }

        [Fact]
        public void Paiement_de_test_ou_api_coupee_ou_sans_jeton_rien_ne_part()
        {
            var kit = new Kit();
            kit.Request(consent: true);
            kit.Tracker.CheckoutStarted("order-42");
            Assert.False(kit.Tracker.PaymentConfirmed(Purchase() with { IsTestPayment = true }));

            var off = new Kit(enabled: false);
            off.Request(consent: true);
            off.Tracker.CheckoutStarted("order-42");
            Assert.False(off.Tracker.PaymentConfirmed(Purchase()));
            Assert.False(off.Tracker.IsActive);

            var noToken = new Kit(token: null);
            Assert.False(noToken.Tracker.IsActive);
            Assert.Equal(0, kit.QueueCount() + off.QueueCount() + noToken.QueueCount());
        }

        [Fact]
        public void Commande_sans_contexte_connu_redemarrage_ou_autre_navigateur_pas_de_Purchase()
        {
            var kit = new Kit();
            Assert.False(kit.Tracker.PaymentConfirmed(Purchase()));
            Assert.Equal(0, kit.QueueCount());
        }

        [Fact]
        public void Evenements_du_navigateur_doubles_seulement_avec_consentement_hors_robots_et_jamais_Purchase()
        {
            var kit = new Kit();
            Assert.True(kit.Tracker.TrackBrowserEvent(BrowserEvent("AddToCart", consent: true)));
            Assert.True(kit.Tracker.TrackBrowserEvent(BrowserEvent("InitiateCheckout", consent: true)));
            Assert.False(kit.Tracker.TrackBrowserEvent(BrowserEvent("Purchase", consent: true)));
            Assert.False(kit.Tracker.TrackBrowserEvent(BrowserEvent("ViewContent", consent: true) with
            {
                Visitor = new MetaVisitor { MarketingConsent = true, UserAgent = "facebookexternalhit/1.1" },
            }));
            var drained = kit.Drain();
            Assert.Equal(new[] { "AddToCart", "InitiateCheckout" }, drained.Select(e => e.EventName));
            Assert.Equal("ev-0123456789abcdef", drained[0].EventId); // l'event_id du front est gardé tel quel
        }

        [Fact]
        public void Lecture_du_visiteur_en_tetes_cookies_et_robot()
        {
            var http = Kit.Context(consent: true);
            var r = MetaVisitorReader.Read(http, new[] { "mimiarte.com" });
            Assert.True(r.MarketingConsent);
            Assert.False(r.IsRobot);
            Assert.Equal("2001:db8::7", r.Visitor.ClientIp);

            var refused = MetaVisitorReader.Read(Kit.Context(consent: false), new[] { "mimiarte.com" });
            Assert.Null(refused.Visitor.ClientIp);
            Assert.Null(refused.Visitor.Fbp);
            Assert.Null(refused.Visitor.UserAgent);

            var bot = Kit.Context(consent: true);
            bot.Request.Headers.UserAgent = "Mozilla/5.0 (compatible; facebookexternalhit/1.1)";
            Assert.True(MetaVisitorReader.Read(bot, new[] { "mimiarte.com" }).IsRobot);
        }

        [Fact]
        public void Donnees_client_jamais_envoyees_sans_l_accord_de_Min_s()
        {
            var kit = new Kit();
            kit.Request(consent: true);
            kit.Tracker.CheckoutStarted("order-42");
            Assert.True(kit.Tracker.PaymentConfirmed(Purchase()));
            var p = Assert.Single(kit.Drain());
            Assert.Null(p.Customer);
            var user = MetaCapiPayloadBuilder.Build(p)["user_data"]!.AsObject();
            foreach (var key in new[] { "em", "ph", "fn", "ln", "ct", "zp", "country", "external_id" }) Assert.False(user.ContainsKey(key));

            var oui = new Kit(customerData: true);
            oui.Request(consent: true);
            oui.Tracker.CheckoutStarted("order-42");
            Assert.True(oui.Tracker.PaymentConfirmed(Purchase()));
            Assert.Equal("user-123", Assert.Single(oui.Drain()).Customer!.ExternalId);
        }

        [Fact]
        public void API_coupee_au_paiement_aucun_contexte_garde()
        {
            var kit = new Kit();
            kit.O.Enabled = false;
            kit.Request(consent: true);
            kit.Tracker.CheckoutStarted("order-42");
            kit.O.Enabled = true;
            Assert.False(kit.Tracker.PaymentConfirmed(Purchase()));
        }

        [Fact]
        public void IP_des_en_tetes_crue_seulement_depuis_le_reseau_local()
        {
            var local = Kit.Context(consent: true);
            Assert.Equal("2001:db8::7", MetaVisitorReader.ClientIp(local));
            local.Request.Headers["X-Real-IP"] = "2001:db8::9";
            Assert.Equal("2001:db8::9", MetaVisitorReader.ClientIp(local));

            var direct = Kit.Context(consent: true);
            direct.Connection.RemoteIpAddress = IPAddress.Parse("2001:db8::5"); // connexion directe, pas Traefik
            Assert.Equal("2001:db8::5", MetaVisitorReader.ClientIp(direct));
            Assert.True(MetaVisitorReader.IsLocal(IPAddress.Parse("::1")));
            Assert.False(MetaVisitorReader.IsLocal(IPAddress.Parse("2001:db8::5")));
        }

        // ---------- Envoi : jamais bloquant, erreurs sans données personnelles ----------

        [Fact]
        public async Task Envoi_HTTP_jeton_dans_le_corps_et_code_de_test()
        {
            var handler = new FakeHandler(HttpStatusCode.OK, "{\"events_received\":1,\"fbtrace_id\":\"x\"}");
            var transport = Transport(handler, testCode: "TEST123");
            var r = await transport.SendAsync(new[] { MetaCapiPayloadBuilder.Build(PurchaseEvent()) }, CancellationToken.None);

            Assert.True(r.Ok);
            Assert.Equal(1, r.EventsReceived);
            Assert.Equal($"https://graph.facebook.com/v27.0/{Dataset}/events", handler.LastUri!.ToString());
            Assert.DoesNotContain("access_token", handler.LastUri!.ToString());
            var body = JsonNode.Parse(handler.LastBody!)!.AsObject();
            Assert.Equal("jeton-test-01", body["access_token"]!.GetValue<string>());
            Assert.Equal("TEST123", body["test_event_code"]!.GetValue<string>());
            Assert.Equal("MA-2026-0042", body["data"]![0]!["event_id"]!.GetValue<string>());
        }

        [Fact]
        public void Erreur_de_Meta_lue_en_detail_et_jeton_masque()
        {
            var r = HttpMetaCapiTransport.Parse(400,
                "{\"error\":{\"message\":\"Invalid OAuth access token EAAB1234567890abcdef jeton-test-01\",\"type\":\"OAuthException\",\"code\":190,\"error_subcode\":463}}",
                "jeton-test-01");
            Assert.False(r.Ok);
            Assert.False(r.Transient);
            Assert.Equal(190, r.ErrorCode);
            Assert.Equal(463, r.ErrorSubcode);
            Assert.DoesNotContain("EAAB1234567890abcdef", r.Message);
            Assert.DoesNotContain("jeton-test-01", r.Message);
            Assert.True(HttpMetaCapiTransport.Parse(503, "<html>", null).Transient);
        }

        [Fact]
        public async Task Panne_reessayee_une_fois_puis_pause_apres_deux_echecs_identiques_et_journal_sans_donnees_personnelles()
        {
            var transport = new FakeTransport(new MetaCapiResult(false, 500, 2, null, "Service temporarily unavailable", null));
            var log = new ListLogger<MetaCapiSender>();
            var now = DateTimeOffset.Parse("2026-12-25T20:00:00Z");
            var delays = new List<TimeSpan>();
            var sender = MetaCapiSender.ForTests(new MetaCapiQueue(Options.Create(new MetaCapiOptions())), transport, log,
                (d, _) => { delays.Add(d); return Task.CompletedTask; }, () => now);

            await sender.SendBatchAsync(new[] { PurchaseEvent() }, CancellationToken.None);
            Assert.Equal(2, transport.Calls); // 1 essai + 1 nouvel essai, pas plus
            Assert.Equal(new[] { MetaCapiSender.RetryDelay }, delays);
            Assert.True(sender.IsPaused);

            await sender.SendBatchAsync(new[] { PurchaseEvent() }, CancellationToken.None);
            Assert.Equal(2, transport.Calls); // en pause : aucun appel

            now = now.AddMinutes(11);
            Assert.False(sender.IsPaused);

            var all = string.Join("\n", log.Lines);
            Assert.Contains("Service temporarily unavailable", all); // message exact de Meta
            Assert.Contains("MA-2026-0042", all);
            foreach (var pii in new[] { "client@exemple.fr", "2001:db8::7", "0612345678", Fbp, Ua, "Camille" })
                Assert.DoesNotContain(pii, all);
        }

        [Fact]
        public async Task Demande_refusee_4xx_jamais_reessayee()
        {
            var transport = new FakeTransport(new MetaCapiResult(false, 400, 100, 33, "Object does not exist", null));
            var sender = MetaCapiSender.ForTests(new MetaCapiQueue(Options.Create(new MetaCapiOptions())), transport,
                NullLogger<MetaCapiSender>.Instance, (_, _) => Task.CompletedTask, () => DateTimeOffset.UtcNow);
            await sender.SendBatchAsync(new[] { PurchaseEvent() }, CancellationToken.None);
            Assert.Equal(1, transport.Calls);
            Assert.False(sender.IsPaused);
            await sender.SendBatchAsync(new[] { PurchaseEvent() }, CancellationToken.None);
            Assert.True(sender.IsPaused); // deuxième échec identique d'affilée : on arrête et on cherche la cause
        }

        [Fact]
        public async Task Le_service_d_envoi_ne_bloque_jamais_l_appelant()
        {
            var transport = new FakeTransport(new MetaCapiResult(true, 200, null, null, null, 1)) { Hang = true };
            var queue = new MetaCapiQueue(Options.Create(new MetaCapiOptions { QueueCapacity = 10 }));
            var sender = MetaCapiSender.ForTests(queue, transport, NullLogger<MetaCapiSender>.Instance,
                (_, _) => Task.CompletedTask, () => DateTimeOffset.UtcNow);
            using var cts = new CancellationTokenSource();
            await sender.StartAsync(cts.Token);

            var started = DateTime.UtcNow;
            for (var i = 0; i < 100; i++) Assert.True(queue.TryEnqueue(PurchaseEvent())); // Meta ne répond pas : la file reste instantanée
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(1));

            cts.Cancel();
            await sender.StopAsync(CancellationToken.None);
        }

        [Fact]
        public void Jeton_lu_dans_un_fichier_et_relu_quand_il_change()
        {
            var path = Path.Combine(Path.GetTempPath(), $"capi-jeton-{Guid.NewGuid():N}");
            try
            {
                File.WriteAllText(path, "premier-jeton\n");
                var o = new MetaCapiOptions { AccessTokenFile = path };
                var p = new MetaCapiTokenProvider(new StaticMonitor<MetaCapiOptions>(o));
                Assert.Equal("premier-jeton", p.Current());
                File.WriteAllText(path, "second-jeton");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
                Assert.Equal("second-jeton", p.Current());
                File.Delete(path);
                Assert.Null(new MetaCapiTokenProvider(new StaticMonitor<MetaCapiOptions>(o)).Current());
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void Plafond_d_appels_par_minute()
        {
            var t = DateTimeOffset.Parse("2026-12-25T20:00:10Z");
            var key = $"test-{Guid.NewGuid():N}";
            Assert.True(Mimiarte.Controllers.MetaEventsController.WithinRate(key, 2, t));
            Assert.True(Mimiarte.Controllers.MetaEventsController.WithinRate(key, 2, t));
            Assert.False(Mimiarte.Controllers.MetaEventsController.WithinRate(key, 2, t));
            Assert.True(Mimiarte.Controllers.MetaEventsController.WithinRate(key, 2, t.AddMinutes(1)));
        }

        // ---------- Contrôleur POST /api/meta/events (entrée réelle) ----------

        private static (Mimiarte.Controllers.MetaEventsController C, Kit K) Controller(bool consent, string? ua = null)
        {
            var kit = new Kit();
            var http = Kit.Context(consent);
            http.Request.Headers["X-Forwarded-For"] = $"2001:db8::{Guid.NewGuid().ToString("N").Substring(0, 4)}";
            if (ua != null) http.Request.Headers.UserAgent = ua;
            var c = new Mimiarte.Controllers.MetaEventsController(kit.Tracker,
                new StaticMonitor<MetaCapiOptions>(new MetaCapiOptions { Enabled = true, DatasetId = Dataset, AccessToken = "jeton-test-01" }))
            {
                ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = http },
            };
            return (c, kit);
        }

        private static Mimiarte.Controllers.MetaBrowserEventRequest Body(string name) => new()
        {
            EventName = name, EventId = "ev-0123456789abcdef", ContentIds = new[] { "art-12" }, Value = 109m, Currency = "EUR", NumItems = 1,
        };

        [Fact]
        public void Controleur_consentement_donne_202_et_un_evenement()
        {
            var (c, k) = Controller(consent: true);
            Assert.IsType<Microsoft.AspNetCore.Mvc.AcceptedResult>(c.Post(Body("AddToCart")));
            var e = Assert.Single(k.Drain());
            Assert.Equal("AddToCart", e.EventName);
            Assert.Equal("ev-0123456789abcdef", e.EventId);
            Assert.Equal("https://mimiarte.com/commande", e.Visitor.SourceUrl);
        }

        [Fact]
        public void Controleur_sans_consentement_ou_robot_202_et_rien()
        {
            var (c, k) = Controller(consent: false);
            Assert.IsType<Microsoft.AspNetCore.Mvc.AcceptedResult>(c.Post(Body("ViewContent")));
            var (c2, k2) = Controller(consent: true, ua: "facebookexternalhit/1.1");
            Assert.IsType<Microsoft.AspNetCore.Mvc.AcceptedResult>(c2.Post(Body("ViewContent")));
            Assert.Empty(k.Drain());
            Assert.Empty(k2.Drain());
        }

        [Fact]
        public void Controleur_Purchase_et_corps_mal_forme_refuses()
        {
            var (c, k) = Controller(consent: true);
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestResult>(c.Post(Body("Purchase")));
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestResult>(c.Post(null));
            var b = Body("ViewContent"); b.EventId = "a b";
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestResult>(c.Post(b));
            var v = Body("ViewContent"); v.Value = -1;
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestResult>(c.Post(v));
            var u = Body("ViewContent"); u.Currency = "USD";
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestResult>(c.Post(u));
            Assert.Empty(k.Drain());
        }

        // ---------- Outils ----------

        private static MetaPurchase Purchase() => new()
        {
            OrderKey = "order-42",
            EventId = "MA-2026-0042",
            OrderId = "MA-2026-0042",
            Value = 213.50m,
            Currency = "eur",
            ContentIds = new[] { "art-12", "art-7" },
            NumItems = 2,
            PaidAt = DateTimeOffset.Parse("2026-12-25T19:58:00Z"),
            Customer = Customer(),
        };

        private static MetaCustomer Customer() => new()
        {
            Email = " Client@Exemple.fr ", Phone = "06 12 34 56 78", FirstName = "Camille", LastName = "Durand",
            City = "Lyon", Zip = "69003", CountryIso2 = "FR", ExternalId = "user-123",
        };

        private static MetaServerEvent PurchaseEvent() => new()
        {
            EventName = "Purchase", EventId = "MA-2026-0042", EventTime = DateTimeOffset.Parse("2026-12-25T19:58:00Z"),
            Visitor = new MetaVisitor
            {
                MarketingConsent = true, ClientIp = "2001:db8::7", UserAgent = Ua, Fbp = Fbp, Fbc = Fbc,
                SourceUrl = "https://mimiarte.com/commande",
            },
            Customer = Customer(), Value = 213.50m, ContentIds = new[] { "art-12", "art-7" }, NumItems = 2, OrderId = "MA-2026-0042",
        };

        private static MetaServerEvent BrowserEvent(string name, bool consent) => new()
        {
            EventName = name, EventId = "ev-0123456789abcdef", EventTime = DateTimeOffset.UtcNow,
            Visitor = new MetaVisitor { MarketingConsent = consent, UserAgent = Ua, ClientIp = "2001:db8::7" },
            ContentIds = new[] { "art-12" }, Value = 109m,
        };

        private static HttpMetaCapiTransport Transport(FakeHandler handler, string? testCode)
        {
            var o = new MetaCapiOptions { Enabled = true, DatasetId = Dataset, AccessToken = "jeton-test-01", TestEventCode = testCode };
            var monitor = new StaticMonitor<MetaCapiOptions>(o);
            return new HttpMetaCapiTransport(new FakeFactory(handler), monitor, new MetaCapiTokenProvider(monitor));
        }

        private sealed class Kit
        {
            public readonly HttpContextAccessor Http = new();
            public readonly MetaCapiQueue Queue;
            public readonly MetaCapiTracker Tracker;

            public readonly MetaCapiOptions O;

            public Kit(bool enabled = true, string? token = "jeton-test-01", bool customerData = false)
            {
                var o = O = new MetaCapiOptions { Enabled = enabled, DatasetId = Dataset, AccessToken = token, SendCustomerData = customerData };
                var monitor = new StaticMonitor<MetaCapiOptions>(o);
                Queue = new MetaCapiQueue(Options.Create(o));
                Tracker = new MetaCapiTracker(monitor, new MetaCapiTokenProvider(monitor), Queue,
                    new MemoryCache(new MemoryCacheOptions()), Http, NullLogger<MetaCapiTracker>.Instance);
            }

            public void Request(bool consent) => Http.HttpContext = Context(consent);

            public static DefaultHttpContext Context(bool consent)
            {
                var http = new DefaultHttpContext();
                if (consent) http.Request.Headers[MetaVisitorReader.ConsentHeader] = "1";
                http.Request.Headers.UserAgent = Ua;
                http.Request.Headers["X-Forwarded-For"] = "2001:db8::7";
                http.Request.Headers[MetaVisitorReader.SourceUrlHeader] = "https://mimiarte.com/commande?jeton=abc";
                http.Request.Headers.Cookie = $"_fbp={Fbp}; _fbc={Fbc}";
                http.Connection.RemoteIpAddress = IPAddress.Parse("fd00::2"); // Traefik, réseau local
                return http;
            }

            public List<MetaServerEvent> Drain()
            {
                var list = new List<MetaServerEvent>();
                while (Queue.Reader.TryRead(out var e)) list.Add(e);
                return list;
            }

            public int QueueCount() => Drain().Count;
        }

        private sealed class StaticMonitor<T> : IOptionsMonitor<T>
        {
            public StaticMonitor(T value) => CurrentValue = value;
            public T CurrentValue { get; }
            public T Get(string? name) => CurrentValue;
            public IDisposable? OnChange(Action<T, string?> listener) => null;
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly HttpStatusCode _status;
            private readonly string _body;
            public Uri? LastUri;
            public string? LastBody;
            public FakeHandler(HttpStatusCode status, string body) { _status = status; _body = body; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                LastUri = request.RequestUri;
                LastBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
                return new HttpResponseMessage(_status) { Content = new StringContent(_body) };
            }
        }

        private sealed class FakeFactory : IHttpClientFactory
        {
            private readonly HttpMessageHandler _handler;
            public FakeFactory(HttpMessageHandler handler) => _handler = handler;
            public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
        }

        private sealed class FakeTransport : IMetaCapiTransport
        {
            private readonly MetaCapiResult _result;
            public int Calls;
            public bool Hang;
            public FakeTransport(MetaCapiResult result) => _result = result;

            public async Task<MetaCapiResult> SendAsync(IReadOnlyList<JsonObject> events, CancellationToken ct)
            {
                Interlocked.Increment(ref Calls);
                if (Hang) await Task.Delay(Timeout.Infinite, ct);
                return _result;
            }
        }

        private sealed class ListLogger<T> : ILogger<T>
        {
            public readonly List<string> Lines = new();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => Lines.Add(formatter(state, exception));
        }
    }
}
