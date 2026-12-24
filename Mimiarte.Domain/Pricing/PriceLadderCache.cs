namespace Mimiarte.Domain.Pricing
{
    /// <summary>
    /// Dernière grille de prix LUE AVEC SUCCÈS, gardée en mémoire (une seule instance pour l'API : singleton).
    /// Règle (Min's, Telegram 24/12/2026 12:43 « donc tu laisse le client aller jusqu'au paiement pour lui dire que c'est
    /// refusé ? ») : si la base ne répond plus, l'offre, le devis, la commande et Stripe utilisent cette copie ; le 503 ne reste
    /// que si AUCUNE grille n'a encore été lue (démarrage à froid avec la base en panne).
    /// Une écriture de la grille (admin, import) INVALIDE la copie ; elle n'est remplie à nouveau que par une lecture réussie
    /// commencée APRÈS cette écriture (jeton de version) : jamais un prix d'avant la modification servi par la copie.
    /// </summary>
    public sealed class PriceLadderCache
    {
        private readonly object _gate = new();
        private List<PriceLadderEntry>? _entries;
        private long _version;

        /// <summary>Jeton à prendre AVANT de lire la base, à rendre à <see cref="Store"/>.</summary>
        public long Version { get { lock (_gate) return _version; } }

        /// <summary>Vrai si une grille utilisable est gardée.</summary>
        public bool HasValue { get { lock (_gate) return _entries != null; } }

        /// <summary>Garde une COPIE d'une lecture réussie et non vide, seulement si aucune écriture n'a eu lieu depuis <paramref name="version"/>.</summary>
        public bool Store(long version, IReadOnlyList<PriceLadderEntry> entries)
        {
            if (entries.Count == 0) return false;   // table vide : jamais gardée (ce n'est pas une grille utilisable)
            var copy = entries.Select(Copy).ToList();
            lock (_gate)
            {
                if (version != _version) return false;   // une écriture a eu lieu pendant la lecture : copie peut-être périmée
                _entries = copy;
                return true;
            }
        }

        /// <summary>Copie neuve de la grille gardée (les appelants peuvent la modifier sans toucher au cache) ; null si aucune.</summary>
        public List<PriceLadderEntry>? Snapshot()
        {
            lock (_gate) return _entries?.Select(Copy).ToList();
        }

        /// <summary>Oublie la grille gardée et rend caduques les lectures en cours (après toute écriture, réussie ou non).</summary>
        public void Invalidate()
        {
            lock (_gate) { _entries = null; _version++; }
        }

        public static PriceLadderEntry Copy(PriceLadderEntry e) => new()
        {
            Id = e.Id, Ratio = e.Ratio, Support = e.Support, Finish = e.Finish, Size = e.Size, WidthCm = e.WidthCm, HeightCm = e.HeightCm,
            Price = e.Price, UpdatedAt = e.UpdatedAt, UpdatedBy = e.UpdatedBy,
        };
    }

    /// <summary>
    /// Dépôt de la grille AVEC la copie en mémoire (enregistré à la place du dépôt EF pour <see cref="IPriceLadderRepository"/>) :
    /// - lecture : toujours la base d'abord ; réussie et non vide = renvoyée et gardée ; en échec (ou vide) = la copie gardée si
    ///   elle existe, sinon l'erreur (ou la liste vide) passe telle quelle, ce qui donne « grille illisible » (503 au devis) ;
    /// - écriture : copie invalidée AVANT et APRÈS ; après une écriture réussie, relecture immédiate pour la remplir à nouveau.
    ///   Écriture en échec : copie laissée vide (état de la base incertain : mieux vaut un 503 qu'un prix faux).
    /// - historique : jamais en copie (lecture directe).
    /// </summary>
    public sealed class CachedPriceLadderRepository : IPriceLadderRepository
    {
        private readonly IPriceLadderRepository _inner;
        private readonly PriceLadderCache _cache;
        private readonly Action<string, Exception?>? _warn;

        /// <param name="warn">journal (avertissement) : copie utilisée, relecture en échec</param>
        public CachedPriceLadderRepository(IPriceLadderRepository inner, PriceLadderCache cache, Action<string, Exception?>? warn = null)
        {
            _inner = inner; _cache = cache; _warn = warn;
        }

        public async Task<List<PriceLadderEntry>> AllAsync(CancellationToken ct = default)
        {
            var version = _cache.Version;
            List<PriceLadderEntry> rows;
            try
            {
                rows = await _inner.AllAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var kept = _cache.Snapshot();
                if (kept == null) throw;
                _warn?.Invoke($"Grille de prix : lecture en échec, dernière grille lue utilisée ({kept.Count} lignes).", ex);
                return kept;
            }
            if (rows.Count > 0) { _cache.Store(version, rows); return rows; }
            var copy = _cache.Snapshot();
            if (copy == null) return rows;
            _warn?.Invoke($"Grille de prix : table lue VIDE, dernière grille lue utilisée ({copy.Count} lignes).", null);
            return copy;
        }

        public async Task SaveAsync(IReadOnlyList<PriceLadderEntry> changed, IReadOnlyList<PriceLadderEntry> added,
                                    IReadOnlyList<PriceLadderChange> history, CancellationToken ct = default)
        {
            _cache.Invalidate();
            try
            {
                await _inner.SaveAsync(changed, added, history, ct);
            }
            finally
            {
                _cache.Invalidate();   // aussi en échec : état incertain, la copie reste vide
            }
            try
            {
                await AllAsync(ct);   // relecture : la copie reprend les prix ÉCRITS
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _warn?.Invoke("Grille de prix : relecture après écriture en échec, aucune copie gardée.", ex);
            }
        }

        public Task<List<PriceLadderChange>> HistoryAsync(int take, CancellationToken ct = default) => _inner.HistoryAsync(take, ct);
    }

    public static class PriceLadderAvailability
    {
        /// <summary>
        /// Indicateur public « commande disponible » (offre de la fiche œuvre, champ JSON <c>orderAvailable</c>) : faux
        /// seulement si ni la grille ni sa copie ne sont lisibles, c'est-à-dire quand le devis répondrait 503.
        /// </summary>
        public static bool OrderAvailable(PriceLadderSnapshot? ladder) => ladder?.Readable == true;
    }
}
