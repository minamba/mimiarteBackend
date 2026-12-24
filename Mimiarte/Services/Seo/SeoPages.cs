using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Api.ViewModels;
using Mimiarte.I18n;

namespace Mimiarte.Api.Services.Seo
{
    /// <summary>
    /// RÉFÉRENCEMENT NATUREL (choix de l'utilisateur, 2026-12-16). Le site est une application React : sans aide, chaque
    /// adresse renvoie la même page vide, remplie ensuite par le navigateur. Ici, le serveur complète la page AVANT de
    /// l'envoyer, pour chaque adresse et dans chaque langue : titre, description, adresse de référence (canonical),
    /// versions dans les 7 langues (hreflang), aperçu de partage (Open Graph), données structurées (schema.org) et le
    /// contenu principal en texte (lisible par les moteurs qui n'exécutent pas JavaScript ; masqué dès que React démarre).
    /// Adresse inconnue → vraie erreur 404 ; pages privées (compte, panier…) → « noindex ».
    /// </summary>
    public class SeoPages
    {
        public static readonly string[] Prefixed = { "en", "de", "es", "it", "ar", "zh" };
        public static readonly string[] All = { "fr", "en", "de", "es", "it", "ar", "zh" };

        /// <summary>Pages privées ou sans intérêt pour un moteur : servies normalement, mais « noindex ».</summary>
        private static readonly string[] Private =
        {
            "/cart", "/commande", "/account", "/wishlist", "/search", "/suivi", "/desinscription",
        };

        /// <summary>Pages « bientôt disponibles » : servies, mais « noindex » (adresse exacte seulement).</summary>
        private static readonly string[] PrivateExact = { "/about", "/artworks" };

        private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly SeoCatalog _catalog;
        private readonly SiteUrls _urls;

        public SeoPages(SeoCatalog catalog, SiteUrls urls)
        {
            _catalog = catalog;
            _urls = urls;
        }

        /// <summary>Ce qui est ajouté à la page HTML pour une adresse.</summary>
        public record Page(int Status, bool Index, string Title, string Description, string? Image, string? ImageAlt, string OgType,
            string Body, IReadOnlyList<object> JsonLd, string? Price = null, string? OgTitle = null, string? OgDescription = null,
            HeroImage? Hero = null);

        /// <summary>
        /// Image principale d'une fiche d'œuvre (image LCP), annoncée dès le HTML par &lt;link rel="preload"&gt; (tâche
        /// 20261223-1240) : le navigateur la télécharge sans attendre le JavaScript ni la réponse de l'Api.
        /// Href, SrcSet et Sizes sont EXACTEMENT ceux de l'&lt;img&gt; de la fiche (front : FramedArt, mediaUrl, thumbnailSrcSet,
        /// PDP_SIZES) : sinon le navigateur choisirait un autre fichier et téléchargerait l'image deux fois.
        /// </summary>
        public record HeroImage(string Href, string? SrcSet, string? Sizes);

        /// <summary>
        /// Largeur affichée du tableau sur la fiche : COPIE de PDP_SIZES (art_ia/src/lib/images/media.js). Les deux doivent
        /// rester identiques (tests des deux côtés sur la même valeur littérale).
        /// </summary>
        public const string PdpSizes = "(max-width: 720px) 68vw, (max-width: 1120px) 34vw, (max-width: 1560px) 37vw, 580px";

        /// <summary>
        /// Même srcset que le site (front : thumbnailSrcSet) : vignettes 400 / 800 / 1200 par largeur croissante, puis
        /// l'original s'il est plus large que la plus grande. Adresses relatives (/media/…), comme le site en production.
        /// Aucune vignette : null (l'image garde son seul src).
        /// </summary>
        public static string? ThumbnailSrcSet(IEnumerable<ThumbnailViewModel>? thumbnails, string? imagePath, int? imageWidth)
        {
            var list = (thumbnails ?? Enumerable.Empty<ThumbnailViewModel>())
                .Where(t => !string.IsNullOrEmpty(t.Url) && t.Width > 0).OrderBy(t => t.Width).ToList();
            if (list.Count == 0) return null;
            var parts = list.Select(t => $"{t.Url} {t.Width}w").ToList();
            if (!string.IsNullOrEmpty(imagePath) && imageWidth > list[^1].Width) parts.Add($"{imagePath} {imageWidth}w");
            return string.Join(", ", parts);
        }

