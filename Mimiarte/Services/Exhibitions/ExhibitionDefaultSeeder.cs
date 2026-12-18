using System.Reflection;

namespace Mimiarte.Api.Services.Exhibitions
{
    /// <summary>
    /// Données de départ : L'Hémicycle (EXPO-DEFAUT-01) importé en BROUILLON s'il n'existe pas encore.
    /// Le JSON est embarqué dans l'Api (Exhibitions/exposition-defaut.json), jamais dans une migration.
    /// Idempotent : une exposition déjà présente (même code) n'est jamais réécrite ni publiée.
    /// Sans exposition publiée, GET api/exhibitions/collection/{slug} répond 404 : le site public ne change pas.
    /// </summary>
    public static class ExhibitionDefaultSeeder
    {
        public const string ResourceName = "Mimiarte.Exhibitions.exposition-defaut.json";

        public static string ReadEmbeddedJson()
        {
            using var stream = typeof(ExhibitionDefaultSeeder).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"Ressource {ResourceName} absente de l'assembly.");
            // UTF-8 explicite (fichier enregistré en UTF-8 sans BOM) : « L'Hémicycle » arrive accentué, jamais « Ã© ».
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        public static async Task RunAsync(IServiceProvider services, ILogger logger)
        {
            try
            {
                using var scope = services.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<ExhibitionService>();
                if (await service.EnsureDefaultAsync(ReadEmbeddedJson()))
                    logger.LogInformation("Exposition par défaut {Code} importée en brouillon.", ExhibitionService.DefaultCode);
            }
            catch (Exception ex)
            {
                // Jamais bloquant pour le démarrage du site : l'exposition reste simplement absente (404 public).
                logger.LogError(ex, "Import de l'exposition par défaut impossible.");
            }
        }
    }
}
