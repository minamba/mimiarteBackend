using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mimiarte.Domain.Marketing
{
    /// <summary>Noms d'événements standard de Meta envoyés par le site (liste fermée).</summary>
    public static class MetaCapiEventNames
    {
        public const string ViewContent = "ViewContent";
        public const string AddToCart = "AddToCart";
        public const string InitiateCheckout = "InitiateCheckout";
        public const string Purchase = "Purchase";

        /// <summary>Événements que le navigateur peut demander au serveur de doubler (Purchase : serveur seul).</summary>
        public static readonly IReadOnlyList<string> FromBrowser = new[] { ViewContent, AddToCart, InitiateCheckout };
    }

    /// <summary>
    /// Ce que le serveur sait du visiteur au moment de l'événement. Données brutes : elles ne quittent le serveur
    /// qu'à travers <see cref="MetaCapiPayloadBuilder"/>, qui hache e-mail, téléphone, nom, adresse et identifiant.
    /// </summary>
    public sealed record MetaVisitor
    {
        public bool MarketingConsent { get; init; }
        public string? ClientIp { get; init; }
        public string? UserAgent { get; init; }
        public string? Fbp { get; init; }
        public string? Fbc { get; init; }
        public string? SourceUrl { get; init; }
    }

    /// <summary>Client d'une commande (données brutes, hachées à l'envoi).</summary>
    public sealed record MetaCustomer
    {
        public string? Email { get; init; }
        public string? Phone { get; init; }
        public string? FirstName { get; init; }
        public string? LastName { get; init; }
        public string? City { get; init; }
        public string? Zip { get; init; }
        public string? CountryIso2 { get; init; }
        /// <summary>Identifiant stable du client (compte, sinon e-mail) : haché, jamais envoyé en clair.</summary>
        public string? ExternalId { get; init; }
    }

    /// <summary>Un événement prêt à partir (avant hachage).</summary>
    public sealed record MetaServerEvent
    {
        public string EventName { get; init; } = "";
        /// <summary>Même valeur que l'eventID du pixel navigateur : c'est elle qui permet à Meta de dédoublonner.</summary>
        public string EventId { get; init; } = "";
        public DateTimeOffset EventTime { get; init; }
        public MetaVisitor Visitor { get; init; } = new();
        public MetaCustomer? Customer { get; init; }
        public decimal? Value { get; init; }
        public string Currency { get; init; } = "EUR";
        public IReadOnlyList<string> ContentIds { get; init; } = Array.Empty<string>();
        public int? NumItems { get; init; }
        public string? OrderId { get; init; }
    }

    /// <summary>
    /// Construit le JSON d'un événement de l'API Conversions (champ « data[] »). Pur : aucune entrée-sortie.
    /// Hachés (SHA-256) : em, ph, fn, ln, ct, zp, country, external_id. En clair, comme Meta l'exige :
    /// client_ip_address, client_user_agent, fbp, fbc. Un champ vide n'est jamais envoyé.
    /// </summary>
    public static class MetaCapiPayloadBuilder
    {
        private static readonly Regex EventIdPattern = new(@"^[A-Za-z0-9._:\-]{1,100}$", RegexOptions.CultureInvariant);
        private static readonly Regex ContentIdPattern = new(@"^[A-Za-z0-9._\-]{1,150}$", RegexOptions.CultureInvariant);
        private static readonly Regex FbCookiePattern = new(@"^fb\.[0-9]\.[0-9]{10,16}\.[A-Za-z0-9_\-\.]{1,500}$", RegexOptions.CultureInvariant);

        /// <summary>Segments de chemin des pages à jeton personnel (fiche pixel du 18/12) : jamais envoyés à Meta.</summary>
        private static readonly HashSet<string> TokenSegments = new(StringComparer.Ordinal)
        {
            "suivi", "avis", "desinscription", "paiement-test", "merci",
        };

        public static bool IsValidEventId(string? id) => id != null && EventIdPattern.IsMatch(id);
        public static bool IsValidContentId(string? id) => id != null && ContentIdPattern.IsMatch(id);
        /// <summary>Forme des cookies _fbp / _fbc posés par le pixel (fb.1.&lt;horodatage&gt;.&lt;valeur&gt;).</summary>
        public static bool IsValidFbCookie(string? v) => v != null && FbCookiePattern.IsMatch(v);

        public static JsonObject Build(MetaServerEvent e)
        {
            if (!IsValidEventId(e.EventId)) throw new ArgumentException("event_id invalide", nameof(e));

            var user = new JsonObject();
            var c = e.Customer;
            if (c != null)
            {
                AddHashed(user, "em", MetaCapiHashing.NormalizeEmail(c.Email));
                AddHashed(user, "ph", MetaCapiHashing.NormalizePhone(c.Phone, c.CountryIso2));
                AddHashed(user, "fn", MetaCapiHashing.NormalizeName(c.FirstName));
                AddHashed(user, "ln", MetaCapiHashing.NormalizeName(c.LastName));
                AddHashed(user, "ct", MetaCapiHashing.NormalizeName(c.City));
                AddHashed(user, "zp", MetaCapiHashing.NormalizeZip(c.Zip));
                AddHashed(user, "country", MetaCapiHashing.NormalizeCountry(c.CountryIso2));
                AddHashed(user, "external_id", string.IsNullOrWhiteSpace(c.ExternalId) ? null : c.ExternalId.Trim().ToLowerInvariant());
            }
            var v = e.Visitor;
            if (!string.IsNullOrWhiteSpace(v.ClientIp)) user["client_ip_address"] = v.ClientIp.Trim();
            if (!string.IsNullOrWhiteSpace(v.UserAgent)) user["client_user_agent"] = v.UserAgent;
            if (IsValidFbCookie(v.Fbp)) user["fbp"] = v.Fbp;
            if (IsValidFbCookie(v.Fbc)) user["fbc"] = v.Fbc;

            var custom = new JsonObject { ["currency"] = e.Currency };
            if (e.Value.HasValue) custom["value"] = Math.Round(e.Value.Value, 2);
            var ids = e.ContentIds.Where(IsValidContentId).Distinct().Take(50).ToList();
            if (ids.Count > 0)
            {
                var arr = new JsonArray();
                foreach (var id in ids) arr.Add(id);
                custom["content_ids"] = arr;
                custom["content_type"] = "product";
            }
            if (e.NumItems.HasValue) custom["num_items"] = e.NumItems.Value;
            if (!string.IsNullOrWhiteSpace(e.OrderId)) custom["order_id"] = e.OrderId;

            var o = new JsonObject
            {
                ["event_name"] = e.EventName,
                ["event_time"] = e.EventTime.ToUnixTimeSeconds(),
                ["event_id"] = e.EventId,
                ["action_source"] = "website",
            };
            if (!string.IsNullOrWhiteSpace(v.SourceUrl)) o["event_source_url"] = v.SourceUrl;
            o["user_data"] = user;
            o["custom_data"] = custom;
            return o;
        }

        private static void AddHashed(JsonObject user, string key, string? normalized)
        {
            var h = MetaCapiHashing.Sha256(normalized);
            if (h != null) user[key] = new JsonArray(h);
        }

        /// <summary>
        /// Adresse de la page sans requête ni ancre (les liens à jeton, ex. /commande/merci?jeton=…, ne doivent
        /// jamais partir chez Meta) et seulement sur l'un des hôtes autorisés ; sinon null.
        /// </summary>
        public static string? CleanSourceUrl(string? url, IEnumerable<string> allowedHosts)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return null;
            if (u.Scheme != Uri.UriSchemeHttps) return null;
            if (!allowedHosts.Any(h => string.Equals(h, u.Host, StringComparison.OrdinalIgnoreCase))) return null;
            var host = u.Host.ToLowerInvariant();
            // Pages à jeton personnel dans le CHEMIN (/suivi/:jeton, /avis/:jeton…), toutes langues : racine seule.
            var segments = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(s => TokenSegments.Contains(s.ToLowerInvariant()))) return $"https://{host}/";
            return $"https://{host}{u.AbsolutePath}";
        }
    }
}
