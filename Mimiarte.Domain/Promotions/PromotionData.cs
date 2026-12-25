namespace Mimiarte.Domain.Promotions
{
    /// <summary>Texte alternatif et lien d'un visuel pour une langue (fr, en, de…). Vide = repli sur le français.</summary>
    public sealed record PromoVisualText(string? Alt, string? Link);

    /// <summary>Visuel promo complet (admin · Promotions › Visuels de l'accueil).</summary>
    public sealed class PromoVisualData
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;          // titre interne, jamais affiché au public
        public string MediaKind { get; set; } = "image";           // image | video
        public string? DesktopUrl { get; set; }                     // image ou vidéo ordinateur
        public string? MobileUrl { get; set; }                      // image ou vidéo téléphone (null = recadrage de la version ordinateur)
        public string? PosterUrl { get; set; }                      // image d'affiche de la vidéo (ordinateur)
        public string? MobilePosterUrl { get; set; }                // image d'affiche de la vidéo (téléphone)
        public int? Width { get; set; }
        public int? Height { get; set; }
        public int? MobileWidth { get; set; }
        public int? MobileHeight { get; set; }
        public Dictionary<string, PromoVisualText> Texts { get; set; } = new();
        public DateTime? StartsAtUtc { get; set; }
        public DateTime? EndsAtUtc { get; set; }
        public bool IsShown { get; set; }                           // « Afficher à la place » (un seul à la fois)
        public bool IsVisible { get; set; } = true;                 // « Rendre invisible » sans le retirer
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }

        public PromoVisual ToRule() => new(Id, IsShown, IsVisible, StartsAtUtc, EndsAtUtc);
    }

    /// <summary>Historique des promotions : qui, quand, quoi.</summary>
    public sealed record PromoEvent(DateTime AtUtc, string By, string Entity, int EntityId, string Action, string? Details);

    /// <summary>Stockage des promotions (tables promo_* et price_history, migration AddPromotions).</summary>
    public interface IPromotionStore
    {
        Task<IReadOnlyList<PromoVisualData>> ListVisualsAsync(CancellationToken ct = default);
        Task<PromoVisualData?> GetVisualAsync(int id, CancellationToken ct = default);
        Task<PromoVisualData> SaveVisualAsync(PromoVisualData visual, CancellationToken ct = default);
        Task<bool> DeleteVisualAsync(int id, CancellationToken ct = default);
        /// <summary>Un seul visuel affiché : id = celui-ci (les autres retirés dans la même transaction), null = tous retirés.</summary>
        Task ShowVisualAsync(int? id, CancellationToken ct = default);

        Task<IReadOnlyList<PromoOffer>> ListOffersAsync(CancellationToken ct = default);
        Task<PromoOffer?> GetOfferAsync(int id, CancellationToken ct = default);
        Task<PromoOffer> SaveOfferAsync(PromoOffer offer, CancellationToken ct = default);
        Task<bool> DeleteOfferAsync(int id, CancellationToken ct = default);

        Task AddEventAsync(PromoEvent e, CancellationToken ct = default);
        Task<IReadOnlyList<PromoEvent>> ListEventsAsync(int limit, CancellationToken ct = default);
        /// <summary>Historique par pages (le plus récent d'abord) et nombre total de lignes.</summary>
        Task<(IReadOnlyList<PromoEvent> Items, int Total)> PageEventsAsync(int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
        /// <summary>Vide l'historique ; renvoie le nombre de lignes supprimées.</summary>
        Task<int> ClearEventsAsync(CancellationToken ct = default) => throw new NotSupportedException();

        /// <summary>Historique des prix (changements seulement) des œuvres données, par variante « support|format|cadre|passe-partout ».</summary>
        Task<IReadOnlyDictionary<(int ArtworkId, string Variant), IReadOnlyList<PricePoint>>> PriceHistoryAsync(IReadOnlyCollection<int> artworkIds, CancellationToken ct = default);
        Task AddPricePointsAsync(IReadOnlyList<(int ArtworkId, string Variant, PricePoint Point)> points, CancellationToken ct = default);
    }

    /// <summary>Clé de variante de l'historique des prix.</summary>
    public static class PriceVariant
    {
        public static string Key(string support, string size, string frame, string? mat) => $"{support}|{size}|{frame}|{mat ?? string.Empty}";

        /// <summary>Relevés à ajouter : seulement les variantes nouvelles ou dont le prix a changé depuis le dernier relevé.</summary>
        public static IReadOnlyList<(string Variant, decimal Price)> Changes(IReadOnlyDictionary<string, decimal> last, IEnumerable<(string Variant, decimal Price)> current)
            => current.Where(c => !last.TryGetValue(c.Variant, out var p) || p != c.Price).ToList();

        /// <summary>
        /// Instants où une offre a pu changer le prix pratiqué dans ]fromUtc ; toUtc] (débuts, fins, activations de
        /// l'interrupteur), triés, puis toUtc lui-même en dernier. Une promotion de quelques heures y a ses deux bornes.
        /// </summary>
        public static IReadOnlyList<DateTime> Instants(IEnumerable<PromoOffer> offers, DateTime fromUtc, DateTime toUtc)
            => offers.SelectMany(o => new[] { o.StartsAtUtc, o.EndsAtUtc, o.ActivatedAtUtc })
                .OfType<DateTime>().Where(t => t > fromUtc && t < toUtc)
                .Append(toUtc).Distinct().OrderBy(t => t).ToList();

        /// <summary>Prochaine borne d'une offre allumée après nowUtc (début ou fin) : le relevé est planifié à cette heure exacte.</summary>
        public static DateTime? NextBoundary(IEnumerable<PromoOffer> offers, DateTime nowUtc)
            => offers.Where(o => o.Enabled).SelectMany(o => new[] { o.StartsAtUtc, o.EndsAtUtc })
                .OfType<DateTime>().Where(t => t > nowUtc).Select(t => (DateTime?)t).Min();

        /// <summary>
        /// Rejoue les instants dans l'ordre et rend les relevés à ajouter, datés de l'instant du changement.
        /// Jamais de réécriture du passé : rien n'est ajouté à un instant antérieur ou égal au dernier relevé d'une variante.
        /// Une variante encore jamais relevée ne l'est qu'au dernier instant (« maintenant ») : on n'invente pas de prix passé.
        /// </summary>
        public static IReadOnlyList<(string Variant, PricePoint Point)> Replay(
            IReadOnlyDictionary<string, PricePoint> last, IReadOnlyList<DateTime> instants,
            Func<DateTime, IEnumerable<(string Variant, decimal Price)>> pricesAt)
        {
            var current = new Dictionary<string, PricePoint>(last);
            var added = new List<(string, PricePoint)>();
            for (var i = 0; i < instants.Count; i++)
            {
                var t = instants[i];
                var isNow = i == instants.Count - 1;
                foreach (var (variant, price) in pricesAt(t))
                {
                    if (current.TryGetValue(variant, out var prev))
                    {
                        if (prev.AtUtc >= t || prev.Price == price) continue;
                    }
                    else if (!isNow) continue;
                    var point = new PricePoint(t, price);
                    current[variant] = point;
                    added.Add((variant, point));
                }
            }
            return added;
        }
    }
}
