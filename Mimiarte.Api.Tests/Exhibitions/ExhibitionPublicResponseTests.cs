using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Mimiarte.Api.Controllers;
using Mimiarte.Api.Services.Exhibitions;
using Mimiarte.Api.Services.Translations;
using Mimiarte.Domain.Exhibitions;
using static Mimiarte.Api.Tests.Exhibitions.ExhibitionTestKit;

namespace Mimiarte.Api.Tests.Exhibitions
{
    /// <summary>
    /// Réserves d'Omar sur E1, vérifiées sur la RÉPONSE PUBLIQUE RÉELLE : le contrôleur appelé, puis le résultat écrit par
    /// le vrai formateur JSON de MVC (mêmes options par défaut que Program.cs) ; on lit les octets envoyés au visiteur.
    /// 1. aucune donnée interne ; 2. « L'Hémicycle » accentué, UTF-8 ; 3. 404 neutre et identique.
    /// </summary>
    public class ExhibitionPublicResponseTests
    {
        private sealed record HttpAnswer(int Status, byte[] Body, string? ContentType)
        {
            public string Raw => Encoding.UTF8.GetString(Body);
            public JsonNode Json => JsonNode.Parse(Body)!;
        }

        /// <summary>GET api/exhibitions/collection/{slug} en français, exécuté jusqu'aux octets de la réponse.</summary>
        private static async Task<HttpAnswer> GetPublicAsync(ExhibitionService service, string slug)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddControllers();
            // Visiteur en français : LocalizeAsync s'arrête avant toute lecture (aucune base, aucune traduction).
            services.AddSingleton(new TranslationService(null!, null!, null!, null!));
            await using var provider = services.BuildServiceProvider();

            var http = new DefaultHttpContext { RequestServices = provider };
            http.Request.Headers.AcceptLanguage = "fr";
            http.Response.Body = new MemoryStream();
            var controller = new ExhibitionsController(service) { ControllerContext = new ControllerContext { HttpContext = http } };

            var result = await controller.GetForCollection(slug);
            await result.ExecuteResultAsync(new ActionContext(http, new RouteData(), new ActionDescriptor()));
            return new HttpAnswer(http.Response.StatusCode, ((MemoryStream)http.Response.Body).ToArray(), http.Response.ContentType);
        }

        private static async Task<(ExhibitionTestKit Kit, int Id)> PublishedHemicycleAsync()
        {
            var kit = new ExhibitionTestKit();
            var id = await kit.ImportDefaultAsync();
            Assert.True((await kit.Service.PublishAsync(id, "test")).Ok);
            return (kit, id);
        }

        // ------------------------------------------------------------------ 1. aucune donnée interne

