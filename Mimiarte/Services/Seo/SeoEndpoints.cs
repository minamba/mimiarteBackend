using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Mimiarte.Api.Services.Orders;

namespace Mimiarte.Api.Services.Seo
{
    /// <summary>
    /// Adresses du référencement : /robots.txt, /sitemap.xml (toutes les pages publiques dans les 7 langues) et la page
    /// HTML du site complétée par SeoPages pour chaque adresse (remplace l'ancien « MapFallbackToFile(index.html) »).
    /// </summary>
    public static class SeoEndpoints
    {
        private static readonly Regex TitleTag = new("<title>.*?</title>", RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex DescriptionTag = new("<meta\\s+name=\"description\"[^>]*>", RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex HtmlTag = new("<html[^>]*>", RegexOptions.Compiled);
        private static readonly object Gate = new();
        private static (string Path, DateTime Stamp, string Html)? _template;

        public static void MapSeo(this WebApplication app)
        {
            app.MapGet("/robots.txt", (SiteUrls urls) =>
                Results.Text(
                    "User-agent: *\n"
                    + "Disallow: /admin\n"
                    + "Disallow: /auth\n"
                    + "Disallow: /apercu-exposition\n"
                    + "Disallow: /api/\n"   // réponses JSON de l'Api : rien à indexer (les images /media restent autorisées)
                    + "Allow: /\n\n"
                    + $"Sitemap: {urls.Site}/sitemap.xml\n",
                    "text/plain; charset=utf-8"));

            app.MapGet("/sitemap.xml", async (SeoCatalog catalog, SeoPages pages, SiteUrls urls, CancellationToken ct) =>
            {
                var c = await catalog.GetAsync("fr", ct);
                var signals = await catalog.SignalsAsync(ct);
                return Results.Text(SitemapXml(c, signals, pages, urls), "application/xml; charset=utf-8");
            });

            app.MapFallback(async (HttpContext ctx, SeoPages pages, IWebHostEnvironment env, ILoggerFactory logs) =>
            {
                var path = ctx.Request.Path.Value ?? "/";
                // Fichier absent (script, image…) ou adresse de l'API inconnue : vraie 404, pas la page du site.
                if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/media/", StringComparison.OrdinalIgnoreCase)
                    || Path.HasExtension(path))
                    return Results.NotFound();

                var template = Template(env);
                if (template == null) return Results.NotFound();
                var (lang, rest) = SeoPages.Split(path);

                // L'admin et le retour de connexion : la page telle quelle, jamais indexée.
                if (rest.StartsWith("/admin", StringComparison.Ordinal) || rest.StartsWith("/auth", StringComparison.Ordinal))
                {
                    ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
                    return Results.Content(template, "text/html; charset=utf-8");
                }

                SeoPages.Page page;
                try { page = await pages.BuildAsync(lang, rest, ctx.RequestAborted); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Jamais de page cassée pour le visiteur : la page d'origine, sans les ajouts.
                    logs.CreateLogger("Seo").LogWarning(ex, "Référencement : page {Path} servie sans ses balises.", path);
                    return Results.Content(template, "text/html; charset=utf-8");
                }

                var html = HtmlTag.Replace(template, $"<html lang=\"{(lang == "zh" ? "zh-Hans" : lang)}\" dir=\"{(lang == "ar" ? "rtl" : "ltr")}\">", 1);
                html = TitleTag.Replace(html, string.Empty, 1);
                html = DescriptionTag.Replace(html, string.Empty, 1);
                html = html.Replace("</head>", pages.Head(page, lang, rest.Length > 1 ? rest.TrimEnd('/') : rest) + "</head>");
                html = html.Replace("<div id=\"root\"></div>", $"<div id=\"root\">{SeoPages.BodySnapshot(page)}</div>");
                ctx.Response.Headers.CacheControl = "no-cache";
                return Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8, page.Status);
            });
        }

