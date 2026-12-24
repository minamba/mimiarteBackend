using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Mimiarte.Api.Tests.Exhibitions;
using Mimiarte.Dal.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Tests.Social
{
    /// <summary>
    /// Image du planning sur une VRAIE base PostgreSQL JETABLE : ignoré sans MIMIARTE_TEST_PG ; base neuve,
    /// toutes les migrations (AddSocialPlanningMirror comprise), puis DROP.
    /// </summary>
    public class PlanningMirrorDatabaseTests : IClassFixture<DisposableDatabase>
    {
        private readonly DisposableDatabase _db;
        public PlanningMirrorDatabaseTests(DisposableDatabase db) => _db = db;

        private static PlanningMirrorRecord Record(char sha, string id, DateTime at) => new(new string(sha, 64),
            new DateTime(2026, 12, 24, 17, 0, 0, DateTimeKind.Utc), at, new List<PlanningMirrorItem>
            {
                new(id, "2026-12-27T11:00", "Carousel", "Légende é", "ABL-004", new List<PlanningMirrorChannel>
                {
                    new("instagram", "Publie", null, "179", "https://www.instagram.com/p/x/", new PlanningMirrorStory("Publie")),
                    new("facebook", "Echec", "code 100", Story: new PlanningMirrorStory("Echec", "non envoyée")),
                }),
            });

        private async Task<bool> SaveAsync(PlanningMirrorRecord r)
        {
            await using var db = _db.NewContext();
            return await new PlanningMirrorRepository(db).SaveIfChangedAsync(r, CancellationToken.None);
        }

        private async Task<PlanningMirrorRecord?> ReadAsync()
        {
            await using var db = _db.NewContext();
            return await new PlanningMirrorRepository(db).GetAsync(CancellationToken.None);
        }

        private async Task ClearAsync()
        {
            await using var db = _db.NewContext();
            await db.SocialPlanningMirror.ExecuteDeleteAsync();
        }

        [PostgresFact]
        public async Task Meme_empreinte_une_seule_ecriture_puis_empreinte_differente_remplace_l_image()
        {
            await ClearAsync();
            Assert.Null(await ReadAsync());
            var t = new DateTime(2026, 12, 24, 17, 42, 0, DateTimeKind.Utc);
            Assert.True(await SaveAsync(Record('a', "p1", t)));
            Assert.False(await SaveAsync(Record('a', "autre", t.AddMinutes(1))));   // même empreinte : rien écrit
            var kept = (await ReadAsync())!;
            Assert.Equal(t, kept.ReceivedAtUtc);
            Assert.Equal(JsonSerializer.Serialize(Record('a', "p1", t).Items), JsonSerializer.Serialize(kept.Items));

            Assert.True(await SaveAsync(Record('b', "p2", t.AddMinutes(2))));
            var replaced = (await ReadAsync())!;
            Assert.Equal(new string('b', 64), replaced.SourceSha256);
            Assert.Equal("p2", Assert.Single(replaced.Items).Id);
            Assert.Equal(t.AddMinutes(2), replaced.ReceivedAtUtc);
            await using var db = _db.NewContext();
            Assert.Equal(1, await db.SocialPlanningMirror.CountAsync());
            Assert.Equal(0, await db.SocialPosts.CountAsync());   // aucune fiche créée
        }

        [PostgresFact]
        public async Task Premiers_envois_simultanes_une_seule_ligne_et_aucune_erreur()
        {
            await ClearAsync();
            var t = DateTime.UtcNow;
            var r = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SaveAsync(Record('c', "p1", t))));
            Assert.Equal(1, r.Count(x => x));
            await using var db = _db.NewContext();
            Assert.Equal(1, await db.SocialPlanningMirror.CountAsync());
        }

        [PostgresFact]
        public async Task Migration_down_retire_la_seule_table_neuve_puis_up_la_recree()
        {
            await using var db = _db.NewContext();
            var all = db.Database.GetMigrations().ToList();
            var mine = all.Single(m => m.EndsWith("_AddSocialPlanningMirror"));
            var before = all[all.IndexOf(mine) - 1];
            async Task<List<string>> Tables() => await db.Database.SqlQueryRaw<string>(
                "SELECT table_name::text AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'").ToListAsync();
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(mine);   // état juste après CETTE migration : d'autres peuvent la suivre
            var up = await Tables();
            await migrator.MigrateAsync(before);
            Assert.Equal(new[] { "social_planning_mirror" }, up.Except(await Tables()));
            await migrator.MigrateAsync(mine);
            Assert.Equal(up.OrderBy(x => x), (await Tables()).OrderBy(x => x));
            await migrator.MigrateAsync();   // base remise à jour pour les autres tests de la classe
        }
    }
}
