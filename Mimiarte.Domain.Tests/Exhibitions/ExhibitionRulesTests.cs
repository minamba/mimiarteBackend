using System.Text.Json.Nodes;
using Mimiarte.Domain.Exhibitions;

namespace Mimiarte.Domain.Tests.Exhibitions
{
    /// <summary>Règles pures des expositions : résolveur, transitions, rattachement.</summary>
    public class ExhibitionRulesTests
    {
        private const int Horizons = 7;
        private const int Alluvions = 8;

        private static ExhibitionRecord Default(string status) => new()
        { Id = 1, Code = "EXPO-DEFAUT-01", Slug = "expo-defaut-01", IsDefault = true, Status = status };

        private static ExhibitionRecord Dedicated(int id, int? collectionId, string status) => new()
        { Id = id, Code = $"EXPO-{id}", Slug = $"expo-{id}", CollectionId = collectionId, Status = status };

        // ------------------------------------------------------------------ résolveur

        [Fact]
        public void Aucune_exposition_publiee_donne_absente()
        {
            var r = ExhibitionResolver.Resolve(Horizons, 5, new[] { Default(ExhibitionStatuses.Draft) });
            Assert.False(r.Found);
            Assert.Contains("brouillon", r.Reason);
        }

        [Fact]
        public void Defaut_publie_sert_une_collection_sans_dediee()
        {
            var r = ExhibitionResolver.Resolve(Horizons, 2, new[] { Default(ExhibitionStatuses.Published) });
            Assert.Equal("EXPO-DEFAUT-01", r.Exhibition!.Code);
            Assert.False(r.IsDedicated);
        }

        [Fact]
        public void Dediee_publiee_remplace_le_defaut()
        {
            var r = ExhibitionResolver.Resolve(Horizons, 3, new[]
            {
                Default(ExhibitionStatuses.Published), Dedicated(5, Horizons, ExhibitionStatuses.Published),
            });
            Assert.Equal("EXPO-5", r.Exhibition!.Code);
            Assert.True(r.IsDedicated);
        }

        [Theory]
        [InlineData(ExhibitionStatuses.Draft)]
        [InlineData(ExhibitionStatuses.Withdrawn)]
        public void Dediee_brouillon_ou_retiree_laisse_le_defaut(string status)
        {
            var r = ExhibitionResolver.Resolve(Horizons, 3, new[] { Default(ExhibitionStatuses.Published), Dedicated(5, Horizons, status) });
            Assert.Equal("EXPO-DEFAUT-01", r.Exhibition!.Code);
        }

        [Fact]
        public void Dediee_brouillon_sans_defaut_publie_donne_absente()
            => Assert.False(ExhibitionResolver.Resolve(Horizons, 3, new[] { Dedicated(5, Horizons, ExhibitionStatuses.Draft) }).Found);

