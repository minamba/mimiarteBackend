using System.Globalization;

namespace Mimiarte.Domain.Emails
{
    /// <summary>
    /// L'HEURE DE PARIS (School IA, HeureFrance). « À 10 h » veut dire 10 h pour le client, été comme hiver ; calculé en
    /// UTC, l'envoi glisserait d'une heure deux fois par an.
    /// </summary>
    public static class ParisTime
    {
        private static readonly TimeZoneInfo Zone = Find();

        private static TimeZoneInfo Find()
        {
            foreach (var id in new[] { "Europe/Paris", "Romance Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            return TimeZoneInfo.Utc;
        }

        public static DateTime ToLocal(DateTime utc) =>
            TimeZoneInfo.ConvertTimeFromUtc(utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

        /// <summary>
        /// Une heure de Paris ramenée en UTC. Au passage à l'heure d'été, 2 h 30 n'existe pas : on prend 3 h 30 (l'envoi
        /// part, une heure plus tard, plutôt que jamais). Au passage à l'heure d'hiver, 2 h 30 existe deux fois : la première.
        /// </summary>
        public static DateTime ToUtc(DateTime paris)
        {
            var local = DateTime.SpecifyKind(paris, DateTimeKind.Unspecified);
            if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
            if (Zone.IsAmbiguousTime(local))
                return DateTime.SpecifyKind(local - Zone.GetAmbiguousTimeOffsets(local).Max(), DateTimeKind.Utc);
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local, Zone), DateTimeKind.Utc);
        }
    }

    /// <summary>
    /// QUAND PART UN COURRIEL AUTOMATIQUE — des fonctions pures, sans horloge cachée : « maintenant » est toujours un
    /// paramètre (School IA, Planification). C'est ce qui permet de raisonner sur un changement d'heure ou un 31 février.
    /// </summary>
    public static class EmailAutomationSchedule
    {
        /// <summary>
        /// Envoi programmé : au-delà de ce retard (serveur arrêté), une occurrence n'est plus envoyée — elle est notée
        /// « manquée » (School IA, RetardMax). Une seule occurrence est jamais considérée, la plus récente : trois jours
        /// d'arrêt ne donnent pas trois envois d'affilée.
        /// </summary>
        public static readonly TimeSpan MaxLateness = TimeSpan.FromHours(6);

        /// <summary>
        /// Sur événement : jusqu'à quand on rattrape un envoi dû pendant un arrêt du serveur. Au-delà, « votre colis est
        /// arrivé » reçu une semaine plus tard serait faux.
        /// </summary>
        public static readonly TimeSpan CatchUp = TimeSpan.FromDays(3);

        /// <summary>
        /// L'instant (UTC) où un courriel sur événement est DÛ.
        /// - « N jours après, à 10 h » : le Nième jour (horloge de Paris) après celui de l'événement, à 10 h — sauf si cette
        ///   heure tombe avant l'événement lui-même (délai 0, événement à 15 h) : alors le lendemain.
        /// - « N minutes / heures après, à 10 h » : le premier 10 h qui suit l'événement + N.
        /// - Sans heure : l'événement + le délai, à la minute.
        /// </summary>
        public static DateTime DueUtc(DateTime eventUtc, int delayValue, string? delayUnit, TimeOnly? sendHour)
        {
            var delay = EmailDelayUnits.ToSpan(delayValue, delayUnit);
            var earliest = eventUtc + delay;
            if (sendHour is not { } hour) return earliest;

            var eventLocal = ParisTime.ToLocal(eventUtc);
            DateTime candidate;
            if (delayUnit == EmailDelayUnits.Days)
            {
                candidate = eventLocal.Date.AddDays(delayValue) + hour.ToTimeSpan();
                if (candidate <= eventLocal) candidate = candidate.AddDays(1);
            }
            else
            {
                var earliestLocal = ParisTime.ToLocal(earliest);
                candidate = earliestLocal.Date + hour.ToTimeSpan();
                if (candidate < earliestLocal) candidate = candidate.AddDays(1);
            }
            return ParisTime.ToUtc(candidate);
        }

        /// <summary>
        /// La fenêtre des envois dus à traiter maintenant : depuis l'activation (jamais d'envoi rétroactif à toute la base au
        /// moment d'allumer), au plus <see cref="CatchUp"/> en arrière, jusqu'à maintenant.
        /// </summary>
        public static (DateTime FromUtc, DateTime ToUtc) DueWindow(DateTime nowUtc, DateTime? activatedAtUtc)
        {
            var from = nowUtc - CatchUp;
            if (activatedAtUtc is { } a && a > from) from = a;
            return (from, nowUtc);
        }

        /// <summary>
        /// Les événements à lire pour couvrir la fenêtre : un jour de marge de part et d'autre (l'heure d'envoi peut
        /// repousser au lendemain, et un changement d'heure décale d'une heure).
        /// </summary>
        public static (DateTime FromUtc, DateTime ToUtc) EventWindow(DateTime nowUtc, DateTime? activatedAtUtc, int delayValue, string? delayUnit)
        {
            var (from, to) = DueWindow(nowUtc, activatedAtUtc);
            var delay = EmailDelayUnits.ToSpan(delayValue, delayUnit);
            return (from - delay - TimeSpan.FromDays(2), to - delay + TimeSpan.FromHours(2));
        }