        private static readonly string[] Forbidden = { ".md", "min's", "min’s", "valider" };
        private static readonly Regex ForbiddenWords = new(
            @"\b(?:notes?|voir|" + string.Join("|", ExhibitionPublicFilter.TeamNames) + @")\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string WithoutAccents(string s)
            => new(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

        private static void AssertNothingInternal(string text, string what)
        {
            foreach (var variant in new[] { text, WithoutAccents(text) })
            {
                foreach (var f in Forbidden)
                    Assert.False(variant.Contains(f, StringComparison.OrdinalIgnoreCase), $"{what} contient « {f} »");
                var m = ForbiddenWords.Match(variant);
                Assert.False(m.Success, $"{what} contient « {m.Value} » : …{(m.Success ? variant.Substring(Math.Max(0, m.Index - 40), Math.Min(80, variant.Length - Math.Max(0, m.Index - 40))) : "")}…");
            }
        }

        [Fact]
        public async Task Reponse_publique_200_sans_note_ni_renvoi_ni_nom_d_agent_et_version_neutre()
        {
            var (kit, id) = await PublishedHemicycleAsync();
            var answer = await GetPublicAsync(kit.Service, "horizons");
            Assert.Equal(200, answer.Status);

            // Octets bruts (avec les échappements ', à… du formateur), puis texte décodé sans échappement.
            var raw = answer.Raw;
            var decoded = answer.Json.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            AssertNothingInternal(raw, "réponse brute");
            AssertNothingInternal(decoded, "réponse décodée");
            foreach (var escaped in new[] { "min\\u0027s", "min\\u2019s", "\\u00e0 valider", "\\u00c0 valider" })
                Assert.DoesNotContain(escaped, raw, StringComparison.OrdinalIgnoreCase);

            var exhibition = answer.Json["exhibition"]!;
            Assert.Equal("1.0.0", exhibition["configVersion"]!.GetValue<string>());
            Assert.Equal("1.0.0", exhibition["config"]!["version"]!.GetValue<string>());
            Assert.Null(exhibition["config"]!["visualReferences"]);
            Assert.NotNull(exhibition["config"]!["cameras"]);                       // le moteur a toujours ce qu'il lit
            Assert.Equal("CHAUX_GREGE", exhibition["settings"]!["plaster"]!.GetValue<string>());
            Assert.Equal(3, answer.Json["artworks"]!.AsArray().Count);

            // L'admin, lui, garde tout : version réelle et JSON complet (notes comprises), rien n'est changé en base.
            var admin = (await kit.Service.GetAsync(id)).Value!;
            Assert.StartsWith("0.1.0-concept", admin.ConfigVersion);
            Assert.Contains("Zakariya", admin.ConfigVersion);
            Assert.NotNull(admin.Config!["collectionId"]!["note"]);
            Assert.Equal(DefaultJson, kit.Repo.Rows[0].ConfigJson);
        }

        // ------------------------------------------------------------------ 2. titre accentué, UTF-8 de bout en bout

        [Fact]
        public async Task Titre_public_l_hemicycle_accentue_en_utf8()
        {
            var (kit, _) = await PublishedHemicycleAsync();
            var answer = await GetPublicAsync(kit.Service, "horizons");

            Assert.Equal("L'Hémicycle", answer.Json["exhibition"]!["title"]!["fr"]!.GetValue<string>());
            Assert.Equal("The Hemicycle", answer.Json["exhibition"]!["title"]!["en"]!.GetValue<string>());
            Assert.Contains("application/json", answer.ContentType);
            Assert.Contains("charset=utf-8", answer.ContentType, StringComparison.OrdinalIgnoreCase);

            // « é » envoyé en UTF-8 (C3 A9) ou échappé é (décodé juste ci-dessus) ; jamais « Ã© » ni « ? ».
            var raw = answer.Raw;
            Assert.True(ContainsBytes(answer.Body, 0xC3, 0xA9) || raw.Contains("H\\u00e9micycle"), raw[..200]);
            Assert.False(ContainsBytes(answer.Body, 0xC3, 0x83, 0xC2, 0xA9), "double encodage « Ã© »");
            Assert.DoesNotContain("\\u00c3", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("H?micycle", raw);
            Assert.DoesNotContain("H\\ufffdmicycle", raw, StringComparison.OrdinalIgnoreCase);

            // Ressource embarquée lue en UTF-8 et TitleJson enregistré accentué.
            Assert.Contains("\"fr\": \"L'Hémicycle\"", DefaultJson);
            Assert.Equal("L'Hémicycle", JsonNode.Parse(kit.Repo.Rows[0].TitleJson)!["fr"]!.GetValue<string>());
        }

        [Fact]
        public async Task Reimport_met_a_jour_le_titre_d_une_ligne_existante_sans_changer_son_etat()
        {
            var kit = new ExhibitionTestKit();
            var old = DefaultJson.Replace("\"fr\": \"L'Hémicycle\"", "\"fr\": \"L'Hemicycle\"");
            Assert.NotEqual(DefaultJson, old);
            var first = await kit.Service.ImportAsync(old, "test");
            await kit.Service.PublishAsync(first.Value!.Exhibition.Id, "test");
            Assert.Equal("L'Hemicycle", JsonNode.Parse(kit.Repo.Rows[0].TitleJson)!["fr"]!.GetValue<string>());

            var again = await kit.Service.ImportAsync(DefaultJson, "test");

            Assert.Equal(200, again.HttpStatus);
            Assert.False(again.Value!.Created);
            Assert.Equal("L'Hémicycle", again.Value.Exhibition.Title!["fr"]!.GetValue<string>());
            var row = Assert.Single(kit.Repo.Rows);
            Assert.Equal("L'Hémicycle", JsonNode.Parse(row.TitleJson)!["fr"]!.GetValue<string>());
            Assert.Equal(ExhibitionStatuses.Published, row.Status);
            var pub = await GetPublicAsync(kit.Service, "horizons");
            Assert.Equal("L'Hémicycle", pub.Json["exhibition"]!["title"]!["fr"]!.GetValue<string>());
        }

        private static bool ContainsBytes(byte[] haystack, params byte[] needle)
        {
            for (var i = 0; i + needle.Length <= haystack.Length; i++)
                if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return true;
            return false;
        }

        // ------------------------------------------------------------------ 3. 404 neutre, identique quelle que soit la raison

        [Fact]
        public async Task Quatre_raisons_d_absence_meme_404_neutre()
        {
            // a) moins de 2 œuvres publiées (défaut publié, Alluvions = 1 œuvre)
            var (published, _) = await PublishedHemicycleAsync();
            var fewArtworks = await GetPublicAsync(published.Service, "alluvions");
            // b) brouillon
            var draftKit = new ExhibitionTestKit();
            await draftKit.ImportDefaultAsync();
            var draft = await GetPublicAsync(draftKit.Service, "horizons");
            // c) retirée
            var (withdrawnKit, wid) = await PublishedHemicycleAsync();
            Assert.True((await withdrawnKit.Service.WithdrawAsync(wid, "test")).Ok);
            var withdrawn = await GetPublicAsync(withdrawnKit.Service, "horizons");
            // d) collection inconnue
            var unknown = await GetPublicAsync(published.Service, "collection-inconnue");

            const string expected = "{\"code\":\"EXPOSITION_ABSENTE\",\"message\":\"Exposition indisponible\"}";
            foreach (var a in new[] { fewArtworks, draft, withdrawn, unknown })
            {
                Assert.Equal(404, a.Status);
                Assert.Equal(expected, a.Raw);
                foreach (var word in new[] { "brouillon", "retir", "publi", "moins de", "introuvable" })
                    Assert.DoesNotContain(word, a.Raw, StringComparison.OrdinalIgnoreCase);
            }

            // La raison détaillée reste visible dans l'admin.
            var list = await published.Service.ListAsync();
            Assert.Contains("moins de 2", list.Collections.Single(c => c.CollectionId == Alluvions).Reason);
        }

        // ------------------------------------------------------------------ 4. collection non publiée (ac688d8, Min's)

        [Fact]
        public async Task Collection_non_publiee_404_EXPOSITION_ABSENTE_sans_exposition_par_defaut()
        {
            // Horizons : 3 œuvres publiées, exposition par défaut publiée ET exposition dédiée publiée.
            var (kit, _) = await PublishedHemicycleAsync();
            var dedicated = await kit.ImportDedicatedAsync("EXPO-HORIZONS", Horizons);
            Assert.True((await kit.Service.PublishAsync(dedicated, "test")).Ok);
            var horizons = kit.Collections.Single(c => c.Id == Horizons);

            // Collection publiée : 200, l'exposition dédiée est rendue avec ses œuvres publiées.
            Assert.True(horizons.IsPublished);
            var visible = await GetPublicAsync(kit.Service, "horizons");
            Assert.Equal(200, visible.Status);
            Assert.Equal("EXPO-HORIZONS", visible.Json["exhibition"]!["code"]!.GetValue<string>());
            Assert.Equal(3, visible.Json["artworks"]!.AsArray().Count);

            // Collection dépubliée par Min's : 404 neutre, ni exposition dédiée ni exposition par défaut.
            horizons.IsPublished = false;
            var hidden = await GetPublicAsync(kit.Service, "horizons");
            Assert.Equal(404, hidden.Status);
            Assert.Equal("EXPOSITION_ABSENTE", hidden.Json["code"]!.GetValue<string>());
            Assert.Equal("{\"code\":\"EXPOSITION_ABSENTE\",\"message\":\"Exposition indisponible\"}", hidden.Raw);
            Assert.Null(hidden.Json["exhibition"]);
            foreach (var word in new[] { "EXPO-DEFAUT", "EXPO-HORIZONS", "micycle", "artworks" })
                Assert.DoesNotContain(word, hidden.Raw, StringComparison.OrdinalIgnoreCase);
        }
    }
}
