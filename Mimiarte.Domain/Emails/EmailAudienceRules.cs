namespace Mimiarte.Domain.Emails
{
    /// <summary>
    /// QUI REÇOIT UN ENVOI GROUPÉ — règles pures (sans base), testées.
    ///
    /// - UNE OFFRE NE PART JAMAIS à un client qui n'a pas accepté les e-mails d'offres (OffersEmail), quel que soit
    ///   le groupe coché — équipe comprise : la règle ne connaît pas d'exception.
    /// - Une information de service part aux clients choisis, sans lien de désinscription (ce n'est pas une offre).
    /// - Seulement les adresses CONFIRMÉES : une adresse jamais confirmée peut être une faute de frappe — écrire à
    ///   quelqu'un d'autre que le client, c'est l'exposer et nuire à la réputation d'envoi du domaine.
    /// - Une seule fois par adresse (comparaison sans casse), même si elle est dans plusieurs groupes.
    /// - Les adresses bannies et celles exclues à la main à la confirmation sont retirées.
    /// </summary>
    public static class EmailAudienceRules
    {
        public static IReadOnlyList<EmailCandidate> Select(
            IEnumerable<EmailCandidate> candidates,
            bool promotion,
            IReadOnlySet<string>? excludedEmails = null,
            Func<EmailCandidate, bool>? isBanned = null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<EmailCandidate>();
            foreach (var c in candidates)
            {
                if (!IsValidAddress(c.Email)) continue;
                if (!c.EmailConfirmed) continue;
                if (promotion && !c.OffersEmail) continue;
                var email = c.Email.Trim();
                if (excludedEmails != null && excludedEmails.Contains(email)) continue;
                if (isBanned != null && isBanned(c)) continue;
                if (!seen.Add(email)) continue;
                list.Add(c with { Email = email });
            }
            return list;
        }

        /// <summary>
        /// Un message à UN client précis : une offre exige son consentement, comme pour tous. Retourne la raison du refus,
        /// ou null si l'envoi est permis.
        /// </summary>
        public static string? CheckSingle(EmailCandidate? customer, string email, bool promotion)
        {
            if (!IsValidAddress(email)) return "Adresse e-mail invalide.";
            if (!promotion) return null;
            if (customer?.CustomerId == null) return "Une offre ne peut partir qu’à un client inscrit aux offres : cette adresse n’a pas de compte client.";
            if (!customer.OffersEmail) return "Ce client n’a pas accepté de recevoir les offres par e-mail : l’offre ne peut pas lui être envoyée.";
            return null;
        }

        /// <summary>Une adresse plausible (le serveur SMTP dira le reste).</summary>
        public static bool IsValidAddress(string? email)
        {
            if (string.IsNullOrWhiteSpace(email)) return false;
            var e = email.Trim();
            if (e.Length > 256 || e.Any(char.IsWhiteSpace) || e.Contains(',') || e.Contains(';')) return false;
            var at = e.IndexOf('@');
            return at > 0 && at == e.LastIndexOf('@') && e.IndexOf('.', at) > at + 1 && !e.EndsWith('.');
        }

        /// <summary>Le nom affiché d'un destinataire (prénom nom), ou null.</summary>
        public static string? DisplayName(string? firstName, string? lastName)
        {
            var name = string.Join(' ', new[] { firstName, lastName }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
            return name.Length == 0 ? null : name;
        }
    }
}