        /// <summary>Image principale de la fiche (null sans image).</summary>
        public static HeroImage? Hero(ArtworkViewModel art)
        {
            if (string.IsNullOrWhiteSpace(art.ImagePath)) return null;
            var srcSet = ThumbnailSrcSet(art.ImageThumbnails, art.ImagePath, art.ImageWidth);
            return new HeroImage(art.ImagePath, srcSet, srcSet == null ? null : PdpSizes);
        }

        /// <summary>
        /// Image de partage du site (choix de l'utilisateur, 2026-12-16 : « aperçu.png », réduite en 1200 × 630 pour les
        /// réseaux) : toutes les pages, sauf une œuvre (sa propre image) et une collection qui a sa couverture.
        /// </summary>
        public const string ShareImagePath = "/og-image.jpg";

        /// <summary>« /en/artworks/x » → ("en", "/artworks/x") ; « /artworks/x » → ("fr", "/artworks/x").</summary>
        public static (string Lang, string Path) Split(string path)
        {
            var p = string.IsNullOrEmpty(path) ? "/" : path;
            foreach (var l in Prefixed)
                if (p == "/" + l || p.StartsWith("/" + l + "/", StringComparison.Ordinal))
                    return (l, p.Length == l.Length + 1 ? "/" : p[(l.Length + 1)..]);
            return ("fr", p);
        }

        /// <summary>Chemin dans une langue : le français à la racine, les autres sous leur préfixe.</summary>
        public static string Localize(string rest, string lang) => lang == "fr" ? rest : rest == "/" ? "/" + lang : "/" + lang + rest;

        public string Absolute(string rest, string lang) => _urls.Site + Localize(rest, lang);

        public async Task<Page> BuildAsync(string lang, string rest, CancellationToken ct)
        {
            var path = rest.Length > 1 ? rest.TrimEnd('/') : rest;
            string T(string key, params (string, object?)[] vars) => Texts.T(lang, key, vars);
            if (Private.Any(p => path == p || path.StartsWith(p + "/", StringComparison.Ordinal)) || PrivateExact.Contains(path)
                || path.StartsWith("/avis/", StringComparison.Ordinal))
                return Simple(200, false, T("Mimiarte"), DefaultDescription(lang));

            var catalog = await _catalog.GetAsync(lang, ct);
            var signals = await _catalog.SignalsAsync(ct);
            var segments = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            return segments switch
            {
                [] => Home(lang, catalog),
                ["collections"] => CollectionsIndex(lang, catalog, "/collections", T("Toutes les collections"),
                    T("Toutes les collections de la galerie Mimiarte : tirages d’art et tableaux encadrés, imprimés et encadrés à la commande en atelier européen.")),
                ["expositions"] => CollectionsIndex(lang, catalog, "/expositions", T("Expositions"),
                    T("Visitez les expositions virtuelles de Mimiarte : chaque collection présentée dans une salle en 3D.")),
                ["collections", var slug] => Collection(lang, catalog, slug, exhibition: false, signals),
                ["expositions", var slug] => Collection(lang, catalog, slug, exhibition: true, signals),
                ["artworks", var slug] => await ArtworkAsync(lang, catalog, slug, ct),
                ["new"] => Listing(lang, catalog, T("Nouveautés"),
                    T("Les dernières œuvres arrivées dans la galerie Mimiarte, en tirage d’art ou sur toile, encadrées à la commande."),
                    NewArtworks(catalog)),
                // Sans vraies ventes, le site renvoie /best-sellers vers /coups-de-coeur : page servie mais pas indexée.
                ["best-sellers"] => NoIndexIf(signals.HasSales == false, Listing(lang, catalog, T("Best-sellers"),
                    T("Les œuvres préférées des clients de Mimiarte : tirages d’art et tableaux encadrés fabriqués à la demande."),
                    catalog.Artworks.OrderByDescending(a => a.IsFeatured).ThenBy(a => a.SortOrder ?? int.MaxValue).Take(24))),
                // Coups de cœur (page du site depuis le 19/12/2026) : les œuvres marquées « coup de cœur », les plus
                // récentes d'abord ; sans sélection de l'équipe, les 8 plus récentes (même règle que le site).
                ["coups-de-coeur"] => Listing(lang, catalog, T("Nos coups de cœur"),
                    T("Les œuvres que la galerie Mimiarte aime particulièrement en ce moment : tirages d’art et toiles, encadrés à la commande."),
                    catalog.Artworks.Any(a => a.IsFeatured)
                        ? catalog.Artworks.Where(a => a.IsFeatured).OrderByDescending(a => a.PublishedAt ?? DateTime.MinValue)
                        : catalog.Artworks.OrderByDescending(a => a.PublishedAt ?? DateTime.MinValue).Take(8)),
                ["avis"] => Simple(200, true, T("Avis clients"), T("Les avis vérifiés des clients de Mimiarte, déposés après la livraison de leur œuvre."),
                    Heading(T("Avis clients"), T("Les avis vérifiés des clients de Mimiarte, déposés après la livraison de leur œuvre."))),
                ["contact"] => Simple(200, true, T("Contact"), T("Une question sur une œuvre ou une commande ? Écrivez à l’équipe Mimiarte : réponse sous 48 heures ouvrées."),
                    Heading(T("Contact"), T("Une question sur une œuvre ou une commande ? Écrivez à l’équipe Mimiarte : réponse sous 48 heures ouvrées."))),
                // B011 (24/12/2026) : la page publique /livraison (frais et délais par pays) était servie en 404 « noindex ».
                ["livraison"] => Simple(200, true, T("Livraison internationale"), DeliveryDescription(lang),
                    Heading(T("Livraison internationale"), DeliveryDescription(lang))),
                ["legal", var page] when LegalTitle(lang, page) is { } title =>
                    Simple(200, true, title, T("{title} du site Mimiarte, galerie d’art en ligne.", ("title", title)), Heading(title, null)),
                _ => Simple(404, false, T("Page introuvable"), DefaultDescription(lang)),
            };
        }

