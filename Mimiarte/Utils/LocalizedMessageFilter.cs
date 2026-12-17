using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Mimiarte.I18n;

namespace Mimiarte.Api.Utils
{
    /// <summary>
    /// Messages des réponses de l'Api dans la langue du visiteur (en-tête Accept-Language envoyé par le site) :
    /// le champ « message » des réponses (erreurs de validation, refus, confirmations) est traduit s'il figure dans
    /// Shared/Locales ; sinon il reste en français. L'admin envoie « fr » : ses messages ne changent jamais.
    /// </summary>
    public sealed class LocalizedMessageFilter : IAsyncResultFilter
    {
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
        {
            var lang = Texts.FirstKnown(context.HttpContext.Request.Headers.AcceptLanguage.ToString());
            if (lang != null && lang != Texts.Default && context.Result is ObjectResult { Value: { } value } result
                && value is not string && !value.GetType().IsPrimitive
                // Seules les réponses qui ont un champ « message » (évite de relire les listes d'œuvres, etc.).
                && value.GetType().GetProperty("message", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase) != null)
            {
                try
                {
                    if (JsonSerializer.SerializeToNode(value, value.GetType(), Web) is JsonObject json
                        && json["message"] is JsonValue m && m.TryGetValue<string>(out var message)
                        && Texts.TryTranslate(lang, message, out var translated))
                    {
                        json["message"] = translated;
                        result.Value = json;
                        result.DeclaredType = typeof(JsonObject);
                    }
                }
                catch (NotSupportedException) { /* type non sérialisable : réponse laissée telle quelle */ }
            }
            await next();
        }
    }
}
