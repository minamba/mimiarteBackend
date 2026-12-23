using System.Text.Json;
using Mimiarte.Api.Tests.Exhibitions;
using Mimiarte.Dal.Repositories;
using Mimiarte.Domain.Analytics;

namespace Mimiarte.Api.Tests.Analytics
{
    /// <summary>
    /// Remarque d'Omar (23/12/2026) : preuve, sur le VRAI dépôt et une VRAIE base PostgreSQL jetable (toutes les migrations),
    /// que les lignes « exclu » (robots, équipe, administration) n'entrent dans AUCUN chiffre de GetReportAsync :
    /// visiteurs, pages, sources, pays, appareils, campagnes, œuvres, expositions, entonnoir, heures, dernières visites.
    /// Même rapport avant et après l'ajout de lignes exclues ; seul le compteur à part « Excluded » change.
    /// Ignoré sans MIMIARTE_TEST_PG (voir <see cref="PostgresFactAttribute"/>) ; jamais la base du site.
    /// </summary>
    public class AnalyticsReportExcludedDatabaseTests : IClassFixture<DisposableDatabase>
    {
        private readonly DisposableDatabase _db;

        public AnalyticsReportExcludedDatabaseTests(DisposableDatabase db) => _db = db;

        // Période à part (aucun autre test n'écrit ces jours-là).
        private static readonly DateOnly From = new(2031, 3, 10);
        private static readonly DateOnly To = new(2031, 3, 12);
        private static readonly Guid S1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly Guid S2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
        private static readonly Guid S3 = Guid.Parse("33333333-3333-3333-3333-333333333333");

