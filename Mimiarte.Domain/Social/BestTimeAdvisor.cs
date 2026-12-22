namespace Mimiarte.Domain.Social
{
    /// <summary>Un créneau conseillé (heure de Paris) et pourquoi.</summary>
    public sealed record BestSlot(DateTime ParisTime, double Score, string Reason);

    /// <summary>Performance d'une publication passée (heure UTC, interactions + portée pondérée).</summary>
    public sealed record PastPerformance(DateTime PublishedAtUtc, double Engagement);

    /// <summary>
    /// « Heure conseillée » (Min's, 22/12/2026 19:32) : les 3 meilleurs créneaux des 7 prochains jours, à partir
    /// des abonnés en ligne par heure (online_followers, ramenés en heure de Paris par l'appelant) et de la
    /// performance de nos posts passés par jour de semaine et heure. Règle pure, sans appel réseau.
    /// </summary>
    public static class BestTimeAdvisor
    {
        public const int FirstHour = 8, LastHour = 22;   // pas de publication conseillée la nuit

        public static IReadOnlyList<BestSlot> Suggest(DateTime nowUtc, double[]? onlineByParisHour,
            IReadOnlyList<PastPerformance> past, int count = 3)
        {
            var online = onlineByParisHour is { Length: 24 } && onlineByParisHour.Max() > 0 ? onlineByParisHour : null;
            double maxOnline = online?.Max() ?? 1;

            // Moyenne d'engagement par (jour, heure) de Paris, puis par heure seule (repli).
            var byDayHour = past.GroupBy(p => { var t = SocialRules.UtcToParis(p.PublishedAtUtc); return (t.DayOfWeek, t.Hour); })
                .ToDictionary(g => g.Key, g => g.Average(x => x.Engagement));
            var byHour = past.GroupBy(p => SocialRules.UtcToParis(p.PublishedAtUtc).Hour).ToDictionary(g => g.Key, g => g.Average(x => x.Engagement));
            double maxPerf = byDayHour.Count == 0 ? 1 : Math.Max(byDayHour.Values.Max(), byHour.Values.DefaultIfEmpty(0).Max());
            if (maxPerf <= 0) maxPerf = 1;

            var nowParis = SocialRules.UtcToParis(nowUtc);
            var start = new DateTime(nowParis.Year, nowParis.Month, nowParis.Day, nowParis.Hour, 0, 0).AddHours(2);
            var slots = new List<BestSlot>();
            for (var t = start; t < start.AddDays(7); t = t.AddHours(1))
            {
                if (t.Hour < FirstHour || t.Hour > LastHour) continue;
                double o = online is null ? 0 : online[t.Hour] / maxOnline;
                double perf = byDayHour.TryGetValue((t.DayOfWeek, t.Hour), out var v) ? v / maxPerf
                    : byHour.TryGetValue(t.Hour, out var h) ? 0.6 * h / maxPerf : 0;
                if (online is null && byDayHour.Count == 0) o = DefaultCurve(t.Hour);
                double score = Math.Round(0.6 * o + 0.4 * perf, 4);
                var reason = online is null && byDayHour.Count == 0
                    ? "Pas encore de statistiques : horaire habituel de forte audience."
                    : $"Abonnés en ligne : {Math.Round(o * 100)} % du pic ; nos posts à cette heure : {Math.Round(perf * 100)} % du meilleur.";
                slots.Add(new BestSlot(t, score, reason));
            }
            // Un créneau par jour au plus, meilleurs scores d'abord, puis le plus tôt.
            return slots.OrderByDescending(s => s.Score).ThenBy(s => s.ParisTime)
                .GroupBy(s => s.ParisTime.Date).Select(g => g.First())
                .OrderByDescending(s => s.Score).ThenBy(s => s.ParisTime).Take(count).ToList();
        }

        /// <summary>Courbe par défaut (midi et début de soirée) quand aucune statistique n'existe encore.</summary>
        private static double DefaultCurve(int hour) => hour switch
        {
            12 or 13 => 0.8, 18 => 0.85, 19 or 20 => 1.0, 21 => 0.8, _ => 0.4,
        };
    }
}
