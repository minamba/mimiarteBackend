using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Mimiarte.Api.Tests.Api
{
    /// <summary>
    /// Swagger refuse deux types de même nom court (schemaId) : la page /swagger tombe en 500 (incident du 20/12/2026,
    /// « AssignRequest » déclaré dans deux contrôleurs). Garde-fou : les types reçus ou renvoyés par les contrôleurs ont
    /// des noms courts tous différents.
    /// </summary>
    public class SwaggerSchemaNamesTests
    {
        [Fact]
        public void Deux_types_de_l_api_n_ont_jamais_le_meme_nom()
        {
            var controllers = typeof(Mimiarte.Api.Controllers.AmbientSoundsController).Assembly.GetTypes()
                .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract);
            var types = controllers
                .SelectMany(c => c.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .SelectMany(m => m.GetParameters().Select(p => p.ParameterType))
                .Concat(controllers.SelectMany(c => c.GetNestedTypes()))
                .Where(t => t.IsClass && t.Assembly == typeof(Mimiarte.Api.Controllers.AmbientSoundsController).Assembly)
                .Distinct()
                .ToList();
            var duplicates = types.GroupBy(t => t.Name).Where(g => g.Count() > 1)
                .Select(g => $"{g.Key} : {string.Join(", ", g.Select(t => t.FullName))}").ToList();
            Assert.True(duplicates.Count == 0, "Noms en double (Swagger en 500) : " + string.Join(" | ", duplicates));
        }
    }
}