        private static DateTime At(DateOnly day, int hour, int minute = 0) =>
            DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(hour, minute)), DateTimeKind.Utc);

        private static AnalyticsEvent Page(DateOnly day, int hour, string path, string visitor, Guid session,
            string channel = TrafficChannels.Direct, string? artwork = null, string? exhibition = null, string? referrer = null,
            string? campaign = null, string country = "FR", string device = "mobile") => new()
        {
            OccurredAt = At(day, hour), Day = day, Kind = AnalyticsKinds.Page, Path = path, ArtworkSlug = artwork,
            ExhibitionSlug = exhibition, Channel = channel, ReferrerDomain = referrer, UtmSource = campaign == null ? null : "meta",
            UtmMedium = campaign == null ? null : "paid", UtmCampaign = campaign, Country = country, Device = device, Language = "fr",
            VisitorHash = visitor, SessionId = session,
        };

        private static AnalyticsEvent Event(DateOnly day, int hour, string name, string visitor, Guid session, decimal? value = null) => new()
        {
            OccurredAt = At(day, hour, 5), Day = day, Kind = AnalyticsKinds.Event, Name = name, Path = "/artworks/le-figuier",
            ArtworkSlug = "le-figuier", Channel = TrafficChannels.Instagram, Country = "FR", Device = "mobile", Language = "fr",
            VisitorHash = visitor, SessionId = session, Value = value,
        };

        /// <summary>Ligne exclue telle que l'écrit AnalyticsCollector (raison dans Name, aucune visite, ni œuvre ni utm).</summary>
        private static AnalyticsEvent Excluded(DateOnly day, int hour, string reason, string path, string visitor, string country = "US",
            string device = "ordinateur") => new()
        {
            OccurredAt = At(day, hour, 30), Day = day, Kind = AnalyticsKinds.Excluded, Name = reason, Path = path,
            Channel = TrafficChannels.Direct, Country = country, Device = device, Language = null, VisitorHash = visitor, SessionId = Guid.Empty,
        };

        /// <summary>
        /// Ligne exclue « piège », plus remplie que ce qu'écrit le collecteur (œuvre, exposition, source, campagne, visite d'un
        /// client, nom d'événement de l'entonnoir, montant) : le rapport ne doit pas la voir non plus.
        /// </summary>
        private static AnalyticsEvent ExcludedTrap(DateOnly day, int hour, string name, Guid session, decimal? value = null) => new()
        {
            OccurredAt = At(day, hour, 40), Day = day, Kind = AnalyticsKinds.Excluded, Name = name, Path = "/artworks/le-figuier",
            ArtworkSlug = "le-figuier", ExhibitionSlug = "alluvions", Channel = TrafficChannels.Facebook, ReferrerDomain = "l.facebook.com",
            UtmSource = "meta", UtmMedium = "paid", UtmCampaign = "noel", Country = "FR", Device = "mobile", Language = "fr",
            VisitorHash = "v-client-1", SessionId = session, Value = value,
        };

        private static IEnumerable<AnalyticsEvent> CustomerTraffic()
        {
            var d1 = From; var d2 = From.AddDays(1); var d3 = To;
            // Visite 1 : pub Instagram → fiche œuvre → panier → paiement → achat.
            yield return Page(d1, 9, "/artworks/le-figuier", "v-client-1", S1, TrafficChannels.Instagram, artwork: "le-figuier", campaign: "noel");
            yield return Event(d1, 9, AnalyticsEventNames.ArtworkView, "v-client-1", S1);
            yield return Page(d1, 9, "/cart", "v-client-1", S1, TrafficChannels.Instagram);
            yield return Event(d1, 9, AnalyticsEventNames.AddToCart, "v-client-1", S1);
            yield return Event(d1, 9, AnalyticsEventNames.BeginCheckout, "v-client-1", S1);
            yield return Event(d1, 9, AnalyticsEventNames.Purchase, "v-client-1", S1, 139m);
            // Visite 2 : Google → accueil → exposition (rebond impossible : 2 pages).
            yield return Page(d2, 14, "/", "v-client-2", S2, TrafficChannels.Google, referrer: "www.google.com", country: "BE", device: "ordinateur");
            yield return Page(d2, 14, "/collections/alluvions", "v-client-2", S2, TrafficChannels.Google, exhibition: "alluvions", referrer: "www.google.com", country: "BE", device: "ordinateur");
            // Visite 3 : accès direct, une seule page (rebond).
            yield return Page(d3, 20, "/artworks/confluence", "v-client-3", S3, artwork: "confluence", device: "tablette");
        }

        private static IEnumerable<AnalyticsEvent> ExcludedRows()
        {
            var d1 = From; var d2 = From.AddDays(1); var d3 = To;
            // Telles qu'écrites par le collecteur : robots (aperçus Meta, Googlebot…), équipe, administration.
            yield return Excluded(d1, 3, AnalyticsExclusion.Robot, "/artworks/le-figuier", "v-robot-1");
            yield return Excluded(d1, 3, AnalyticsExclusion.Robot, "/", "v-robot-1");
            yield return Excluded(d2, 4, AnalyticsExclusion.Robot, "/collections/alluvions", "v-robot-2");
            yield return Excluded(d2, 10, AnalyticsExclusion.Team, "/artworks/confluence", "v-equipe", "FR", "mobile");
            yield return Excluded(d3, 11, AnalyticsExclusion.Admin, "/admin/analytics", "v-equipe", "FR", "ordinateur");
            // Même empreinte qu'un client (même jour) : ne doit ni grossir ni réduire ses chiffres.
            yield return Excluded(d1, 9, AnalyticsExclusion.Robot, "/cart", "v-client-1");
            // Pièges (plus remplis que le collecteur ne le fait jamais) : ni l'entonnoir, ni les sources, ni les œuvres.
            yield return ExcludedTrap(d1, 9, AnalyticsEventNames.ArtworkView, S2);
            yield return ExcludedTrap(d1, 9, AnalyticsEventNames.AddToCart, S2);
            yield return ExcludedTrap(d1, 9, AnalyticsEventNames.BeginCheckout, S3);
            yield return ExcludedTrap(d1, 9, AnalyticsEventNames.Purchase, S3, 999m);
            yield return ExcludedTrap(d2, 22, AnalyticsExclusion.Robot, Guid.NewGuid());
        }

        /// <summary>Le rapport sans le compteur à part, en JSON : toute différence de chiffre se voit.</summary>
        private static string Figures(AnalyticsReport r)
        {
            var excluded = r.Excluded;
            r.Excluded = new AnalyticsExcluded();
            var json = JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true });
            r.Excluded = excluded;
            return json;
        }

        [PostgresFact]
        public async Task Rapport_identique_avec_et_sans_lignes_exclues_seul_le_compteur_a_part_change()
        {
            await using (var ctx = _db.NewContext())
            {
                var repo = new AnalyticsRepository(ctx);
                foreach (var e in CustomerTraffic()) await repo.AddAsync(e);
            }

            AnalyticsReport before;
            await using (var ctx = _db.NewContext()) before = await new AnalyticsRepository(ctx).GetReportAsync(From, To);

            // Le rapport de référence compte bien le trafic client (sinon « identique » ne prouverait rien).
            Assert.Equal(3, before.Totals.Visitors);
            Assert.Equal(5, before.Totals.Pageviews);
            Assert.Equal(3, before.Totals.Visits);
            Assert.Equal(1, before.Totals.Bounces);
            Assert.Equal(1, before.Funnel.Purchases);
            Assert.Equal(139m, before.Funnel.Revenue);
            Assert.Equal(2, before.Funnel.ArtworkViews);
            Assert.Equal(0, before.Excluded.Pageviews);

            var excludedRows = ExcludedRows().ToList();
            await using (var ctx = _db.NewContext())
            {
                var repo = new AnalyticsRepository(ctx);
                foreach (var e in excludedRows) await repo.AddAsync(e);
            }

            AnalyticsReport after;
            await using (var ctx = _db.NewContext()) after = await new AnalyticsRepository(ctx).GetReportAsync(From, To);

            // Chiffres un par un (message lisible en cas d'échec)…
            Assert.Equal(before.Totals.Visitors, after.Totals.Visitors);
            Assert.Equal(before.Totals.Pageviews, after.Totals.Pageviews);
            Assert.Equal(before.Totals.Visits, after.Totals.Visits);
            Assert.Equal(before.Totals.Bounces, after.Totals.Bounces);
            Assert.Equal(JsonSerializer.Serialize(before.Pages), JsonSerializer.Serialize(after.Pages));
            Assert.Equal(JsonSerializer.Serialize(before.Channels), JsonSerializer.Serialize(after.Channels));
            Assert.Equal(JsonSerializer.Serialize(before.Referrers), JsonSerializer.Serialize(after.Referrers));
            Assert.Equal(JsonSerializer.Serialize(before.Campaigns), JsonSerializer.Serialize(after.Campaigns));
            Assert.Equal(JsonSerializer.Serialize(before.Funnel), JsonSerializer.Serialize(after.Funnel));
            // … puis tout le rapport d'un coup (jours, pays, appareils, œuvres, expositions, heures, dernières visites).
            Assert.Equal(Figures(before), Figures(after));

            // Le compteur à part, lui, voit toutes les lignes exclues.
            Assert.Equal(excludedRows.Count, after.Excluded.Pageviews);
            var byReason = after.Excluded.Reasons.ToDictionary(r => r.Reason, r => r.Pageviews);
            Assert.Equal(3 + 1 + 1, byReason[AnalyticsExclusion.Robot]);   // 3 robots, 1 à l'empreinte d'un client, 1 piège « robot »
            Assert.Equal(1, byReason[AnalyticsExclusion.Team]);
            Assert.Equal(1, byReason[AnalyticsExclusion.Admin]);
            // GetTotalsAsync (même filtre que le rapport) reste celui d'avant.
            await using (var ctx = _db.NewContext())
            {
                var totals = await new AnalyticsRepository(ctx).GetTotalsAsync(From, To);
                Assert.Equal(JsonSerializer.Serialize(before.Totals), JsonSerializer.Serialize(totals));
            }
        }
    }
}
