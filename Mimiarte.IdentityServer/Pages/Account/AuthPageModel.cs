using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>
    /// Base des pages du compte (connexion, inscription, mot de passe…) : même fond que la connexion
    /// (choisi dans l'admin), interdiction d'être affichées dans un cadre par un autre site, liens vers le site.
    /// </summary>
    public abstract class AuthPageModel : PageModel
    {
        protected AuthPageModel(IConfiguration config, LoginBackgroundProvider backgrounds)
        {
            Config = config;
            Backgrounds = backgrounds;
        }

        protected IConfiguration Config { get; }
        protected LoginBackgroundProvider Backgrounds { get; }

        /// <summary>Page d'origine (/connect/authorize…) où revenir après l'action. Toujours une URL locale.</summary>
        [BindProperty(SupportsGet = true)]
        public string? ReturnUrl { get; set; }

        public LoginBackground Background { get; private set; } = LoginBackgroundProvider.Default;

        /// <summary>Affichée dans l'éditeur d'images de l'admin (?apercu=1) : reçoit l'image non enregistrée.</summary>
        public bool IsPreview { get; private set; }

        /// <summary>Origines du site autorisées à afficher la page en aperçu (mêmes que le CORS).</summary>
        public string[] FrontOrigins { get; private set; } = Array.Empty<string>();

        /// <summary>Adresse du site (ex. https://mimiarte.com).</summary>
        public string FrontUrl => (Config["Frontend:Url"] ?? "/").TrimEnd('/');

        /// <summary>Connexion avec Google configurée (Authentication:Google:ClientId et ClientSecret présents).</summary>
        public bool GoogleEnabled => !string.IsNullOrWhiteSpace(Config["Authentication:Google:ClientId"])
                                     && !string.IsNullOrWhiteSpace(Config["Authentication:Google:ClientSecret"]);

        /// <summary>Lien vers une page du site, dans la langue courante (/en/…, /de/… ; le français à la racine).</summary>
        public string Front(string path) => FrontUrl + (Lang == Mimiarte.I18n.Texts.Default ? path : $"/{Lang}{(path == "/" ? string.Empty : path)}");

        // ------------------------------------------------------------------ langue (fr, en, de, es, it, ar, zh)
        private const string LangCookie = "mimiarte.lang";

        /// <summary>Langue des pages : ?lang=, sinon ui_locales de la demande de connexion du site, sinon le dernier choix, sinon le navigateur.</summary>
        public string Lang { get; private set; } = Mimiarte.I18n.Texts.Default;
        public bool IsRtl => Mimiarte.I18n.Texts.IsRtl(Lang);

        /// <summary>Texte traduit (le français est la clé) : @Model.T("Mot de passe oublié ?").</summary>
        public string T(string key, params (string Name, object? Value)[] vars) => Mimiarte.I18n.Texts.T(Lang, key, vars);

        private string ResolveLanguage()
        {
            var explicitLang = Request.Query["lang"].ToString();
            if (!string.IsNullOrWhiteSpace(explicitLang)) return Mimiarte.I18n.Texts.Normalize(explicitLang);
            // ui_locales est dans la demande OpenID Connect (ReturnUrl = /connect/authorize?…&ui_locales=de).
            var returnUrl = ReturnUrl ?? Request.Query["ReturnUrl"].ToString();
            var q = returnUrl?.IndexOf('?') ?? -1;
            if (q >= 0)
            {
                var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(returnUrl![q..]);
                if (query.TryGetValue("ui_locales", out var ui) && Mimiarte.I18n.Texts.FirstKnown(ui.ToString()) is { } fromUi) return fromUi;
            }
            if (Request.Query.TryGetValue("ui_locales", out var direct) && Mimiarte.I18n.Texts.FirstKnown(direct.ToString()) is { } d) return d;
            if (Request.Cookies.TryGetValue(LangCookie, out var saved) && Mimiarte.I18n.Texts.Languages.Contains(saved)) return saved!;
            return Mimiarte.I18n.Texts.FirstKnown(Request.Headers.AcceptLanguage.ToString()) ?? Mimiarte.I18n.Texts.Default;
        }

        /// <summary>URL locale sûre où revenir : ReturnUrl si elle est locale, sinon null.</summary>
        protected string? SafeReturnUrl => !string.IsNullOrEmpty(ReturnUrl) && Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : null;

        /// <summary>Retour après connexion / inscription : le flux OpenID Connect en cours, sinon l'espace client du site.</summary>
        protected IActionResult RedirectAfterSignIn()
            => SafeReturnUrl is { } local ? LocalRedirect(local) : Redirect(Front("/account"));   // espace client dans la langue courante

        /// <summary>Adresse publique du serveur d'identité (liens dans les e-mails).</summary>
        protected string PublicUrl(string pathAndQuery)
        {
            var issuer = Config["OpenIddict:Issuer"];
            var root = string.IsNullOrWhiteSpace(issuer) ? $"{Request.Scheme}://{Request.Host}{Request.PathBase}" : issuer.TrimEnd('/');
            return root + pathAndQuery;
        }

        public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
        {
            FrontOrigins = Config.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
            Lang = ResolveLanguage();
            ViewData["Lang"] = Lang;
            Response.Cookies.Append(LangCookie, Lang, new Microsoft.AspNetCore.Http.CookieOptions
            {
                HttpOnly = true, SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax, Secure = Request.IsHttps, Expires = DateTimeOffset.UtcNow.AddYears(1),
            });
            IsPreview = Request.Query["apercu"] == "1";
            Response.Headers["Content-Security-Policy"] = $"frame-ancestors 'self' {string.Join(' ', FrontOrigins)}";
            Response.Headers["Referrer-Policy"] = "no-referrer";   // les liens reçus par e-mail contiennent un jeton
            Background = await Backgrounds.GetAsync(HttpContext.RequestAborted);
            await next();
        }
    }
}