        // ------------------------------------------------------------------ pages

        private Page Home(string lang, SeoCatalog.Snapshot c)
        {
            string T(string k) => Texts.T(lang, k);
            var title = T("Mimiarte — Galerie d’art en ligne : tirages d’art et tableaux encadrés");
            var body = new StringBuilder()
                .Append(Heading(T("Mimiarte, galerie d’art en ligne"), DefaultDescription(lang)))
                .Append(Section(T("Collections"), c.Collections.Select(x => (Href(lang, $"/collections/{x.Slug}"), x.Name ?? x.Slug!))))
                .Append(Section(T("Nouveautés"), c.Artworks.OrderByDescending(a => a.PublishedAt ?? DateTime.MinValue).Take(12)
                    .Select(a => (Href(lang, $"/artworks/{a.Slug}"), a.Title ?? a.Slug!))))
                .ToString();
            var site = _urls.Site;
            var jsonLd = new List<object>
            {
                new Dictionary<string, object?>
                {
                    ["@context"] = "https://schema.org", ["@type"] = "Organization", ["name"] = "Mimiarte", ["url"] = site,
                    ["logo"] = $"{site}/logo512.png",
                },
                new Dictionary<string, object?>
                {
                    ["@context"] = "https://schema.org", ["@type"] = "WebSite", ["name"] = "Mimiarte", ["url"] = Absolute("/", lang),
                    ["inLanguage"] = Hreflang(lang),
                },
            };
            return new Page(200, true, title, DefaultDescription(lang), null, null, "website", body, jsonLd,
                OgTitle: T("Mimiarte — L’art d’exception pour des intérieurs uniques"),
                OgDescription: T("Des tableaux contemporains choisis avec soin, imprimés et encadrés pour vous, livrés prêts à accrocher. Livraison suivie offerte."));
        }

        private Page CollectionsIndex(string lang, SeoCatalog.Snapshot c, string basePath, string title, string description)
        {
            var body = Heading(title, description)
                + "<ul>" + string.Concat(c.Collections.Select(x =>
                    $"<li><a href=\"{E(Href(lang, $"{basePath}/{x.Slug}"))}\">{E(x.Name ?? x.Slug)}</a>{(string.IsNullOrWhiteSpace(x.Description) ? "" : " — " + E(x.Description))}</li>")) + "</ul>";
            return new Page(200, true, $"{title} · Mimiarte", description, null, null, "website", body,
                new List<object> { Breadcrumb(lang, (Texts.T(lang, "Accueil"), "/"), (title, basePath)) });
        }

