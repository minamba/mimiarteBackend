using Mimiarte.Domain.Pricing;

namespace Mimiarte.Domain.Tests.Pricing
{
    /// <summary>
    /// Copie en mémoire de la grille (Min's, Telegram 24/12/2026 12:43) : la base en panne ne bloque plus la commande si une
    /// grille a déjà été lue ; jamais de prix d'avant une modification ; 503 seulement sans aucune grille lue.
    /// </summary>
    public class PriceLadderCacheTests
    {
        private sealed class FakeRepo : IPriceLadderRepository
        {
            public List<PriceLadderEntry> Rows { get; set; } = PriceLadderSeed.Entries(new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc));
            public bool Broken { get; set; }
            public bool SaveBroken { get; set; }
            public int Reads { get; private set; }
            public Func<Task>? DuringRead { get; set; }
            public Func<Task>? DuringSave { get; set; }

            public async Task<List<PriceLadderEntry>> AllAsync(CancellationToken ct = default)
            {
                Reads++;
                var snapshot = Rows.Select(PriceLadderCache.Copy).ToList();   // lu AVANT une éventuelle écriture concurrente
                if (DuringRead != null) { var d = DuringRead; DuringRead = null; await d(); }
                if (Broken) throw new InvalidOperationException("base illisible");
                return snapshot;
            }

            public async Task SaveAsync(IReadOnlyList<PriceLadderEntry> changed, IReadOnlyList<PriceLadderEntry> added, IReadOnlyList<PriceLadderChange> history, CancellationToken ct = default)
            {
                if (DuringSave != null) { var d = DuringSave; DuringSave = null; await d(); }
                if (SaveBroken) throw new InvalidOperationException("écriture impossible");
                foreach (var c in changed) Rows.Single(r => r.Id == c.Id).Price = c.Price;
                Rows.AddRange(added);
            }

            public Task<List<PriceLadderChange>> HistoryAsync(int take, CancellationToken ct = default) => Task.FromResult(new List<PriceLadderChange>());
        }

        private static (FakeRepo Db, PriceLadderCache Cache, CachedPriceLadderRepository Repo, List<string> Log) Bench()
        {
            var db = new FakeRepo(); var cache = new PriceLadderCache(); var log = new List<string>();
            return (db, cache, new CachedPriceLadderRepository(db, cache, (m, _) => log.Add(m)), log);
        }

        private static PriceLadderEntry Row(IEnumerable<PriceLadderEntry> rows) =>
            rows.Single(r => r.Ratio == "1:1" && r.Finish == PriceLadderFinishes.CanvasBare && r.Size == "70x70");

        [Fact]
        public async Task Base_en_panne_apres_une_lecture_la_copie_sert_et_c_est_journalise()
        {
            var (db, cache, repo, log) = Bench();
            Assert.Equal(133, (await repo.AllAsync()).Count);
            db.Broken = true;
            var rows = await repo.AllAsync();
            Assert.Equal(133, rows.Count);
            Assert.Equal(329, Row(rows).Price);
            Assert.True(PriceLadderAvailability.OrderAvailable(PriceLadderSnapshot.Of(rows)));
            Assert.Single(log);
            Assert.True(cache.HasValue);
        }