        [Fact]
        public void Dediee_d_une_autre_collection_ignoree()
        {
            var r = ExhibitionResolver.Resolve(Horizons, 3, new[] { Default(ExhibitionStatuses.Published), Dedicated(5, Alluvions, ExhibitionStatuses.Published) });
            Assert.Equal("EXPO-DEFAUT-01", r.Exhibition!.Code);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        public void Minimum_deux_oeuvres_publiees(int published, bool found)
        {
            var all = new[] { Default(ExhibitionStatuses.Published), Dedicated(5, Horizons, ExhibitionStatuses.Published) };
            var r = ExhibitionResolver.Resolve(Horizons, published, all);
            Assert.Equal(found, r.Found);
            if (!found) Assert.Contains("moins de 2", r.Reason);
        }

        // ------------------------------------------------------------------ transitions

        [Fact]
        public void Publier_un_brouillon_puis_republier_ne_change_rien()
        {
            var e = Dedicated(5, Horizons, ExhibitionStatuses.Draft);
            Assert.True(ExhibitionTransitions.Publish(e, new[] { e }).Changes);
            e.Status = ExhibitionStatuses.Published;
            var again = ExhibitionTransitions.Publish(e, new[] { e });
            Assert.True(again.Allowed);
            Assert.False(again.Changes);
        }

        [Fact]
        public void Deuxieme_dediee_publiee_pour_la_meme_collection_409()
        {
            var published = Dedicated(5, Horizons, ExhibitionStatuses.Published);
            var draft = Dedicated(6, Horizons, ExhibitionStatuses.Draft);
            var d = ExhibitionTransitions.Publish(draft, new[] { published, draft });
            Assert.False(d.Allowed);
            Assert.Equal(409, d.HttpStatus);
            Assert.Equal(ExhibitionErrors.AlreadyPublished, d.Code);
        }

        [Fact]
        public void Dediee_retiree_ne_bloque_pas_une_autre_dediee()
        {
            var withdrawn = Dedicated(5, Horizons, ExhibitionStatuses.Withdrawn);
            var draft = Dedicated(6, Horizons, ExhibitionStatuses.Draft);
            Assert.True(ExhibitionTransitions.Publish(draft, new[] { withdrawn, draft }).Allowed);
        }

        [Fact]
        public void Publier_une_dediee_sans_collection_400()
        {
            var d = ExhibitionTransitions.Publish(Dedicated(5, null, ExhibitionStatuses.Draft), Array.Empty<ExhibitionRecord>());
            Assert.Equal(400, d.HttpStatus);
            Assert.Equal(ExhibitionErrors.NoCollection, d.Code);
        }

        [Fact]
        public void Le_defaut_se_publie_meme_si_des_dediees_sont_publiees()
            => Assert.True(ExhibitionTransitions.Publish(Default(ExhibitionStatuses.Draft),
                new[] { Dedicated(5, Horizons, ExhibitionStatuses.Published) }).Changes);

        [Fact]
        public void Retirer_publiee_puis_retiree_puis_brouillon()
        {
            Assert.True(ExhibitionTransitions.Withdraw(Dedicated(5, Horizons, ExhibitionStatuses.Published)).Changes);
            var twice = ExhibitionTransitions.Withdraw(Dedicated(5, Horizons, ExhibitionStatuses.Withdrawn));
            Assert.True(twice.Allowed);
            Assert.False(twice.Changes);
            var draft = ExhibitionTransitions.Withdraw(Dedicated(5, Horizons, ExhibitionStatuses.Draft));
            Assert.Equal(ExhibitionErrors.ForbiddenTransition, draft.Code);
            Assert.Equal(409, draft.HttpStatus);
        }

        [Fact]
        public void Republier_une_retiree()
            => Assert.True(ExhibitionTransitions.Publish(Dedicated(5, Horizons, ExhibitionStatuses.Withdrawn), Array.Empty<ExhibitionRecord>()).Changes);

        // ------------------------------------------------------------------ rattachement

        [Fact]
        public void Rattacher_le_defaut_a_une_collection_400()
        {
            var d = ExhibitionTransitions.Attach(Default(ExhibitionStatuses.Draft), Horizons, Array.Empty<ExhibitionRecord>());
            Assert.Equal(ExhibitionErrors.DefaultHasNoCollection, d.Code);
            Assert.Equal(400, d.HttpStatus);
        }

        [Fact]
        public void Deplacer_une_dediee_publiee_vers_une_collection_deja_servie_409()
        {
            var a = Dedicated(5, Horizons, ExhibitionStatuses.Published);
            var b = Dedicated(6, Alluvions, ExhibitionStatuses.Published);
            Assert.Equal(ExhibitionErrors.AlreadyPublished, ExhibitionTransitions.Attach(b, Horizons, new[] { a, b }).Code);
        }

        [Fact]
        public void Detacher_une_dediee_publiee_409_brouillon_permis()
        {
            Assert.Equal(ExhibitionErrors.ForbiddenTransition,
                ExhibitionTransitions.Attach(Dedicated(5, Horizons, ExhibitionStatuses.Published), null, Array.Empty<ExhibitionRecord>()).Code);
            Assert.True(ExhibitionTransitions.Attach(Dedicated(5, Horizons, ExhibitionStatuses.Draft), null, Array.Empty<ExhibitionRecord>()).Allowed);
        }
    }

