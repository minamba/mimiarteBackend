using System;
using System.Collections.Generic;
using System.Linq;

namespace Mimiarte.Domain.Analytics
{
    /// <summary>
    /// Rafale de visites publicitaires (bilan Clarity du 24/12 : 13 puis 8 visites en moins d'une minute à la création des
    /// pubs Meta, depuis les États-Unis, l'Irlande et la Suède, avec un navigateur d'apparence ordinaire). Règle :
    /// à partir du <see cref="Threshold"/>e visiteur DIFFÉRENT arrivé avec le même lien utm (source, support, campagne)
    /// en moins de <see cref="Window"/>, la page d'arrivée est un robot. Le visiteur repéré reste écarté pendant
    /// <see cref="FlagDuration"/>, sauf s'il interagit (n'importe quel événement reconnu : il redevient compté).
    ///
    /// Limites assumées (lot sans migration ni réécriture des lignes déjà enregistrées) :
    /// - les <see cref="Threshold"/> − 1 premières visites de la rafale restent comptées ;
    /// - mémoire du processus seulement (un redémarrage repart de zéro) ;
    /// - une visite sans lien utm n'est jamais concernée.
    /// Classe pure (l'heure est passée en paramètre) et sûre entre fils d'exécution.
    /// </summary>
    public sealed class AnalyticsBurstGuard
    {
        public const int Threshold = 5;
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
        public static readonly TimeSpan FlagDuration = TimeSpan.FromMinutes(30);
        private const int MaxKeys = 5_000;
        private const int MaxFlagged = 50_000;

        /// <summary>Instance du site (une par processus).</summary>
        public static readonly AnalyticsBurstGuard Shared = new();

        private readonly object _lock = new();
        private readonly Dictionary<string, List<(DateTime At, string Visitor)>> _arrivals = new();
        private readonly Dictionary<string, DateTime> _flagged = new();

        /// <summary>Clé utm normalisée, ou null si la visite n'a aucun lien utm.</summary>
        public static string? Key(string? utmSource, string? utmMedium, string? utmCampaign)
        {
            static string N(string? v) => (v ?? "").Trim().ToLowerInvariant();
            var key = $"{N(utmSource)}|{N(utmMedium)}|{N(utmCampaign)}";
            return key == "||" ? null : key;
        }

        /// <summary>
        /// À appeler pour chaque requête de mesure NON déjà écartée. Renvoie <see cref="AnalyticsExclusion.Robot"/> si
        /// la page vue fait partie d'une rafale (ou vient d'un visiteur repéré dans une rafale), sinon null.
        /// Un événement (interaction) n'est jamais écarté ici et lève le repérage de son visiteur.
        /// </summary>
        public string? Check(bool isPage, string? utmKey, string visitor, DateTime nowUtc)
        {
            lock (_lock)
            {
                if (!isPage)
                {
                    _flagged.Remove(visitor);
                    return null;
                }

                if (_flagged.TryGetValue(visitor, out var until))
                {
                    if (until > nowUtc) return AnalyticsExclusion.Robot;
                    _flagged.Remove(visitor);
                }

                if (utmKey == null) return null;

                Prune(nowUtc);
                if (!_arrivals.TryGetValue(utmKey, out var list))
                {
                    if (_arrivals.Count >= MaxKeys) return null;   // garde-fou mémoire : on compte plutôt que d'écarter
                    list = new List<(DateTime, string)>();
                    _arrivals[utmKey] = list;
                }
                list.RemoveAll(a => nowUtc - a.At >= Window);
                if (!list.Exists(a => a.Visitor == visitor)) list.Add((nowUtc, visitor));

                var distinct = list.Count;
                if (distinct < Threshold) return null;

                if (_flagged.Count < MaxFlagged) _flagged[visitor] = nowUtc + FlagDuration;
                return AnalyticsExclusion.Robot;
            }
        }

        private void Prune(DateTime nowUtc)
        {
            foreach (var key in _arrivals.Where(kv => kv.Value.Count == 0 || nowUtc - kv.Value[^1].At >= Window)
                         .Select(kv => kv.Key).ToList())
                _arrivals.Remove(key);
            if (_flagged.Count > MaxFlagged / 2)
                foreach (var v in _flagged.Where(kv => kv.Value <= nowUtc).Select(kv => kv.Key).ToList())
                    _flagged.Remove(v);
        }
    }
}
