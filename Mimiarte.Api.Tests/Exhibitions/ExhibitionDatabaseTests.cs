using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Mimiarte.Api.Services.Exhibitions;
using Mimiarte.Dal.Entities;
using Mimiarte.Dal.Repositories;
using Mimiarte.Domain.Exhibitions;
using Mimiarte.Domain.Services;
using Moq;
using Npgsql;

namespace Mimiarte.Api.Tests.Exhibitions
{
    /// <summary>
    /// Test sur une VRAIE base PostgreSQL JETABLE : ignoré si MIMIARTE_TEST_PG n'est pas défini.
    /// MIMIARTE_TEST_PG = chaîne de connexion d'un serveur de TEST local (jamais la base du site) ; chaque passage crée
    /// une base neuve « mimiarte_e1_tests_xxxx », y applique TOUTES les migrations, puis la supprime.
    /// </summary>
    public sealed class PostgresFactAttribute : FactAttribute
    {
        public const string Variable = "MIMIARTE_TEST_PG";

        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
                Skip = $"{Variable} absent : test sur base PostgreSQL jetable ignoré.";
        }
    }

    public sealed class DisposableDatabase : IAsyncLifetime
    {
        public string ConnectionString { get; private set; } = string.Empty;
        private string _server = string.Empty;
        private string _name = string.Empty;

        public async Task InitializeAsync()
        {
            var raw = Environment.GetEnvironmentVariable(PostgresFactAttribute.Variable);
            if (string.IsNullOrWhiteSpace(raw)) return;
            var builder = new NpgsqlConnectionStringBuilder(raw);
            if (!string.Equals(builder.Host, "localhost", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Base de test : serveur local seulement.");
            _name = "mimiarte_e1_tests_" + Guid.NewGuid().ToString("N")[..8];
            builder.Database = "postgres";
            _server = builder.ConnectionString;
            await using (var c = new NpgsqlConnection(_server))
            {
                await c.OpenAsync();
                await new NpgsqlCommand($"CREATE DATABASE {_name}", c).ExecuteNonQueryAsync();
            }
            builder.Database = _name;
            ConnectionString = builder.ConnectionString;
            await using var db = NewContext();
            await db.Database.MigrateAsync();   // TOUTES les migrations, sur la base vide
        }

        public MimiarteDatabaseContext NewContext()
            => new(new DbContextOptionsBuilder<MimiarteDatabaseContext>().UseNpgsql(ConnectionString).Options);

        public async Task DisposeAsync()
        {
            if (_name.Length == 0) return;
            NpgsqlConnection.ClearAllPools();
            await using var c = new NpgsqlConnection(_server);
            await c.OpenAsync();
            await new NpgsqlCommand($"DROP DATABASE IF EXISTS {_name} WITH (FORCE)", c).ExecuteNonQueryAsync();
        }
    }

    public class ExhibitionDatabaseTests : IClassFixture<DisposableDatabase>
    {
        private readonly DisposableDatabase _db;

        public ExhibitionDatabaseTests(DisposableDatabase db) => _db = db;

        private async Task<int> NewCollectionAsync()
        {
            await using var db = _db.NewContext();
            var c = new Collection { Name = "C " + Guid.NewGuid().ToString("N")[..6], Slug = "c-" + Guid.NewGuid().ToString("N")[..8], CreatedAt = DateTime.UtcNow };
            db.Collections.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        }

        private static ExhibitionRecord Record(string code, int? collectionId, string status, bool isDefault = false) => new()
        {
            Code = code, Slug = code.ToLowerInvariant(), TitleJson = "{\"fr\":\"t\"}", CollectionId = collectionId, IsDefault = isDefault,
            Status = status, ConfigJson = "{}", ConfigVersion = "1", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };

        [PostgresFact]
        public async Task Migration_appliquee_sur_base_vide_cree_les_deux_tables_et_les_index()
        {
            await using var db = _db.NewContext();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Contains("20261218022508_AddExhibitions", await db.Database.GetAppliedMigrationsAsync());
            await using var c = new NpgsqlConnection(_db.ConnectionString);
            await c.OpenAsync();
            var indexes = new List<string>();
            await using (var r = await new NpgsqlCommand("select indexname from pg_indexes where tablename = 'exhibitions'", c).ExecuteReaderAsync())
                while (await r.ReadAsync()) indexes.Add(r.GetString(0));
            Assert.Contains("ix_exhibitions_un_seul_defaut", indexes);
            Assert.Contains("ix_exhibitions_une_dediee_publiee_par_collection", indexes);
            Assert.Equal(0L, await new NpgsqlCommand("select count(*) from collection_exhibition_settings", c).ExecuteScalarAsync());
        }

        [PostgresFact]
        public async Task La_base_refuse_une_seconde_dediee_publiee_pour_la_meme_collection()
        {
            var cid = await NewCollectionAsync();
            await using (var db = _db.NewContext())
                await new ExhibitionRepository(db).AddAsync(Record("DB-A-" + cid, cid, ExhibitionStatuses.Published));
            await using (var db = _db.NewContext())
            {
                var repo = new ExhibitionRepository(db);
                // Brouillon et retirée : permis à côté de la publiée.
                await repo.AddAsync(Record("DB-B-" + cid, cid, ExhibitionStatuses.Draft));
                await repo.AddAsync(Record("DB-C-" + cid, cid, ExhibitionStatuses.Withdrawn));
                var ex = await Assert.ThrowsAsync<ExhibitionConflictException>(() => repo.AddAsync(Record("DB-D-" + cid, cid, ExhibitionStatuses.Published)));
                Assert.Equal(ExhibitionErrors.AlreadyPublished, ex.Code);
            }
        }

        [PostgresFact]
        public async Task La_base_refuse_un_second_defaut_et_un_defaut_rattache()
        {
            await using var db = _db.NewContext();
            var repo = new ExhibitionRepository(db);
            if ((await repo.GetAllAsync()).All(e => !e.IsDefault))
                await repo.AddAsync(Record("DB-DEF-1", null, ExhibitionStatuses.Draft, isDefault: true));
            var ex = await Assert.ThrowsAsync<ExhibitionConflictException>(() => repo.AddAsync(Record("DB-DEF-2", null, ExhibitionStatuses.Draft, isDefault: true)));
            Assert.Equal(ExhibitionErrors.DefaultExists, ex.Code);

            var cid = await NewCollectionAsync();
            await Assert.ThrowsAsync<DbUpdateException>(() => repo.AddAsync(Record("DB-DEF-3", cid, ExhibitionStatuses.Draft, isDefault: true)));
        }

        [PostgresFact]
        public async Task Importer_deux_fois_l_hemicycle_donne_une_ligne_en_base()
        {
            await using var db = _db.NewContext();
            var collections = new Mock<ICollectionService>();
            collections.Setup(c => c.GetCollectionsAsync()).ReturnsAsync(new List<Mimiarte.Domain.Models.Collection>());
            var service = new ExhibitionService(new ExhibitionRepository(db), collections.Object, new Mock<IArtworkService>().Object,
                new Mock<Mimiarte.Api.Builders.IArtworkViewModelBuilder>().Object, NullLogger<ExhibitionService>.Instance);

            // Une autre exposition par défaut a pu être créée par le test précédent : base propre pour ce test.
            await db.Database.ExecuteSqlRawAsync("DELETE FROM exhibitions WHERE is_default");
            var json = ExhibitionTestKit.DefaultJson;
            Assert.True(await service.EnsureDefaultAsync(json));
            var again = await service.ImportAsync(json, "test");
            Assert.False(again.Value!.Created);
            Assert.False(await service.EnsureDefaultAsync(json));

            await using var check = _db.NewContext();
            var row = Assert.Single(await check.Exhibitions.Where(e => e.Code == "EXPO-DEFAUT-01").ToListAsync());
            Assert.Equal(("Draft", "Procedural", true), (row.Status, row.SceneKind, row.IsDefault));
            Assert.Equal(json.Length, row.ConfigJson.Length);
        }

        [PostgresFact]
        public async Task Reimport_ecrit_l_hemicycle_accentue_en_utf8_dans_title_json()
        {
            await using var db = _db.NewContext();
            var collections = new Mock<ICollectionService>();
            collections.Setup(c => c.GetCollectionsAsync()).ReturnsAsync(new List<Mimiarte.Domain.Models.Collection>());
            var service = new ExhibitionService(new ExhibitionRepository(db), collections.Object, new Mock<IArtworkService>().Object,
                new Mock<Mimiarte.Api.Builders.IArtworkViewModelBuilder>().Object, NullLogger<ExhibitionService>.Instance);

            await db.Database.ExecuteSqlRawAsync("DELETE FROM exhibitions WHERE is_default");
            // Ligne déjà présente avec l'ancien titre sans accent (cas d'une base importée avant la correction).
            var old = ExhibitionTestKit.DefaultJson.Replace("\"fr\": \"L'Hémicycle\"", "\"fr\": \"L'Hemicycle\"");
            Assert.True(await service.EnsureDefaultAsync(old));
            Assert.True((await service.ImportAsync(ExhibitionTestKit.DefaultJson, "test")).Ok);

            await using var c = new NpgsqlConnection(_db.ConnectionString);
            await c.OpenAsync();
            Assert.Equal("UTF8", await new NpgsqlCommand("show server_encoding", c).ExecuteScalarAsync());
            var title = (string)(await new NpgsqlCommand("select title_json from exhibitions where code = 'EXPO-DEFAUT-01'", c).ExecuteScalarAsync())!;
            Assert.Equal("L'Hémicycle", System.Text.Json.Nodes.JsonNode.Parse(title)!["fr"]!.GetValue<string>());
            // Octets stockés : « é » = C3 A9 (jamais « Ã© » = C3 83 C2 A9).
            var hex = (string)(await new NpgsqlCommand(
                "select encode(convert_to(title_json, 'UTF8'), 'hex') from exhibitions where code = 'EXPO-DEFAUT-01'", c).ExecuteScalarAsync())!;
            Assert.Contains("c3a9", hex);
            Assert.DoesNotContain("c383c2a9", hex);
        }
    }
}
