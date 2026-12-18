using Microsoft.Extensions.FileProviders;

namespace Mimiarte.Api.Services.Media
{
    /// <summary>Options du service des fichiers publics (/media), sorties de Program.cs pour être testées.</summary>
    public static class MediaStaticFiles
    {
        public static StaticFileOptions Options(string publicPath, string requestPath) => new()
        {
            FileProvider = new PhysicalFileProvider(publicPath),
            RequestPath = requestPath,
            // Images publiques : toujours lisibles par le site, même sans en-tête Origin.
            // Sinon, une image affichée d'abord dans une page (sans CORS) est mise en cache sans cet en-tête,
            // puis refusée quand l'exposition 3D (WebGL) la redemande en CORS : le tableau reste blanc.
            OnPrepareResponse = ctx =>
            {
                if (!ctx.Context.Response.Headers.ContainsKey("Access-Control-Allow-Origin"))
                    ctx.Context.Response.Headers["Access-Control-Allow-Origin"] = "*";
                // Cache long seulement pour les fichiers versionnés (vignettes, noms GUID) ; court sinon.
                ctx.Context.Response.Headers["Cache-Control"] = MediaCachePolicy.For(ctx.Context.Request.Path.Value, requestPath);
            },
        };
    }
}
