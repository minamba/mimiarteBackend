namespace Mimiarte.Domain.Pricing
{
    /// <summary>Accès à la grille (implémenté côté Dal par EF Core ; un faux en mémoire dans les tests).</summary>
    public interface IPriceLadderRepository
    {
        Task<List<PriceLadderEntry>> AllAsync(CancellationToken ct = default);
        /// <summary>Enregistre en UNE transaction les prix modifiés, les lignes nouvelles et leur historique.</summary>
        Task SaveAsync(IReadOnlyList<PriceLadderEntry> changed, IReadOnlyList<PriceLadderEntry> added, IReadOnlyList<PriceLadderChange> history, CancellationToken ct = default);
        Task<List<PriceLadderChange>> HistoryAsync(int take, CancellationToken ct = default);
    }

    /// <summary>Coût payé du jour d'une ligne (table PrintCost du site, TVA fournisseur comprise) ; null si inconnu.</summary>
    public interface IPriceLadderCosts
    {
        Task<Func<PriceLadderEntry, decimal?>> PaidCostsAsync(CancellationToken ct = default);
    }

    /// <summary>Alerte de Min's (Telegram du site, canal admin) : implémentée par le service Telegram existant.</summary>
    public interface IPriceLadderAlerts
    {
        Task SendAsync(string text, CancellationToken ct = default);
    }

    public record PriceLadderResult(bool Ok, IReadOnlyList<PriceLadderError> Errors, int Changed, int Added)
    {
        public static PriceLadderResult Refused(IEnumerable<PriceLadderError> e) => new(false, e.ToList(), 0, 0);
    }

    /// <summary>
    /// Grille telle que lue en base pour UN calcul (offre, devis, commande). <see cref="Readable"/> = faux si la lecture a
    /// échoué ou si la table est vide (anomalie : la migration en pose 133 lignes).
    /// </summary>
    public sealed record PriceLadderSnapshot(IReadOnlyList<PriceLadderEntry> Entries, bool Readable)
    {
        public static PriceLadderSnapshot Of(IReadOnlyList<PriceLadderEntry> entries) => new(entries, entries.Count > 0);
        public static readonly PriceLadderSnapshot Unreadable = new(Array.Empty<PriceLadderEntry>(), false);
    }

    /// <summary>Grille illisible pendant un devis, une commande ou un paiement : la commande est REFUSÉE (HTTP 503,
    /// « réessayez dans un instant »), jamais payée à un autre prix que celui de la grille.</summary>
    public sealed class PriceLadderUnavailableException : Exception
    {
        public const string ClientMessage = "Les prix sont momentanément indisponibles. Réessayez dans un instant : rien n'a été débité.";
        public PriceLadderUnavailableException() : base("grille de prix illisible : devis et commande refusés") { }
    }

    /// <summary>Le moteur de prix : prix de la grille s'il existe, sinon le calcul actuel.</summary>
    public static class PriceLadderPricing
    {
        /// <param name="ratio">proportion nominale de l'œuvre (<see cref="PriceLadderRatios.Of"/>), null = pas de grille</param>
        /// <param name="matSurcharge">supplément de passe-partout du calcul actuel (0 € au 24/12)</param>
        /// <param name="computed">calcul actuel du moteur (avec le plancher de marge de la tranche)</param>
        public static decimal PriceFor(IReadOnlyList<PriceLadderEntry> ladder, string? ratio, string support, string? frame, string size,
                                       decimal matSurcharge, Func<decimal> computed)
        {
            var e = PriceLadderLookup.Find(ladder, ratio, support, frame, size);
            return e == null ? computed() : e.Price + matSurcharge;
        }

        /// <summary>AFFICHAGE public seulement (fiche, listes, « à partir de ») : grille illisible = calcul actuel.</summary>
        public static decimal DisplayPriceFor(PriceLadderSnapshot ladder, string? ratio, string support, string? frame, string size,
                                              decimal matSurcharge, Func<decimal> computed)
            => PriceFor(ladder.Readable ? ladder.Entries : Array.Empty<PriceLadderEntry>(), ratio, support, frame, size, matSurcharge, computed);

        /// <summary>DEVIS, COMMANDE, montant STRIPE : aucun repli. Grille illisible = <see cref="PriceLadderUnavailableException"/>.
        /// Combinaison absente d'une grille LISIBLE = calcul actuel (c'est aussi ce que l'affichage a montré).</summary>
        public static decimal OrderPriceFor(PriceLadderSnapshot ladder, string? ratio, string support, string? frame, string size,
                                            decimal matSurcharge, Func<decimal> computed)
        {
            RequireForOrder(ladder);
            return PriceFor(ladder.Entries, ratio, support, frame, size, matSurcharge, computed);
        }

        /// <summary>Appelé en tête de OrderPricer.PriceAsync (devis, commande, Stripe) avant tout calcul.</summary>
        public static void RequireForOrder(PriceLadderSnapshot ladder)
        {
            if (!ladder.Readable) throw new PriceLadderUnavailableException();
        }

        /// <summary>
        /// Supplément de passe-partout ajouté au prix de la grille, tiré des COÛTS (avec − sans, port compris), comme toute
        /// option du moteur : écart × coefficient × (1 + TVA), arrondi à la dizaine la plus proche pour que le prix reste en 9.
        /// Jamais tiré d'un écart de PRIX : le plancher de marge relève les combinaisons, pas la version de base, et cet écart
        /// n'est pas un supplément (défaut du 25/12/2026 : papier 50x50 noir + passe-partout 289 € au lieu de 259 €).
        /// Passe-partout sans coût en plus (cas du 25/12) = 0 € : même prix que sans passe-partout (Min's, 25/12 05:10).
        /// </summary>
        public static decimal MatSurcharge(int matCostCents, int bareCostCents, decimal coefficient, decimal vatRate)
        {
            var extraCents = matCostCents - bareCostCents;
            if (extraCents <= 0) return 0m;
            var option = extraCents / 100m * coefficient * (1 + vatRate);
            return Math.Round(option / 10m, MidpointRounding.AwayFromZero) * 10m;
        }
    }

    public class PriceLadderService
    {
        private readonly IPriceLadderRepository _repo;
        private readonly IPriceLadderCosts _costs;
        private readonly IPriceLadderAlerts _alerts;
        private readonly MarginFees _fees;
        private readonly Func<DateTime> _now;

        public PriceLadderService(IPriceLadderRepository repo, IPriceLadderCosts costs, IPriceLadderAlerts alerts, MarginFees fees, Func<DateTime>? now = null)
        {
            _repo = repo; _costs = costs; _alerts = alerts; _fees = fees.Checked(); _now = now ?? (() => DateTime.UtcNow);
        }

        /// <summary>Modification d'UN prix depuis l'admin (super-admin) : tous les garde-fous, sinon rien n'est écrit.</summary>
        public async Task<PriceLadderResult> UpdatePriceAsync(int id, int price, string actor, CancellationToken ct = default)
        {
            var ladder = await _repo.AllAsync(ct);
            var entry = ladder.FirstOrDefault(e => e.Id == id);
            if (entry == null) return PriceLadderResult.Refused(new[] { new PriceLadderError(PriceLadderErrorCodes.Unknown, $"ligne {id} introuvable") });
            if (entry.Price == price) return new(true, Array.Empty<PriceLadderError>(), 0, 0);
            var cost = await _costs.PaidCostsAsync(ct);
            var errors = PriceLadderRules.Validate(entry, price, ladder, cost(entry), _fees);
            if (errors.Count > 0) return PriceLadderResult.Refused(errors);
            var change = Change(entry, entry.Price, price, PriceLadderChangeReasons.Admin, "", actor);
            entry.Price = price; entry.UpdatedAt = change.At; entry.UpdatedBy = actor;
            await _repo.SaveAsync(new[] { entry }, Array.Empty<PriceLadderEntry>(), new[] { change }, ct);
            return new(true, Array.Empty<PriceLadderError>(), 1, 0);
        }

        /// <summary>Import CSV (admin) : la grille COMPLÈTE après import est contrôlée ; un essai n'écrit rien.
        /// Une ligne absente du fichier reste telle quelle (aucune suppression).</summary>
        public async Task<PriceLadderResult> ImportAsync(string csv, bool dryRun, string actor, CancellationToken ct = default)
        {
            var (rows, parseErrors) = PriceLadderCsv.Parse(csv);
            if (parseErrors.Count > 0) return PriceLadderResult.Refused(parseErrors.Select(m => new PriceLadderError("csv", m)));
            var ladder = await _repo.AllAsync(ct);
            var merged = ladder.Select(Clone).ToList();
            var changed = new List<PriceLadderEntry>();
            var added = new List<PriceLadderEntry>();
            var history = new List<PriceLadderChange>();
            var at = _now();
            foreach (var r in rows)
            {
                var cur = merged.FirstOrDefault(e => e.Ratio == r.Ratio && e.Finish == r.Finish && string.Equals(e.Size, r.Size, StringComparison.OrdinalIgnoreCase));
                if (cur == null)
                {
                    r.UpdatedAt = at; r.UpdatedBy = actor;
                    merged.Add(r); added.Add(r);
                    history.Add(Change(r, null, r.Price, PriceLadderChangeReasons.Import, "ligne nouvelle", actor));
                }
                else if (cur.Price != r.Price)
                {
                    history.Add(Change(cur, cur.Price, r.Price, PriceLadderChangeReasons.Import, "", actor));
                    cur.Price = r.Price; cur.UpdatedAt = at; cur.UpdatedBy = actor;
                    changed.Add(cur);
                }
            }
            var cost = await _costs.PaidCostsAsync(ct);
            var errors = PriceLadderRules.ValidateAll(merged, cost, _fees);
            if (errors.Count > 0) return PriceLadderResult.Refused(errors);
            if (!dryRun && history.Count > 0) await _repo.SaveAsync(changed, added, history, ct);
            return new(true, Array.Empty<PriceLadderError>(), changed.Count, added.Count);
        }

        /// <summary>Après l'import Printumo du lundi : relève au plancher ce qui passe sous la marge de sa tranche (50 % ; toiles d'au moins 4 600 cm² 35 %, R065), jamais de baisse,
        /// historique « cout-plancher » / « cout-ordre » et alerte à Min's. Rejouable : un second passage ne change rien.</summary>
        public async Task<IReadOnlyList<PriceLadderRaise>> ApplyCostChangesAsync(string actor, CancellationToken ct = default)
        {
            var ladder = await _repo.AllAsync(ct);
            var cost = await _costs.PaidCostsAsync(ct);
            var raises = PriceLadderCostUpdate.Plan(ladder, cost, _fees);
            if (raises.Count == 0) return raises;
            var history = raises.Select(r => Change(r.Entry, r.OldPrice, r.NewPrice, r.Reason, r.Detail, actor)).ToList();
            foreach (var r in raises) { r.Entry.Price = r.NewPrice; r.Entry.UpdatedAt = _now(); r.Entry.UpdatedBy = actor; }
            await _repo.SaveAsync(raises.Select(r => r.Entry).ToList(), Array.Empty<PriceLadderEntry>(), history, ct);
            await _alerts.SendAsync(PriceLadderCostUpdate.AlertText(raises)!, ct); // après l'écriture : l'alerte dit ce qui EST en base
            return raises;
        }

        private PriceLadderChange Change(PriceLadderEntry e, int? oldPrice, int newPrice, string reason, string detail, string actor) => new()
        {
            EntryId = e.Id, Ratio = e.Ratio, Finish = e.Finish, Size = e.Size, OldPrice = oldPrice, NewPrice = newPrice,
            Reason = reason, Detail = detail, At = _now(), Actor = actor,
        };

        private static PriceLadderEntry Clone(PriceLadderEntry e) => new()
        {
            Id = e.Id, Ratio = e.Ratio, Support = e.Support, Finish = e.Finish, Size = e.Size, WidthCm = e.WidthCm,
            HeightCm = e.HeightCm, Price = e.Price, UpdatedAt = e.UpdatedAt, UpdatedBy = e.UpdatedBy,
        };
    }
}
