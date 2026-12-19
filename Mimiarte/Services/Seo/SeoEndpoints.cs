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
                    + "Allow: /\n\n"
                    + $"Sitemap: {urls.Site}/sitemap.xml\n",
                    "text/plain; charset=utf-8"));

            app.MapGet("/sitemap.xml", async (SeoCatalog catalog, SeoPages pages, CancellationToken ct) =>
            {
                var c = await catalog.GetAsync("fr", ct);
                var entries = new List<(string Url, DateTime? Modified)>
                {
                    ("/", null), ("/collections", null), ("/expositions", null), ("/new", null), ("/best-sellers", null), ("/coups-de-coeur", null),
                    ("/avis", null), ("/contact", null),
                    ("/legal/mentions-legales", null), ("/legal/cgv", null), ("/legal/confidentialite", null), ("/legal/cookies", null),
                };
                entries.AddRange(c.Collections.SelectMany(x => new[] { ($"/collections/{x.Slug}", (DateTime?)null), ($"/expositions/{x.Slug}", null) }));
                entries.AddRange(c.Artworks.Select(a => ($"/artworks/{a.Slug}", a.PublishedAt)));

                var sb = new StringBuilder();
                using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, Encoding = Encoding.UTF8 }))
                {
                    w.WriteStartDocument();
                    w.WriteStartElement("urlset", "http://www.sitemaps.org/schemas/sitemap/0.9");
                    w.WriteAttributeString("xmlns", "xhtml", null, "http://www.w3.org/1999/xhtml");
                    foreach (var (rest, modified) in entries)
                        foreach (var lang in SeoPages.All)
                        {
                            w.WriteStartElement("url");
                            w.WriteElementString("loc", pages.Absolute(rest, lang));
                            if (modified != null) w.WriteElementString("lastmod", modified.Value.ToString("yyyy-MM-dd"));
                            foreach (var alt in SeoPages.All)
                            {
                                w.WriteStartElement("xhtml", "link", "http://www.w3.org/1999/xhtml");
                                w.WriteAttributeString("rel", "alternate");
                                w.WriteAttributeString("hreflang", SeoPages.Hreflang(alt));
                                w.WriteAttributeString("href", pages.Absolute(rest, alt));
                                w.WriteEndElement();
                            }
                            w.WriteStartElement("xhtml", "link", "http://www.w3.org/1999/xhtml");
                            w.WriteAttributeString("rel", "alternate");
                            w.WriteAttributeString("hreflang", "x-default");
                            w.WriteAttributeString("href", pages.Absolute(rest, "fr"));
                            w.WriteEndElement();
                            w.WriteEndElement();
                        }
                    w.WriteEndElement();
                }
                // XmlWriter sur un StringBuilder annonce « utf-16 » : on corrige la déclaration.
                var xml = sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
                return Results.Text(xml, "application/xml; charset=utf-8");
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