        /// <summary>Plan du site : pages indexables dans les 7 langues (hreflang), dates de mise à jour et images (Google Images).</summary>
        public static string SitemapXml(SeoCatalog.Snapshot c, SeoCatalog.Signals signals, SeoPages pages, SiteUrls urls)
        {
            // Dates de mise à jour : celle de l'œuvre ; pour une liste, sa dernière œuvre publiée.
            var latest = c.Artworks.Max(a => a.PublishedAt);
            var news = c.Artworks.Where(a => a.PublishedAt >= DateTime.UtcNow.AddDays(-SeoPages.NewPeriodDays)).Max(a => a.PublishedAt);
            var none = Array.Empty<string>();
            var entries = new List<(string Url, DateTime? Modified, IReadOnlyList<string> Images)>
            {
                ("/", latest, none), ("/collections", latest, none), ("/expositions", null, none), ("/new", news ?? latest, none),
                ("/coups-de-coeur", null, none),
                ("/avis", null, none), ("/contact", null, none), ("/livraison", null, none),
                ("/legal/mentions-legales", null, none), ("/legal/cgv", null, none), ("/legal/confidentialite", null, none), ("/legal/cookies", null, none),
            };
            // Best-sellers seulement avec de vraies ventes (sinon la page renvoie vers les coups de cœur).
            if (signals.HasSales != false) entries.Add(("/best-sellers", null, none));
            foreach (var col in c.Collections)
            {
                var works = c.Artworks.Where(a => a.CollectionId == col.Id).ToList();
                var modified = works.Max(a => a.PublishedAt);
                var images = new[] { urls.Media(col.CoverImagePath) }.Concat(works.Select(a => urls.Media(a.ImagePath)))
                    .Where(u => u != null).Select(u => u!).Distinct().Take(1000).ToList();
                // Pages vides (aucune œuvre, exposition indisponible) : servies mais « noindex », donc hors du plan du site.
                if (SeoPages.Indexable(c, col, exhibition: false, signals)) entries.Add(($"/collections/{col.Slug}", modified, images));
                if (SeoPages.Indexable(c, col, exhibition: true, signals)) entries.Add(($"/expositions/{col.Slug}", modified, none));
            }
            entries.AddRange(c.Artworks.Select(a => ($"/artworks/{a.Slug}", a.PublishedAt,
                (IReadOnlyList<string>)(urls.Media(a.ImagePath) is { } img ? new[] { img } : none))));

            const string Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
            const string Xhtml = "http://www.w3.org/1999/xhtml";
            const string Image = "http://www.google.com/schemas/sitemap-image/1.1";
            var sb = new StringBuilder();
            using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, Encoding = Encoding.UTF8 }))
            {
                w.WriteStartDocument();
                w.WriteStartElement("urlset", Ns);
                w.WriteAttributeString("xmlns", "xhtml", null, Xhtml);
                w.WriteAttributeString("xmlns", "image", null, Image);
                foreach (var (rest, modified, images) in entries)
                    foreach (var lang in SeoPages.All)
                    {
                        w.WriteStartElement("url");
                        w.WriteElementString("loc", pages.Absolute(rest, lang));
                        if (modified != null) w.WriteElementString("lastmod", modified.Value.ToString("yyyy-MM-dd"));
                        foreach (var alt in SeoPages.All)
                        {
                            w.WriteStartElement("xhtml", "link", Xhtml);
                            w.WriteAttributeString("rel", "alternate");
                            w.WriteAttributeString("hreflang", SeoPages.Hreflang(alt));
                            w.WriteAttributeString("href", pages.Absolute(rest, alt));
                            w.WriteEndElement();
                        }
                        w.WriteStartElement("xhtml", "link", Xhtml);
                        w.WriteAttributeString("rel", "alternate");
                        w.WriteAttributeString("hreflang", "x-default");
                        w.WriteAttributeString("href", pages.Absolute(rest, "fr"));
                        w.WriteEndElement();
                        // Images de la page (Google Images) : l'œuvre, ou la couverture et les œuvres d'une collection.
                        foreach (var img in images)
                        {
                            w.WriteStartElement("image", "image", Image);
                            w.WriteElementString("image", "loc", Image, img);
                            w.WriteEndElement();
                        }
                        w.WriteEndElement();
                    }
                w.WriteEndElement();
            }
            // XmlWriter sur un StringBuilder annonce « utf-16 » : on corrige la déclaration.
            return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
        }

        /// <summary>wwwroot/index.html (le build React), relu seulement quand le fichier change (nouveau déploiement).</summary>
        private static string? Template(IWebHostEnvironment env)
        {
            var file = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "index.html");
            if (!File.Exists(file)) return null;
            var stamp = File.GetLastWriteTimeUtc(file);
            lock (Gate)
            {
                if (_template is { } t && t.Path == file && t.Stamp == stamp) return t.Html;
                var html = File.ReadAllText(file);
                _template = (file, stamp, html);
                return html;
            }
        }
    }
}