        private static Page NoIndexIf(bool condition, Page page) => condition ? page with { Index = false } : page;

        // Nouveautés : comme le site, uniquement les œuvres publiées ces 60 derniers jours (plus récentes d'abord).
        public const int NewPeriodDays = 60;
        private static IEnumerable<ArtworkViewModel> NewArtworks(SeoCatalog.Snapshot c) => c.Artworks
            .Where(a => a.PublishedAt >= DateTime.UtcNow.AddDays(-NewPeriodDays))
            .OrderByDescending(a => a.PublishedAt ?? DateTime.MinValue).Take(60);

        /// <summary>Une collection sans œuvre publiée, ou une exposition indisponible, est servie mais pas indexée (page vide).</summary>
        public static bool Indexable(SeoCatalog.Snapshot c, CollectionViewModel col, bool exhibition, SeoCatalog.Signals? signals)
            => c.Artworks.Any(a => a.CollectionId == col.Id)
                && (!exhibition || signals?.ExhibitionSlugs == null || signals.ExhibitionSlugs.Contains(col.Slug!));

        private Page Collection(string lang, SeoCatalog.Snapshot c, string slug, bool exhibition, SeoCatalog.Signals? signals = null)
        {
            var col = c.Collections.FirstOrDefault(x => string.Equals(x.Slug, slug, StringComparison.OrdinalIgnoreCase));
            if (col == null) return Simple(404, false, Texts.T(lang, "Page introuvable"), DefaultDescription(lang));
            var name = col.Name ?? col.Slug!;
            var works = c.Artworks.Where(a => a.CollectionId == col.Id).ToList();
            var indexable = Indexable(c, col, exhibition, signals);
            var title = exhibition ? Texts.T(lang, "Exposition {name}", ("name", name)) : Texts.T(lang, "Collection {name}", ("name", name));
            var description = Clip(!string.IsNullOrWhiteSpace(col.Description) ? col.Description!
                : Texts.T(lang, "Collection {name} : tirages d’art et tableaux encadrés fabriqués à la demande.", ("name", name)));
            var body = Heading(title, col.Description)
                + Section(Texts.T(lang, "Œuvres"), works.Select(a => (Href(lang, $"/artworks/{a.Slug}"), a.Title ?? a.Slug!)));
            var basePath = exhibition ? "/expositions" : "/collections";
            var list = new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org", ["@type"] = "CollectionPage", ["name"] = title, ["description"] = description,
                ["url"] = Absolute($"{basePath}/{col.Slug}", lang), ["inLanguage"] = Hreflang(lang),
                ["mainEntity"] = new Dictionary<string, object?>
                {
                    ["@type"] = "ItemList",
                    ["itemListElement"] = works.Select((a, i) => new Dictionary<string, object?>
                    {
                        ["@type"] = "ListItem", ["position"] = i + 1, ["url"] = Absolute($"/artworks/{a.Slug}", lang), ["name"] = a.Title,
                    }).ToList(),
                },
            };
            var crumbs = Breadcrumb(lang, (Texts.T(lang, "Accueil"), "/"),
                (exhibition ? Texts.T(lang, "Expositions") : Texts.T(lang, "Collections"), basePath), (name, $"{basePath}/{col.Slug}"));
            return new Page(200, indexable, $"{title} · Mimiarte", description, _urls.Media(col.CoverImagePath), col.CoverAlt ?? name, "website", body,
                new List<object> { list, crumbs });
        }