        // ---------- Envoi programmé (School IA, Planification) ----------

        public static bool IsComplete(EmailAutomationSettings s) =>
            s.SendHour is not null && s.Frequency switch
            {
                EmailFrequencies.Daily => true,
                EmailFrequencies.Weekly => s.WeekDay is >= 1 and <= 7,
                EmailFrequencies.Monthly => s.MonthDay is >= 1 and <= 31,
                _ => false,
            };

        /// <summary>La dernière occurrence prévue, à cet instant compris. En UTC.</summary>
        public static DateTime? PreviousOccurrence(DateTime nowUtc, EmailAutomationSettings s)
        {
            if (!IsComplete(s)) return null;
            var local = ParisTime.ToLocal(nowUtc);
            var hour = s.SendHour!.Value.ToTimeSpan();
            DateTime candidate;
            switch (s.Frequency)
            {
                case EmailFrequencies.Daily:
                    candidate = local.Date + hour;
                    if (candidate > local) candidate = candidate.AddDays(-1);
                    break;
                case EmailFrequencies.Weekly:
                    candidate = local.Date.AddDays(-Back(local.DayOfWeek, s.WeekDay!.Value)) + hour;
                    if (candidate > local) candidate = candidate.AddDays(-7);
                    break;
                default:
                    candidate = DayOfMonth(local.Year, local.Month, s.MonthDay!.Value) + hour;
                    if (candidate > local)
                    {
                        var before = local.AddMonths(-1);
                        candidate = DayOfMonth(before.Year, before.Month, s.MonthDay!.Value) + hour;
                    }
                    break;
            }
            return ParisTime.ToUtc(candidate);
        }

        /// <summary>La prochaine occurrence prévue, strictement après cet instant. En UTC.</summary>
        public static DateTime? NextOccurrence(DateTime nowUtc, EmailAutomationSettings s)
        {
            if (!IsComplete(s)) return null;
            var local = ParisTime.ToLocal(nowUtc);
            var hour = s.SendHour!.Value.ToTimeSpan();
            DateTime candidate;
            switch (s.Frequency)
            {
                case EmailFrequencies.Daily:
                    candidate = local.Date + hour;
                    if (candidate <= local) candidate = candidate.AddDays(1);
                    break;
                case EmailFrequencies.Weekly:
                    candidate = local.Date.AddDays((7 - Back(local.DayOfWeek, s.WeekDay!.Value)) % 7) + hour;
                    if (candidate <= local) candidate = candidate.AddDays(7);
                    break;
                default:
                    candidate = DayOfMonth(local.Year, local.Month, s.MonthDay!.Value) + hour;
                    if (candidate <= local)
                    {
                        var after = local.AddMonths(1);
                        candidate = DayOfMonth(after.Year, after.Month, s.MonthDay!.Value) + hour;
                    }
                    break;
            }
            return ParisTime.ToUtc(candidate);
        }

        /// <summary>
        /// Le « Prochain envoi » de l'écran. Une occurrence passée mais pas encore prise en charge (le planificateur passe
        /// toutes les cinq minutes) est la prochaine : elle part dans l'instant.
        /// </summary>
        public static DateTime? NextRun(EmailAutomationSettings s, DateTime nowUtc)
        {
            if (!s.Active) return null;
            var previous = PreviousOccurrence(nowUtc, s);
            if (previous is null) return null;
            var pending = (s.LastOccurrence is null || s.LastOccurrence < previous) && nowUtc - previous <= MaxLateness;
            return pending ? previous : NextOccurrence(nowUtc, s);
        }

        private static readonly string[] Days = { "lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi", "dimanche" };

        /// <summary>« Tous les jours à 08:00 », « Chaque lundi à 09:00 », « Le 5 de chaque mois à 13:00 ».</summary>
        public static string Describe(EmailAutomationSettings s)
        {
            if (!IsComplete(s)) return "Programmation à définir";
            var h = s.SendHour!.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
            return s.Frequency switch
            {
                EmailFrequencies.Daily => $"Tous les jours à {h}",
                EmailFrequencies.Weekly => $"Chaque {Days[s.WeekDay!.Value - 1]} à {h}",
                _ => $"Le {(s.MonthDay == 1 ? "1er" : s.MonthDay!.Value.ToString(CultureInfo.InvariantCulture))} de chaque mois à {h}",
            };
        }

        private static int Back(DayOfWeek today, int isoDay)
        {
            var iso = today == DayOfWeek.Sunday ? 7 : (int)today;
            return (iso - isoDay + 7) % 7;
        }

        /// <summary>« Le 31 » d'un mois de 30 jours tombe le 30 : jamais un mois sauté.</summary>
        private static DateTime DayOfMonth(int year, int month, int day) =>
            new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
    }
}
