using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;

namespace Mimiarte.Api.Seed
{
    /// <summary>
    /// Données de démonstration : la collection « Horizons » remplie de 5 vraies œuvres (images comprises),
    /// pour voir le site avec des données réelles. Activé seulement si DemoData:Horizons = true
    /// (appsettings.Development.json) ; ne fait rien si la collection contient déjà des œuvres.
    /// Les images (DemoData/horizons/*.webp) sont copiées dans le dossier de stockage public.
    /// </summary>
    public static class HorizonsDemoSeeder
    {
        private record Demo(string File, string Title, string Description, decimal Price, int Width, int Height, string Alt);

        private static readonly Demo[] Artworks =
        {
            new("lumiere-du-soir", "Lumière du soir",
                "Le soleil se couche sur une mer apaisée et l’or se dépose sur chaque vague. Une toile généreuse en matière, rehaussée de feuille d’or, qui apporte la chaleur d’une fin de journée d’été.",
                159m, 1800, 1344, "Coucher de soleil doré sur une mer calme, peinture texturée rehaussée d’or"),
            new("dunes-d-or", "Dunes d’or",
                "Une crête de sable qui s’étire sous un croissant de lune. Des courbes pures, une palette ocre et terracotta, et de fines touches d’or sur les arêtes des dunes.",
                179m, 1344, 1800, "Dunes de sable dorées au crépuscule sous un croissant de lune"),
            new("montagnes-de-brume", "Montagnes de brume",
                "Les sommets émergent de la brume au lever du jour. Une œuvre tout en profondeur et en silence, idéale pour une chambre ou un bureau apaisant.",
                149m, 1800, 1208, "Chaînes de montagnes dans la brume à l’aube, tons bleu-gris et or pâle"),
            new("rivage-secret", "Rivage secret",
                "Une crique méditerranéenne vue d’en haut : falaises ocre, pins parasols et eau turquoise. Une invitation directe à l’évasion.",
                169m, 1450, 1800, "Crique méditerranéenne aux falaises ocre et à l’eau turquoise"),
            new("le-grand-calme", "Le grand calme",
                "Un lac immobile au petit matin, un horizon très bas et un ciel immense. Une œuvre minimaliste qui clôt l’exposition comme une respiration.",
                199m, 1800, 1005, "Lac immobile au lever du jour, ciel rose pâle et doré, petite barque"),
        };

        public static async Task RunAsync(IServiceProvider services, IConfiguration config, ILogger logger)
        {
            if (!config.GetValue<bool>("DemoData:Horizons")) return;

            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MimiarteDatabaseContext>();
            var collection = await db.Collections.FirstOrDefaultAsync(c => c.Slug == "horizons");
            if (collection == null || await db.Artworks.AnyAsync(a => a.CollectionId == collection.Id)) return;

            var publicPath = config["Storage:PublicPath"];
            var requestPath = (config["Storage:PublicRequestPath"] ?? "/media").TrimEnd('/');
            var source = Path.Combine(AppContext.BaseDirectory, "DemoData", "horizons");
            if (string.IsNullOrWhiteSpace(publicPath) || !Directory.Exists(source))
            {
                logger.LogWarning("Démo Horizons ignorée : dossier de stockage ou images de démonstration introuvables.");
                return;
            }

            var target = Path.Combine(publicPath, "artworks");
            Directory.CreateDirectory(target);
            string Copy(string file, string folder)
            {
                var dir = Path.Combine(publicPath, folder);
                Directory.CreateDirectory(dir);
                var name = $"demo-horizons-{file}.webp";
                File.Copy(Path.Combine(source, $"{file}.webp"), Path.Combine(dir, name), overwrite: true);
                return $"{requestPath}/{folder}/{name}";
            }

            var now = DateTime.UtcNow;
            for (var i = 0; i < Artworks.Length; i++)
            {
                var d = Artworks[i];
                db.Artworks.Add(new Artwork
                {
                    CollectionId = collection.Id,
                    Slug = d.File,
                    Title = d.Title,
                    Description = d.Description,
                    Technique = null,
                    Price = d.Price,
                    IsPublished = true,
                    SortOrder = i + 1,
                    ImagePath = Copy(d.File, "artworks"),
                    ImageAlt = d.Alt,
                    ImageWidth = d.Width,
                    ImageHeight = d.Height,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }

            collection.Description ??= "Des paysages inspirants qui invitent à l’évasion et à la sérénité : couchers de soleil, dunes, montagnes et rivages, peints dans la matière et rehaussés d’or.";
            if (collection.CoverImagePath == null)
            {
                collection.CoverImagePath = Copy("lumiere-du-soir", "collections");
                collection.CoverAlt = Artworks[0].Alt;
            }

            await db.SaveChangesAsync();
            logger.LogInformation("Démo : {Count} œuvres ajoutées à la collection Horizons.", Artworks.Length);
        }
    }
}