    /// <summary>Réglages (listes fermées lues dans le VRAI JSON de L'Hémicycle) et import du JSON.</summary>
    public class ExhibitionSettingsAndImportTests
    {
        private static readonly string Json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Exhibitions", "exposition-defaut.json"));
        private static readonly IReadOnlyList<ExhibitionParameter> Params = ExhibitionSettings.ReadParameters(Json);

        private static string? Check(string settings, IReadOnlyCollection<int>? ids = null)
            => ExhibitionSettings.Validate(settings, Params, ids, out _);

        [Fact]
        public void Les_huit_parametres_du_json_sont_lus_avec_leurs_listes_fermees()
        {
            Assert.Equal(new[] { "plaster", "wood", "floor", "artLightTemperature_K", "timeOfDay", "capacityMode", "featuredArtwork", "frame" },
                Params.Select(p => p.Key));
            var plaster = Params.Single(p => p.Key == "plaster");
            Assert.Equal(new[] { "CHAUX_OS", "CHAUX_GREGE", "CHAUX_ARGILE", "CHAUX_ARDOISE" }, plaster.Allowed.Select(a => a.GetValue<string>()));
            Assert.Equal("CHAUX_GREGE", plaster.Default!.GetValue<string>());
            Assert.Equal(new[] { 3000, 3500, 4000 }, Params.Single(p => p.Key == "artLightTemperature_K").Allowed.Select(a => a.GetValue<int>()));
            Assert.Equal(ExhibitionParameterKind.Artwork, Params.Single(p => p.Key == "featuredArtwork").Kind);
            // « frame » : à relever, aucune valeur inventée.
            Assert.Equal(ExhibitionParameterKind.Unavailable, Params.Single(p => p.Key == "frame").Kind);
        }

        [Fact]
        public void Valeurs_par_defaut_fusionnees()
        {
            var merged = ExhibitionSettings.Merge(Params);
            Assert.Equal("CHAUX_GREGE", merged["plaster"]!.GetValue<string>());
            Assert.Equal("CHENE_NATUREL", merged["wood"]!.GetValue<string>());
            Assert.Equal("CALCAIRE_CLAIR", merged["floor"]!.GetValue<string>());
            Assert.Equal(3500, merged["artLightTemperature_K"]!.GetValue<int>());
            Assert.Equal("JOUR", merged["timeOfDay"]!.GetValue<string>());
            Assert.Equal("AUTO", merged["capacityMode"]!.GetValue<string>());
            Assert.Null(merged["featuredArtwork"]);   // « première œuvre de la collection » : pas un identifiant
            Assert.Null(merged["frame"]);
        }

        [Fact]
        public void La_couche_la_plus_precise_gagne()
        {
            var expo = JsonNode.Parse("{\"plaster\":\"CHAUX_OS\",\"wood\":\"NOYER\"}")!.AsObject();
            var collection = JsonNode.Parse("{\"plaster\":\"CHAUX_ARDOISE\"}")!.AsObject();
            var merged = ExhibitionSettings.Merge(Params, expo, collection);
            Assert.Equal("CHAUX_ARDOISE", merged["plaster"]!.GetValue<string>());
            Assert.Equal("NOYER", merged["wood"]!.GetValue<string>());
            Assert.Equal("CALCAIRE_CLAIR", merged["floor"]!.GetValue<string>());
        }

        [Fact]
        public void Valeurs_des_listes_acceptees()
        {
            Assert.Null(Check("{\"plaster\":\"CHAUX_ARGILE\",\"artLightTemperature_K\":4000,\"timeOfDay\":\"FIN_DE_JOURNEE\",\"capacityMode\":\"XL\"}"));
            Assert.Null(Check("{\"artLightTemperature_K\":3500.0}"));
            Assert.Null(Check("{\"plaster\":null,\"capacityMode\":\"\"}"));   // effacer = valeur par défaut
            Assert.Null(Check("{}"));
        }