        private async Task<Page> ArtworkAsync(string lang, SeoCatalog.Snapshot c, string slug, CancellationToken ct)
        {
            var art = c.Artworks.FirstOrDefault(a => string.Equals(a.Slug, slug, StringComparison.OrdinalIgnoreCase));
            if (art == null) return Simple(404, false, Texts.T(lang, "Page introuvable"), DefaultDescription(lang));
            var title = art.Title ?? art.Slug!;
            var collection = art.CollectionName;
            var description = Clip(!string.IsNullOrWhiteSpace(art.Description) ? art.Description!
                : Texts.T(lang, "{title} : tirage d’art ou toile, encadré et fabriqué à la demande par Mimiarte.", ("title", title)));
            var image = _urls.Media(art.ImagePath);
            var hero = Hero(art);
            var url = Absolute($"/artworks/{art.Slug}", lang);
            // « À partir de » et lowPrice : plus petit prix réellement proposé (FromPrice, même calcul que l'offre), jamais le prix de base.
            var price = art.FromPrice?.ToString("0.00", CultureInfo.InvariantCulture);

            var product = new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org", ["@type"] = "Product", ["name"] = title, ["description"] = art.Description ?? description,
                ["url"] = url, ["sku"] = art.Slug, ["brand"] = new Dictionary<string, object?> { ["@type"] = "Brand", ["name"] = "Mimiarte" },
                ["category"] = Texts.T(lang, "Tirages d’art et tableaux"),
            };
            if (image != null) product["image"] = image;
            if (price != null)
                product["offers"] = new Dictionary<string, object?>
                {
                    ["@type"] = "AggregateOffer", ["priceCurrency"] = "EUR", ["lowPrice"] = price,
                    ["availability"] = "https://schema.org/InStock", ["url"] = url,
                    // Livraison offerte en France (seul tarif de livraison annoncé sur le site).
                    ["shippingDetails"] = new Dictionary<string, object?>
                    {
                        ["@type"] = "OfferShippingDetails",
                        ["shippingRate"] = new Dictionary<string, object?> { ["@type"] = "MonetaryAmount", ["value"] = "0", ["currency"] = "EUR" },
                        ["shippingDestination"] = new Dictionary<string, object?> { ["@type"] = "DefinedRegion", ["addressCountry"] = "FR" },
                    },
                };
            // Avis : uniquement de vrais avis publiés (rien d'inventé).
            var reviews = await _catalog.ReviewsAsync(art.Id, ct);
            if (reviews.Summary.Count > 0)
            {
                product["aggregateRating"] = new Dictionary<string, object?>
                {
                    ["@type"] = "AggregateRating", ["ratingValue"] = Math.Round(reviews.Summary.Average, 1), ["reviewCount"] = reviews.Summary.Count,
                    ["bestRating"] = 5, ["worstRating"] = 1,
                };
                product["review"] = reviews.Items.Select(r => new Dictionary<string, object?>
                {
                    ["@type"] = "Review", ["author"] = new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = r.AuthorDisplay },
                    ["datePublished"] = (r.PublishedAt ?? r.CreatedAt).ToString("yyyy-MM-dd"), ["name"] = r.Title, ["reviewBody"] = r.Body,
                    ["reviewRating"] = new Dictionary<string, object?> { ["@type"] = "Rating", ["ratingValue"] = r.Rating, ["bestRating"] = 5, ["worstRating"] = 1 },
                }).ToList();
            }

            var body = new StringBuilder()
                .Append($"<h1>{E(title)}</h1>")
                .Append(collection != null && art.CollectionSlug != null
                    ? $"<p><a href=\"{E(Href(lang, $"/collections/{art.CollectionSlug}"))}\">{E(Texts.T(lang, "Collection {name}", ("name", collection)))}</a></p>" : "")
                // Même fichier que l'image de la fiche (et que le preload) : cette <img> est téléchargée même masquée
                // (.js .seo-snap { display: none }) ; avant, c'était l'original pleine taille EN PLUS de la vignette.
                .Append(hero != null ? $"<img src=\"{E(hero.Href)}\"{(hero.SrcSet != null ? $" srcset=\"{E(hero.SrcSet)}\" sizes=\"{E(hero.Sizes)}\"" : "")} alt=\"{E(art.ImageAlt ?? title)}\" width=\"{art.ImageWidth}\" height=\"{art.ImageHeight}\">" : "")
                .Append(string.IsNullOrWhiteSpace(art.Description) ? "" : $"<p>{E(art.Description)}</p>")
                .Append(art.FromPrice != null ? $"<p>{E(Texts.T(lang, "À partir de {price}", ("price", OrderEmails.Money((long)Math.Round(art.FromPrice.Value * 100), "EUR", lang))))}</p>" : "")
                .Append(Section(Texts.T(lang, "Dans la même collection"), c.Artworks.Where(a => a.CollectionId == art.CollectionId && a.Id != art.Id)
                    .Take(8).Select(a => (Href(lang, $"/artworks/{a.Slug}"), a.Title ?? a.Slug!))))
                .ToString();
            var crumbs = collection != null && art.CollectionSlug != null
                ? Breadcrumb(lang, (Texts.T(lang, "Accueil"), "/"), (Texts.T(lang, "Collections"), "/collections"),
                    (collection, $"/collections/{art.CollectionSlug}"), (title, $"/artworks/{art.Slug}"))
                : Breadcrumb(lang, (Texts.T(lang, "Accueil"), "/"), (title, $"/artworks/{art.Slug}"));
            var pageTitle = collection != null ? $"{title} — {Texts.T(lang, "Collection {name}", ("name", collection))} · Mimiarte" : $"{title} · Mimiarte";
            return new Page(200, true, pageTitle, description, image, art.ImageAlt ?? title, "product", body, new List<object> { product, crumbs }, price,
                Hero: hero);
        }

        private Page Listing(string lang, SeoCatalog.Snapshot c, string title, string description, IEnumerable<ArtworkViewModel> works)
        {
            var list = works.ToList();
            var body = Heading(title, description) + Section(null, list.Select(a => (Href(lang, $"/artworks/{a.Slug}"), a.Title ?? a.Slug!)));
            return new Page(200, true, $"{title} · Mimiarte", description, null, null, "website", body, Array.Empty<object>());
        }

        private Page Simple(int status, bool index, string title, string description, string? body = null)
            => new(status, index, title == "Mimiarte" ? title : $"{title} · Mimiarte", description, null, null, "website", body ?? Heading(title, null), Array.Empty<object>());

        // ------------------------------------------------------------------ rendu HTML

        /// <summary>Balises ajoutées dans &lt;head&gt; (marquées data-seo : le site les remplace en naviguant).</summary>
        public string Head(Page p, string lang, string rest)
        {
            var sb = new StringBuilder();
            // En premier : l'image LCP de la fiche, priorité haute (imagesrcset/imagesizes = ceux de l'<img> de la page).
            if (p.Hero is { } hero)
                sb.Append($"<link rel=\"preload\" as=\"image\" href=\"{E(hero.Href)}\"")
                  .Append(hero.SrcSet != null ? $" imagesrcset=\"{E(hero.SrcSet)}\" imagesizes=\"{E(hero.Sizes)}\"" : "")
                  .Append(" fetchpriority=\"high\" data-seo>");
            sb.Append($"<title data-seo>{E(p.Title)}</title>");
            sb.Append($"<meta name=\"description\" content=\"{E(p.Description)}\" data-seo>");
            if (!p.Index) { sb.Append("<meta name=\"robots\" content=\"noindex, follow\" data-seo>"); return sb.ToString(); }

            var canonical = Absolute(rest, lang);
            sb.Append($"<link rel=\"canonical\" href=\"{E(canonical)}\" data-seo>");
            foreach (var l in All) sb.Append($"<link rel=\"alternate\" hreflang=\"{Hreflang(l)}\" href=\"{E(Absolute(rest, l))}\" data-seo>");
            sb.Append($"<link rel=\"alternate\" hreflang=\"x-default\" href=\"{E(Absolute(rest, "fr"))}\" data-seo>");

            sb.Append($"<meta property=\"og:site_name\" content=\"Mimiarte\" data-seo>");
            sb.Append($"<meta property=\"og:type\" content=\"{p.OgType}\" data-seo>");
            sb.Append($"<meta property=\"og:title\" content=\"{E(p.OgTitle ?? p.Title)}\" data-seo>");
            sb.Append($"<meta property=\"og:description\" content=\"{E(p.OgDescription ?? p.Description)}\" data-seo>");
            sb.Append($"<meta property=\"og:url\" content=\"{E(canonical)}\" data-seo>");
            sb.Append($"<meta property=\"og:locale\" content=\"{OgLocale(lang)}\" data-seo>");
            foreach (var l in All.Where(l => l != lang)) sb.Append($"<meta property=\"og:locale:alternate\" content=\"{OgLocale(l)}\" data-seo>");
            if (p.Image != null)
            {
                sb.Append($"<meta property=\"og:image\" content=\"{E(p.Image)}\" data-seo>");
                if (p.ImageAlt != null) sb.Append($"<meta property=\"og:image:alt\" content=\"{E(p.ImageAlt)}\" data-seo>");
            }
            else
            {
                sb.Append($"<meta property=\"og:image\" content=\"{E(_urls.Site + ShareImagePath)}\" data-seo>");
                sb.Append("<meta property=\"og:image:type\" content=\"image/jpeg\" data-seo>");
                sb.Append("<meta property=\"og:image:width\" content=\"1200\" data-seo>");
                sb.Append("<meta property=\"og:image:height\" content=\"630\" data-seo>");
                sb.Append($"<meta property=\"og:image:alt\" content=\"{E(Texts.T(lang, "Mimiarte — L’art d’exception pour des intérieurs uniques"))}\" data-seo>");
            }
            if (p.Price != null)
            {
                sb.Append($"<meta property=\"product:price:amount\" content=\"{p.Price}\" data-seo>");
                sb.Append("<meta property=\"product:price:currency\" content=\"EUR\" data-seo>");
            }
            sb.Append("<meta name=\"twitter:card\" content=\"summary_large_image\" data-seo>");
            foreach (var j in p.JsonLd)
                sb.Append("<script type=\"application/ld+json\" data-seo>")
                  .Append(JsonSerializer.Serialize(j, Json).Replace("<", "\\u003c"))
                  .Append("</script>");
            return sb.ToString();
        }

        /// <summary>Contenu lisible sans JavaScript, placé dans #root (React le remplace au démarrage).</summary>
        public static string BodySnapshot(Page p) => $"<div class=\"seo-snap\">{p.Body}</div>";

        // ------------------------------------------------------------------ outils

        public static string Hreflang(string lang) => lang == "zh" ? "zh-Hans" : lang;

        private static string OgLocale(string lang) => lang switch
        {
            "en" => "en_GB", "de" => "de_DE", "es" => "es_ES", "it" => "it_IT", "ar" => "ar_AR", "zh" => "zh_CN", _ => "fr_FR",
        };

        public static string DefaultDescription(string lang)
            => Texts.T(lang, "Mimiarte, galerie d’art en ligne : tirages d’art et tableaux encadrés, imprimés et encadrés à la commande en atelier européen. Livraison suivie offerte.");

        /// <summary>Description de la page /livraison (B011) : clé de Shared/Locales, mêmes mentions de douane que le site.</summary>
        public static string DeliveryDescription(string lang)
            => Texts.T(lang, "Frais et délais de livraison de Mimiarte par pays : offerte dans l’Union européenne ; hors UE, droits de douane éventuels à la charge du destinataire.");

        private static string? LegalTitle(string lang, string slug) => slug switch
        {
            "mentions-legales" => Texts.T(lang, "Mentions légales"),
            "cgv" => Texts.T(lang, "Conditions générales de vente"),
            "confidentialite" => Texts.T(lang, "Politique de confidentialité"),
            "cookies" => Texts.T(lang, "Politique cookies"),
            _ => null,
        };

        private object Breadcrumb(string lang, params (string Name, string Path)[] items) => new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org", ["@type"] = "BreadcrumbList",
            ["itemListElement"] = items.Select((x, i) => new Dictionary<string, object?>
            {
                ["@type"] = "ListItem", ["position"] = i + 1, ["name"] = x.Name, ["item"] = Absolute(x.Path, lang),
            }).ToList(),
        };

        private static string Href(string lang, string rest) => Localize(rest, lang);

        private static string Heading(string title, string? text)
            => $"<h1>{E(title)}</h1>" + (string.IsNullOrWhiteSpace(text) ? "" : $"<p>{E(text)}</p>");

        private static string Section(string? title, IEnumerable<(string Href, string Label)> links)
        {
            var items = links.ToList();
            if (items.Count == 0) return string.Empty;
            return (title != null ? $"<h2>{E(title)}</h2>" : "")
                + "<ul>" + string.Concat(items.Select(l => $"<li><a href=\"{E(l.Href)}\">{E(l.Label)}</a></li>")) + "</ul>";
        }

        /// <summary>Description courte (~155 caractères, coupée sur un mot) pour les résultats de recherche.</summary>
        private static string Clip(string text)
        {
            var t = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (t.Length <= 160) return t;
            var cut = t[..157];
            var space = cut.LastIndexOf(' ');
            return (space > 100 ? cut[..space] : cut).TrimEnd(',', ';', ':', '.') + "…";
        }

        private static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
    }
}
