using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Social;

namespace Mimiarte.Api.Services.Social
{
    public sealed record PlanningMirrorPutResult(bool Ok, bool Changed, string? Code, string? Message, PlanningMirrorRecord? Record);

    /// <summary>
    /// Écran « Planning » de l'onglet Réseaux : image du vrai planning de l'équipe. Idempotent (même empreinte = rien
    /// écrit) ; une image invalide est refusée en entier (l'écran garde la précédente). Ne publie jamais rien.
    /// </summary>
    public sealed class PlanningMirrorService
    {
        private readonly IPlanningMirrorStore _store;
        private readonly Func<DateTime> _now;

        public PlanningMirrorService(IPlanningMirrorStore store, Func<DateTime>? now = null)
        { _store = store; _now = now ?? (() => DateTime.UtcNow); }

        public Task<PlanningMirrorRecord?> GetAsync(CancellationToken ct) => _store.GetAsync(ct);

        public async Task<PlanningMirrorPutResult> PutAsync(PlanningMirrorSnapshot? snapshot, CancellationToken ct)
        {
            var errors = PlanningMirrorRules.Validate(snapshot);
            if (errors.Count > 0)
                return new(false, false, "MIROIR_INVALIDE", string.Join(" ; ", errors.Take(8)), null);
            var s = snapshot!;
            var record = new PlanningMirrorRecord(s.SourceSha256, s.GeneratedAtUtc, _now(), s.Items!);
            var changed = await _store.SaveIfChangedAsync(record, ct);
            return new(true, changed, null, null, changed ? record : await _store.GetAsync(ct));
        }
    }
}