        [Theory]
        [InlineData("{\"plaster\":\"CHAUX_ROSE\"}")]
        [InlineData("{\"artLightTemperature_K\":3200}")]
        [InlineData("{\"artLightTemperature_K\":\"3500\"}")]
        [InlineData("{\"capacityMode\":\"xl\"}")]
        [InlineData("{\"couleur\":\"rouge\"}")]
        [InlineData("{\"frame\":\"CHENE\"}")]
        [InlineData("[\"plaster\"]")]
        [InlineData("{pas du json")]
        public void Valeurs_hors_liste_refusees(string settings) => Assert.NotNull(Check(settings));

        [Fact]
        public void Oeuvre_signature_seulement_parmi_les_oeuvres_publiees()
        {
            var ids = new HashSet<int> { 11, 12 };
            Assert.Null(Check("{\"featuredArtwork\":12}", ids));
            Assert.NotNull(Check("{\"featuredArtwork\":99}", ids));
            Assert.NotNull(Check("{\"featuredArtwork\":12}", null));
            Assert.NotNull(Check("{\"featuredArtwork\":\"12\"}", ids));
        }

        // ------------------------------------------------------------------ import

        [Fact]
        public void Import_du_vrai_json_de_l_hemicycle()
        {
            Assert.Null(ExhibitionImport.Parse(Json, out var data));
            Assert.Equal("EXPO-DEFAUT-01", data!.Code);
            Assert.Equal("expo-defaut-01", data.Slug);
            Assert.True(data.IsDefault);
            Assert.Null(data.SiteCollectionId);   // null dans le JSON : jamais d'identifiant inventé
            Assert.StartsWith("0.1.0-concept", data.ConfigVersion);
            Assert.Equal("L'Hemicycle", JsonNode.Parse(data.TitleJson)!["fr"]!.GetValue<string>());
            Assert.Equal(Json, data.ConfigJson);
        }

        private static string Mini(string extra = "", string unit = "m", string id = "\"EXPO-TEST\"")
            => $"{{\"exhibitionId\":{id},\"coordinateSystem\":{{\"unit\":\"{unit}\"}}{extra}}}";

        [Theory]
        [InlineData("")]
        [InlineData("{pas du json")]
        [InlineData("[1,2]")]
        [InlineData("{\"coordinateSystem\":{\"unit\":\"m\"}}")]
        public void Import_refuse_json_invalide_ou_sans_code(string json) => Assert.NotNull(ExhibitionImport.Parse(json, out _));

        [Fact]
        public void Import_refuse_une_unite_autre_que_le_metre()
        {
            Assert.Null(ExhibitionImport.Parse(Mini(), out _));
            Assert.NotNull(ExhibitionImport.Parse(Mini(unit: "cm"), out _));
            Assert.NotNull(ExhibitionImport.Parse(Mini(id: "\"EXPO TEST\""), out _));
        }

        [Fact]
        public void Import_refuse_plus_d_un_mo()
        {
            var big = Mini($",\"pad\":\"{new string('x', ExhibitionImport.MaxBytes)}\"");
            Assert.Contains("1 Mo", ExhibitionImport.Parse(big, out _));
        }

        [Fact]
        public void Import_reprend_site_collection_id_seulement_s_il_est_renseigne()
        {
            Assert.Null(ExhibitionImport.Parse(Mini(",\"collectionId\":{\"siteCollectionId\":7}"), out var withId));
            Assert.Equal(7, withId!.SiteCollectionId);
            Assert.Null(ExhibitionImport.Parse(Mini(",\"collectionId\":{\"siteCollectionId\":null}"), out var without));
            Assert.Null(without!.SiteCollectionId);
            Assert.NotNull(ExhibitionImport.Parse(Mini(",\"collectionId\":{\"siteCollectionId\":\"horizons\"}"), out _));
            Assert.NotNull(ExhibitionImport.Parse(Mini(",\"isDefault\":true,\"collectionId\":{\"siteCollectionId\":7}"), out _));
        }
    }
}