        [Fact]
        public async Task Sans_aucune_lecture_reussie_l_erreur_passe_donc_503()
        {
            var (db, cache, repo, _) = Bench();
            db.Broken = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.AllAsync());
            Assert.False(cache.HasValue);
            Assert.False(PriceLadderAvailability.OrderAvailable(PriceLadderSnapshot.Unreadable));
            Assert.False(PriceLadderAvailability.OrderAvailable(null));
        }

        [Fact]
        public async Task Table_vide_jamais_gardee_et_remplacee_par_la_copie_si_elle_existe()
        {
            var (db, cache, repo, log) = Bench();
            db.Rows = new();
            Assert.Empty(await repo.AllAsync());          // rien gardé : grille illisible → 503
            Assert.False(cache.HasValue);
            db.Rows = PriceLadderSeed.Entries(DateTime.UtcNow);
            await repo.AllAsync();
            db.Rows = new();
            Assert.Equal(133, (await repo.AllAsync()).Count);
            Assert.Single(log);
        }

        [Fact]
        public void Cache_refuse_une_liste_vide_et_une_version_perimee()
        {
            var cache = new PriceLadderCache();
            Assert.False(cache.Store(cache.Version, new List<PriceLadderEntry>()));
            var v = cache.Version; cache.Invalidate();
            Assert.False(cache.Store(v, PriceLadderSeed.Entries(DateTime.UtcNow)));
            Assert.False(cache.HasValue);
            Assert.True(cache.Store(cache.Version, PriceLadderSeed.Entries(DateTime.UtcNow)));
        }

        [Fact]
        public async Task La_base_reste_la_source_tant_qu_elle_repond()
        {
            var (db, _, repo, _) = Bench();
            await repo.AllAsync();
            Row(db.Rows).Price = 339;                      // changé hors de l'API : relu tel quel
            Assert.Equal(339, Row(await repo.AllAsync()).Price);
            db.Broken = true;
            Assert.Equal(339, Row(await repo.AllAsync()).Price);   // la copie suit la dernière lecture
        }

        [Fact]
        public async Task Modification_admin_la_copie_prend_le_nouveau_prix()
        {
            var (db, cache, repo, _) = Bench();
            var rows = await repo.AllAsync();
            var row = Row(rows); row.Price = 349;
            await repo.SaveAsync(new[] { row }, Array.Empty<PriceLadderEntry>(), Array.Empty<PriceLadderChange>());
            db.Broken = true;
            Assert.Equal(349, Row(await repo.AllAsync()).Price);
            Assert.True(cache.HasValue);
        }

        [Fact]
        public async Task Ecriture_en_echec_copie_videe_donc_503_plutot_qu_un_prix_douteux()
        {
            var (db, cache, repo, _) = Bench();
            var row = Row(await repo.AllAsync()); row.Price = 349;
            db.SaveBroken = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.SaveAsync(new[] { row }, Array.Empty<PriceLadderEntry>(), Array.Empty<PriceLadderChange>()));
            Assert.False(cache.HasValue);
            db.Broken = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.AllAsync());
        }

        [Fact]
        public async Task Relecture_apres_ecriture_en_echec_aucune_copie_d_avant_la_modification()
        {
            var (db, cache, repo, log) = Bench();
            var row = Row(await repo.AllAsync()); row.Price = 349;
            db.Broken = true;   // l'écriture passe, la relecture échoue
            await repo.SaveAsync(new[] { row }, Array.Empty<PriceLadderEntry>(), Array.Empty<PriceLadderChange>());
            Assert.False(cache.HasValue);
            Assert.Contains(log, m => m.Contains("relecture après écriture"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.AllAsync());   // 503, jamais 329
        }

        [Fact]
        public async Task Lecture_commencee_avant_une_ecriture_n_est_pas_gardee()
        {
            var (db, cache, repo, _) = Bench();
            var row = PriceLadderCache.Copy(Row(db.Rows)); row.Price = 349;
            // la lecture prend sa copie (329), puis une écriture (349) a lieu avant qu'elle ne rende la main
            db.DuringRead = () => new CachedPriceLadderRepository(db, cache).SaveAsync(new[] { row }, Array.Empty<PriceLadderEntry>(), Array.Empty<PriceLadderChange>());
            var lue = await repo.AllAsync();
            Assert.Equal(329, Row(lue).Price);             // rendue à l'appelant (lecture d'avant)
            db.Broken = true;
            Assert.Equal(349, Row(await repo.AllAsync()).Price);   // mais la copie est celle de la relecture d'après l'écriture
        }

        [Fact]
        public async Task Lecture_pendant_une_ecriture_en_echec_n_est_pas_gardee()
        {
            var (db, cache, repo, _) = Bench();
            var row = Row(await repo.AllAsync()); row.Price = 349;
            db.DuringSave = async () => await repo.AllAsync();   // une fiche lue pendant l'écriture (état d'avant)
            db.SaveBroken = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.SaveAsync(new[] { row }, Array.Empty<PriceLadderEntry>(), Array.Empty<PriceLadderChange>()));
            Assert.False(cache.HasValue);
        }

        [Fact]
        public async Task Liste_lue_modifiee_par_l_appelant_le_cache_garde_la_base()
        {
            var (db, _, repo, _) = Bench();
            Row(await repo.AllAsync()).Price = 1;          // le service de l'admin calcule sur la liste lue
            db.Broken = true;
            Assert.Equal(329, Row(await repo.AllAsync()).Price);
        }

        [Fact]
        public async Task La_copie_rendue_ne_peut_pas_modifier_le_cache()
        {
            var (db, _, repo, _) = Bench();
            await repo.AllAsync();
            db.Broken = true;
            Row(await repo.AllAsync()).Price = 1;          // un appelant modifie sa liste
            Assert.Equal(329, Row(await repo.AllAsync()).Price);
        }
    }
}
