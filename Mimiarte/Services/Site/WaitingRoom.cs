namespace Mimiarte.Api.Services.Site
{
    /// <summary>Réponse au signal de présence d'un visiteur.</summary>
    public sealed record PresenceResult(bool Admitted, int Position, int Waiting);

    /// <summary>
    /// Salle d'attente (forte affluence). Chaque visiteur envoie un signal de présence régulier avec un identifiant tiré au
    /// hasard dans son navigateur. Salle éteinte : tout le monde entre (les présents sont comptés quand même, pour que le
    /// plafond soit juste dès l'allumage). Salle allumée : au-delà du nombre de places, les nouveaux prennent un rang dans
    /// la file (premier arrivé, premier entré) et entrent à mesure que des places se libèrent.
    /// En mémoire (une seule instance de l'Api) : un redémarrage remet les compteurs à zéro, sans gêne pour les visiteurs.
    /// </summary>
    public sealed class WaitingRoom
    {
        /// <summary>Sans signal depuis ce délai, un visiteur admis libère sa place.</summary>
        public static readonly TimeSpan SeatTimeout = TimeSpan.FromSeconds(90);
        /// <summary>Sans signal depuis ce délai, une personne en file perd son rang (page fermée).</summary>
        public static readonly TimeSpan QueueTimeout = TimeSpan.FromMinutes(2);
        /// <summary>Un visiteur déjà entré qui revient dans ce délai (onglet en veille, retour du paiement) rentre sans attendre.</summary>
        public static readonly TimeSpan ReturnGrace = TimeSpan.FromMinutes(30);

        private readonly object _lock = new();
        private readonly Dictionary<string, DateTime> _admitted = new();
        private readonly Dictionary<string, DateTime> _left = new();
        private readonly LinkedList<(string Id, DateTime LastSeen)> _queue = new();
        private readonly Dictionary<string, LinkedListNode<(string Id, DateTime LastSeen)>> _queued = new();

        public PresenceResult Check(string visitorId, bool enabled, int capacity, DateTime now)
        {
            lock (_lock)
            {
                Purge(now);
                if (_admitted.ContainsKey(visitorId) || !enabled || _left.Remove(visitorId))
                {
                    Admit(visitorId, now);
                    if (!enabled) ReleaseQueue(now);
                    return new PresenceResult(true, 0, _queue.Count);
                }

                if (_queued.TryGetValue(visitorId, out var node)) node.Value = (visitorId, now);
                else if (_queue.Count == 0 && _admitted.Count < capacity) { Admit(visitorId, now); return new PresenceResult(true, 0, 0); }
                else _queued[visitorId] = _queue.AddLast((visitorId, now));

                // Places libres : la tête de file entre (premier arrivé, premier entré).
                while (_admitted.Count < capacity && _queue.First is { } head) PromoteHead(head, now);
                if (_admitted.ContainsKey(visitorId)) return new PresenceResult(true, 0, _queue.Count);

                var position = 1;
                for (var n = _queue.First; n != null && n.Value.Id != visitorId; n = n.Next) position++;
                return new PresenceResult(false, position, _queue.Count);
            }
        }

        /// <summary>Visiteurs sur le site et personnes en file (affichés dans l'admin).</summary>
        public (int Active, int Waiting) Counts(DateTime now)
        {
            lock (_lock) { Purge(now); return (_admitted.Count, _queue.Count); }
        }

        private void Admit(string id, DateTime now)
        {
            _admitted[id] = now;
            if (_queued.Remove(id, out var node)) _queue.Remove(node);
        }

        private void PromoteHead(LinkedListNode<(string Id, DateTime LastSeen)> head, DateTime now)
        {
            _queue.Remove(head);
            _queued.Remove(head.Value.Id);
            _admitted[head.Value.Id] = now;
        }

        // Salle éteinte : toute la file entre d'un coup.
        private void ReleaseQueue(DateTime now)
        {
            while (_queue.First is { } head) PromoteHead(head, now);
        }

        private void Purge(DateTime now)
        {
            foreach (var (id, seen) in _admitted.Where(a => now - a.Value > SeatTimeout).ToList())
            {
                _admitted.Remove(id);
                _left[id] = seen;
            }
            foreach (var id in _left.Where(l => now - l.Value > ReturnGrace).Select(l => l.Key).ToList()) _left.Remove(id);
            for (var n = _queue.First; n != null;)
            {
                var next = n.Next;
                if (now - n.Value.LastSeen > QueueTimeout) { _queued.Remove(n.Value.Id); _queue.Remove(n); }
                n = next;
            }
        }
    }
}
