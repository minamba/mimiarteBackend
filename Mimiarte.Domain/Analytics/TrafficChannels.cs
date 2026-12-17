namespace Mimiarte.Domain.Analytics
{
    /// <summary>
    /// Regroupe la provenance d'une visite (référent + paramètres utm) en canaux lisibles.
    /// Les paramètres utm priment sur le référent ; un référent du site lui-même est ignoré.
    /// </summary>
    public static class TrafficChannels
    {
        public const string Direct = "Accès direct";
        public const string Google = "Google (recherche)";
        public const string Bing = "Bing";
        public const string Instagram = "Instagram";
        public const string Facebook = "Facebook";
        public const string Pinterest = "Pinterest";
        public const string TikTok = "TikTok";
        public const string YouTube = "YouTube";
        public const string LinkedIn = "LinkedIn";
        public const string Twitter = "X/Twitter";
        public const string Email = "E-mail";
        public const string Ads = "Publicité";
        public const string Other = "Autres sites";

        public record Result(string Channel, string? Domain);

        // Domaine (ou utm_source) → canal. Comparaison sur le domaine ou un de ses parents.
        private static readonly (string Key, string Channel)[] Known =
        {
            ("google", Google), ("bing", Bing),
            ("instagram", Instagram), ("ig", Instagram),
            ("facebook", Facebook), ("fb", Facebook), ("fb.me", Facebook), ("messenger", Facebook),
            ("pinterest", Pinterest), ("pin.it", Pinterest),
            ("tiktok", TikTok),
            ("youtube", YouTube), ("youtu.be", YouTube),
            ("linkedin", LinkedIn), ("lnkd.in", LinkedIn),
            ("twitter", Twitter), ("x", Twitter), ("t.co", Twitter), ("x.com", Twitter),
        };

        // Messageries web : une visite venant d'un lien dans un e-mail.
        private static readonly string[] Webmails =
        {
            "mail.google.com", "outlook.live.com", "outlook.office.com", "outlook.office365.com", "mail.yahoo.com",
            "mail.yahoo.fr", "webmail.orange.fr", "mail.orange.fr", "webmail.free.fr", "zimbra.free.fr",
            "webmail.sfr.fr", "mail.proton.me", "mail.protonmail.com", "mail.aol.com", "icloud.com", "laposte.net",
        };

        private static readonly string[] EmailMediums = { "email", "e-mail", "mail", "newsletter" };
        private static readonly string[] PaidMediums = { "cpc", "ppc", "paid", "paidsocial", "paid_social", "paid-social", "ads", "display", "cpm", "sponsored" };

        /// <param name="referrer">document.referrer à l'arrivée (URL complète), ou vide.</param>
        /// <param name="siteHost">Domaine du site (pour ignorer les liens internes).</param>
        public static Result Classify(string? referrer, string? utmSource, string? utmMedium, string? siteHost)
        {
            var medium = utmMedium?.Trim().ToLowerInvariant();
            var source = utmSource?.Trim().ToLowerInvariant();
            var domain = DomainOf(referrer);
            if (domain != null && IsSameSite(domain, siteHost)) domain = null;

            // 1. Le support de la campagne (utm_medium) : e-mail ou publicité payante.
            if (!string.IsNullOrEmpty(medium))
            {
                if (EmailMediums.Contains(medium)) return new(Email, domain);
                if (PaidMediums.Contains(medium) || medium.StartsWith("paid") || medium.EndsWith("cpc")) return new(Ads, domain ?? source);
            }

            // 2. La source de la campagne (utm_source) prime sur le référent.
            if (!string.IsNullOrEmpty(source))
            {
                if (source is "newsletter" or "email" or "mail" or "brevo" or "mailchimp" or "sendinblue") return new(Email, domain);
                var known = Match(source);
                if (known != null) return new(known, domain ?? source);
                return new(Other, domain ?? source);
            }

            // 3. Le référent.
            if (domain == null) return new(Direct, null);
            if (Webmails.Any(w => domain == w || domain.EndsWith("." + w))) return new(Email, domain);
            return new(Match(domain) ?? Other, domain);
        }

        /// <summary>Domaine d'une URL, sans « www. » ni « m. », en minuscules. Null si l'URL est vide ou invalide.</summary>
        public static string? DomainOf(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            var u = url.Trim();
            if (!u.Contains("://")) u = "https://" + u;
            if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) return null;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
            var host = uri.Host.ToLowerInvariant();
            foreach (var prefix in new[] { "www.", "m.", "l.", "lm.", "mobile." })
                if (host.StartsWith(prefix) && host.Length > prefix.Length + 3) { host = host[prefix.Length..]; break; }
            return host;
        }

        private static bool IsSameSite(string domain, string? siteHost)
        {
            if (string.IsNullOrWhiteSpace(siteHost)) return false;
            var site = DomainOf(siteHost);
            return site != null && (domain == site || domain.EndsWith("." + site) || site.EndsWith("." + domain));
        }

        // Correspondance par libellé de domaine : « google.fr », « news.google.com », « l.instagram.com », « fb » …
        private static string? Match(string hostOrSource)
        {
            var value = hostOrSource.ToLowerInvariant();
            foreach (var (key, channel) in Known)
            {
                if (key.Contains('.'))
                {
                    if (value == key || value.EndsWith("." + key)) return channel;
                    continue;
                }
                if (value == key) return channel;
                // Un des libellés du domaine vaut la clé (google.co.uk, news.google.com), sauf le dernier (extension).
                var labels = value.Split('.');
                for (var i = 0; i < labels.Length - (labels.Length > 1 ? 1 : 0); i++)
                    if (labels[i] == key && key.Length > 2) return channel;
            }
            return null;
        }
    }
}
